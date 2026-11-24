using System.Buffers;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SharpGit2.Managed.Diff;

/// <summary>
/// How hard <see cref="XDiff.Merge"/> tries to avoid conflicts.
/// </summary>
internal enum XMergeLevel
{
    /// <summary>Every overlapping change is a conflict.</summary>
    Minimal = 0,

    /// <summary>Overlapping changes are a conflict unless they are identical.</summary>
    Eager = 1,

    /// <summary>Non-identical changes are analyzed for a minimal conflict set.</summary>
    Zealous = 2,

    /// <summary>Like <see cref="Zealous"/>, but runs of lines without letters or digits join the conflicts.</summary>
    ZealousAlnum = 3
}

/// <summary>
/// How conflicts are written.
/// </summary>
internal enum XMergeStyle
{
    Normal = 0,
    Diff3 = 1,
    ZealousDiff3 = 2
}

/// <summary>
/// Which side resolves conflicts; the values are the hunk modes.
/// </summary>
internal enum XMergeFavor
{
    None = 0,
    Ours = 1,
    Theirs = 2,
    Union = 3
}

/// <summary>
/// The parameters of a merge. The names are UTF-8, written after the conflict markers when not
/// <see langword="null"/>.
/// </summary>
internal readonly struct XMergeParameters
{
    public XDiffFlags Flags { get; init; }

    public XMergeLevel Level { get; init; }

    public XMergeStyle Style { get; init; }

    public XMergeFavor Favor { get; init; }

    /// <summary>The length of the conflict markers; 0 or less for the default (7).</summary>
    public int MarkerSize { get; init; }

    public byte[]? AncestorName { get; init; }

    public byte[]? Name1 { get; init; }

    public byte[]? Name2 { get; init; }
}

/// <summary>
/// The three-way merge of files.
/// </summary>
/// <remarks>
/// Optimizations, for speed (the results are the same):
/// <list type="bullet">
/// <item>Files that are identical to another skip the diffs.</item>
/// <item>The ancestor is hashed once for both diffs, and side #2 isn't diffed when side #1 has no changes.</item>
/// <item>The hunks are an array instead of a linked list; runs of lines are copied as one span (records are contiguous
/// in the file).</item>
/// <item>The output is sized exactly by a counting pass and written by a second, with the passes specialized by the
/// JIT (no per-write branches).</item>
/// </list>
/// </remarks>
internal static partial class XDiff
{
    private const int DefaultConflictMarkerSize = 7;

    private static readonly SearchValues<byte> AsciiAlphanumerics =
        SearchValues.Create("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz"u8);

    /// <summary>
    /// A hunk of a merge: the ranges of lines it changes in each file, and how it resolves.
    /// </summary>
    private struct MergeHunk
    {
        /// <summary>0 = conflict, 1 = take side #1, 2 = take side #2, 3 = take both, 4 = identical changes.</summary>
        public int Mode;

        /// <summary>The change in the ancestor (the preimage).</summary>
        public int I0, Chg0;

        /// <summary>The changes in the postimages of both sides.</summary>
        public int I1, Chg1, I2, Chg2;
    }

    /// <summary>
    /// A file's data and its lines.
    /// </summary>
    private readonly ref struct MergeFile
    {
        public readonly ReadOnlySpan<byte> Data;
        public readonly ReadOnlySpan<XRecord> Records;

        public MergeFile(ReadOnlySpan<byte> data, ReadOnlySpan<XRecord> records)
        {
            this.Data = data;
            this.Records = records;
        }

        public ReadOnlySpan<byte> Line(int index)
        {
            ref readonly var record = ref this.Records[index];

            return this.Data.Slice(record.LineOffset, record.LineLength);
        }

        /// <summary>
        /// The data of <paramref name="count"/> lines from <paramref name="index"/>: lines are contiguous.
        /// </summary>
        public ReadOnlySpan<byte> Lines(int index, int count)
        {
            Debug.Assert(count > 0);

            int start = this.Records[index].LineOffset;
            ref readonly var last = ref this.Records[index + count - 1];

            return this.Data[start..(last.LineOffset + last.LineLength)];
        }
    }

    /// <summary>
    /// Merges the changes from <paramref name="original"/> to <paramref name="file1"/> and
    /// to <paramref name="file2"/>.
    /// </summary>
    /// <param name="conflicts">The number of conflicts written (0 when the merge is clean).</param>
    /// <returns>The merged file.</returns>
    /// <param name="original">The common ancestor.</param>
    /// <param name="file1">The first side (ours).</param>
    /// <param name="file2">The second side (theirs).</param>
    /// <param name="parameters">How to merge, and how to write conflicts.</param>
    public static byte[] Merge(
        ReadOnlySpan<byte> original,
        ReadOnlySpan<byte> file1,
        ReadOnlySpan<byte> file2,
        in XMergeParameters parameters,
        out int conflicts)
    {
        conflicts = 0;

        var flags = parameters.Flags;

        // Shortcuts for identical files, with what the diffs would give: with no change on side #1 the result is
        // side #2, and the other way around (ignored whitespace can make a side unchanged without being identical, so
        // side #1 must be checked first). Identical changes on both sides are never conflicts and leave side #1.
        if (original.SequenceEqual(file1))
        {
            return file2.ToArray();
        }

        if ((flags & XDL.WhitespaceOptionsMask) == 0 && original.SequenceEqual(file2))
        {
            return file1.ToArray();
        }

        if (file1.SequenceEqual(file2))
        {
            return file1.ToArray();
        }

        // The ancestor is the first file of both diffs: hash it once
        var originalRecords = new PooledList<XRecord>();
        var xe1 = new XDiffContext<byte>(flags);
        var xe2 = new XDiffContext<byte>(flags);

        try
        {
            if (!original.IsEmpty)
            {
                XDL.HashLines(original, ref originalRecords, flags);
            }

            xe1.Initialize(original, originalRecords.GetSpan(), file1);

            var xscr1 = DoDiff(ref xe1, null);

            if (xscr1 == null)
            {
                return file2.ToArray();
            }

            xe2.Initialize(original, originalRecords.GetSpan(), file2);

            var xscr2 = DoDiff(ref xe2, null);

            if (xscr2 == null)
            {
                return file1.ToArray();
            }

            return DoMerge(
                new MergeFile(xe1.File1, xe1.Xdf1.Records.GetSpan()),
                new MergeFile(xe1.File2, xe1.Xdf2.Records.GetSpan()),
                xscr1,
                new MergeFile(xe2.File2, xe2.Xdf2.Records.GetSpan()),
                xscr2,
                in parameters,
                out conflicts);
        }
        finally
        {
            xe2.Dispose();
            xe1.Dispose();
            originalRecords.Dispose();
        }
    }

    /// <summary>
    /// A hunk overlapping the last one is joined to it (as a conflict when the modes
    /// differ).
    /// </summary>
    private static void AppendMerge(List<MergeHunk> hunks, int mode, int i0, int chg0, int i1, int chg1, int i2, int chg2)
    {
        if (hunks.Count > 0)
        {
            ref var m = ref CollectionsMarshal.AsSpan(hunks)[^1];

            if (i1 <= m.I1 + m.Chg1 || i2 <= m.I2 + m.Chg2)
            {
                if (mode != m.Mode)
                {
                    m.Mode = 0;
                }

                m.Chg0 = i0 + chg0 - m.I0;
                m.Chg1 = i1 + chg1 - m.I1;
                m.Chg2 = i2 + chg2 - m.I2;
                return;
            }
        }

        hunks.Add(new MergeHunk { Mode = mode, I0 = i0, Chg0 = chg0, I1 = i1, Chg1 = chg1, I2 = i2, Chg2 = chg2 });
    }

    /// <summary>
    /// Whether the lines of both sides match.
    /// </summary>
    private static bool MergeLinesMatch(MergeFile ours, int i1, MergeFile theirs, int i2, int count, XDiffFlags flags)
    {
        for (int i = 0; i < count; i++)
        {
            if (!LineClassifier.DoLinesMatch(ours.Line(i1 + i), theirs.Line(i2 + i), flags))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Builds the merged hunks from the changes of both sides.
    /// </summary>
    private static byte[] DoMerge(
        MergeFile original,
        MergeFile ours,
        TextChange xscr1,
        MergeFile theirs,
        TextChange xscr2,
        in XMergeParameters parameters,
        out int conflicts)
    {
        var flags = parameters.Flags;
        var level = parameters.Level;
        var style = parameters.Style;

        // The diff3 styles don't refine conflicts by looking at the common areas of sides 1 and 2. The base (side 0)
        // doesn't match and is shown, so non-conflicts aren't simplified either. ZealousDiff3 refines only at the start and
        // end of conflicts, and skips simplifying too. The output of "diff3 -m" doesn't make sense for anything more
        // aggressive than Eager, so the level is capped at Eager.
        if (style is XMergeStyle.Diff3 or XMergeStyle.ZealousDiff3 && level > XMergeLevel.Eager)
        {
            level = XMergeLevel.Eager;
        }

        var hunks = new List<MergeHunk>();
        TextChange? x1 = xscr1, x2 = xscr2;

        while (x1 != null && x2 != null)
        {
            if (x1.Index1 + x1.Change1 < x2.Index1)
            {
                AppendMerge(hunks, 1,
                    x1.Index1, x1.Change1,
                    x1.Index2, x1.Change2,
                    x2.Index2 - x2.Index1 + x1.Index1, x1.Change1);

                x1 = x1.Next;
                continue;
            }

            if (x2.Index1 + x2.Change1 < x1.Index1)
            {
                AppendMerge(hunks, 2,
                    x2.Index1, x2.Change1,
                    x1.Index2 - x1.Index1 + x2.Index1, x2.Change1,
                    x2.Index2, x2.Change2);

                x2 = x2.Next;
                continue;
            }

            if (level == XMergeLevel.Minimal
                || x1.Index1 != x2.Index1
                || x1.Change1 != x2.Change1
                || x1.Change2 != x2.Change2
                || !MergeLinesMatch(ours, x1.Index2, theirs, x2.Index2, x1.Change2, flags))
            {
                // Conflict
                int off = x1.Index1 - x2.Index1;
                int ffo = off + x1.Change1 - x2.Change1;

                int i0 = x1.Index1;
                int i1 = x1.Index2;
                int i2 = x2.Index2;

                if (off > 0)
                {
                    i0 -= off;
                    i1 -= off;
                }
                else
                {
                    i2 += off;
                }

                int chg0 = x1.Index1 + x1.Change1 - i0;
                int chg1 = x1.Index2 + x1.Change2 - i1;
                int chg2 = x2.Index2 + x2.Change2 - i2;

                if (ffo < 0)
                {
                    chg0 -= ffo;
                    chg1 -= ffo;
                }
                else
                {
                    chg2 += ffo;
                }

                AppendMerge(hunks, 0, i0, chg0, i1, chg1, i2, chg2);
            }

            int end1 = x1.Index1 + x1.Change1;
            int end2 = x2.Index1 + x2.Change1;

            if (end1 >= end2)
            {
                x2 = x2.Next;
            }

            if (end2 >= end1)
            {
                x1 = x1.Next;
            }
        }

        for (; x1 != null; x1 = x1.Next)
        {
            AppendMerge(hunks, 1,
                x1.Index1, x1.Change1,
                x1.Index2, x1.Change2,
                x1.Index1 + theirs.Records.Length - original.Records.Length, x1.Change1);
        }

        for (; x2 != null; x2 = x2.Next)
        {
            AppendMerge(hunks, 2,
                x2.Index1, x2.Change1,
                x2.Index1 + ours.Records.Length - original.Records.Length, x2.Change1,
                x2.Index2, x2.Change2);
        }

        // Refine the conflicts
        if (style == XMergeStyle.ZealousDiff3)
        {
            RefineZealousDiff3Conflicts(ours, theirs, CollectionsMarshal.AsSpan(hunks), flags);
        }
        else if (level >= XMergeLevel.Zealous)
        {
            hunks = RefineConflicts(ours, theirs, hunks, flags);
            SimplifyNonConflicts(ours, hunks, level > XMergeLevel.Zealous);
        }

        // Output (the favored side resolves the conflicts, which are then no longer counted)
        var span = CollectionsMarshal.AsSpan(hunks);
        int favor = (int)parameters.Favor;

        conflicts = 0;

        foreach (ref var hunk in span)
        {
            if (favor != 0 && hunk.Mode == 0)
            {
                hunk.Mode = favor;
            }

            if (hunk.Mode == 0)
            {
                conflicts++;
            }
        }

        var counter = new CountingSink();
        FillMergeBuffer(ref counter, original, ours, theirs, span, in parameters);

        var writer = new WritingSink(GC.AllocateUninitializedArray<byte>(counter.Size));
        FillMergeBuffer(ref writer, original, ours, theirs, span, in parameters);

        Debug.Assert(writer.Size == counter.Size);

        return writer.Buffer;
    }

    /// <summary>
    /// Removes the common lines from the beginning and end of the
    /// conflicts.
    /// </summary>
    private static void RefineZealousDiff3Conflicts(MergeFile ours, MergeFile theirs, Span<MergeHunk> hunks, XDiffFlags flags)
    {
        foreach (ref var m in hunks)
        {
            // Just the conflicts
            if (m.Mode != 0)
            {
                continue;
            }

            while (m.Chg1 != 0 && m.Chg2 != 0
                   && LineClassifier.DoLinesMatch(ours.Line(m.I1), theirs.Line(m.I2), flags))
            {
                m.Chg1--;
                m.Chg2--;
                m.I1++;
                m.I2++;
            }

            while (m.Chg1 != 0 && m.Chg2 != 0
                   && LineClassifier.DoLinesMatch(
                       ours.Line(m.I1 + m.Chg1 - 1),
                       theirs.Line(m.I2 + m.Chg2 - 1),
                       flags))
            {
                m.Chg1--;
                m.Chg2--;
            }
        }
    }

    /// <summary>
    /// Changes that aren't quite identical may differ in only a few lines, so the
    /// sides of each conflict are diffed to show only these lines as conflicting.
    /// </summary>
    private static List<MergeHunk> RefineConflicts(MergeFile ours, MergeFile theirs, List<MergeHunk> hunks, XDiffFlags flags)
    {
        List<MergeHunk>? refined = null;

        for (int index = 0; index < hunks.Count; index++)
        {
            var m = hunks[index];

            // Only conflicts are refined. A conflict with an empty side has nothing to refine.
            if (m.Mode != 0 || m.Chg1 == 0 || m.Chg2 == 0)
            {
                refined?.Add(m);
                continue;
            }

            // Only copy the hunks when one is split
            refined ??= hunks.GetRange(0, index);

            var context = new XDiffContext<byte>(flags);
            TextChange? xscr;

            try
            {
                context.Initialize(ours.Lines(m.I1, m.Chg1), theirs.Lines(m.I2, m.Chg2));

                xscr = DoDiff(ref context, null);
            }
            finally
            {
                context.Dispose();
            }

            if (xscr == null)
            {
                // The changes are identical
                m.Mode = 4;
                refined.Add(m);
                continue;
            }

            int i1 = m.I1, i2 = m.I2;

            // The first part keeps the preimage of the conflict (only used by the diff3 styles, which don't refine)
            m.I1 = xscr.Index1 + i1;
            m.Chg1 = xscr.Change1;
            m.I2 = xscr.Index2 + i2;
            m.Chg2 = xscr.Change2;
            refined.Add(m);

            for (var x = xscr.Next; x != null; x = x.Next)
            {
                refined.Add(new MergeHunk
                {
                    Mode = 0,
                    I1 = x.Index1 + i1,
                    Chg1 = x.Change1,
                    I2 = x.Index2 + i2,
                    Chg2 = x.Change2
                });
            }
        }

        return refined ?? hunks;
    }

    /// <summary>
    /// With 3 or fewer lines between conflicts (or, for
    /// <see cref="XMergeLevel.ZealousAlnum"/>, lines without letters or digits), the conflicts are joined, which takes
    /// fewer (or as many) lines.
    /// </summary>
    private static void SimplifyNonConflicts(MergeFile ours, List<MergeHunk> hunks, bool simplifyIfNoAlnum)
    {
        var span = CollectionsMarshal.AsSpan(hunks);

        if (span.IsEmpty)
        {
            return;
        }

        int last = 0;

        for (int next = 1; next < span.Length; next++)
        {
            ref var m = ref span[last];
            ref readonly var nextHunk = ref span[next];

            int begin = m.I1 + m.Chg1;
            int end = nextHunk.I1;

            if (m.Mode != 0 || nextHunk.Mode != 0
                || (end - begin > 3
                    && (!simplifyIfNoAlnum || ours.Lines(begin, end - begin).ContainsAny(AsciiAlphanumerics))))
            {
                span[++last] = nextHunk;
            }
            else
            {
                // The lines between two conflicts are conflicting too.
                m.Chg1 = nextHunk.I1 + nextHunk.Chg1 - m.I1;
                m.Chg2 = nextHunk.I2 + nextHunk.Chg2 - m.I2;
            }
        }

        hunks.RemoveRange(last + 1, hunks.Count - last - 1);
    }

    /// <summary>
    /// The output of <see cref="FillMergeBuffer"/>; the implementations are structs, so each pass is specialized.
    /// </summary>
    private interface IMergeSink
    {
        void Write(ReadOnlySpan<byte> data);

        void Write(byte value);

        void Fill(byte value, int count);
    }

    /// <summary>
    /// The first pass: the size of the output.
    /// </summary>
    private struct CountingSink : IMergeSink
    {
        public int Size;

        public void Write(ReadOnlySpan<byte> data) => this.Size += data.Length;

        public void Write(byte value) => this.Size++;

        public void Fill(byte value, int count) => this.Size += count;
    }

    /// <summary>
    /// The second pass: the output, into a buffer of the exact size.
    /// </summary>
    private struct WritingSink(byte[] buffer) : IMergeSink
    {
        public readonly byte[] Buffer = buffer;
        public int Size;

        public void Write(ReadOnlySpan<byte> data)
        {
            data.CopyTo(this.Buffer.AsSpan(this.Size));
            this.Size += data.Length;
        }

        public void Write(byte value) => this.Buffer[this.Size++] = value;

        public void Fill(byte value, int count)
        {
            this.Buffer.AsSpan(this.Size, count).Fill(value);
            this.Size += count;
        }
    }

    /// <summary>
    /// Copies lines, and with <paramref name="addNewLine"/> ends the last one with a
    /// newline (CRLF when <paramref name="needsCr"/>) when it has none.
    /// </summary>
    private static void CopyLines<TSink>(ref TSink sink, MergeFile file, int index, int count, bool needsCr, bool addNewLine)
        where TSink : struct, IMergeSink
    {
        if (count < 1)
        {
            return;
        }

        var lines = file.Lines(index, count);
        sink.Write(lines);

        if (addNewLine && (lines.IsEmpty || lines[^1] != (byte)'\n'))
        {
            if (needsCr)
            {
                sink.Write((byte)'\r');
            }

            sink.Write((byte)'\n');
        }
    }

    /// <summary>
    /// Returns 1 when line <paramref name="index"/> ends with CRLF (for a last line without one,
    /// the line before it, if any), 0 when it ends with LF only, and -1 when that can't be determined.
    /// </summary>
    private static int IsEolCrlf(MergeFile file, int index)
    {
        int count = file.Records.Length;

        if (index < count - 1)
        {
            // Every line but the last must end in LF.
            return EndsWithCrlf(file.Line(index)) ? 1 : 0;
        }

        if (count == 0)
        {
            // Can't determine the style from an empty file
            return -1;
        }

        var line = file.Line(index);

        if (!line.IsEmpty && line[^1] == (byte)'\n')
        {
            // Last line; ends in LF; is it CRLF?
            return EndsWithCrlf(line) ? 1 : 0;
        }

        if (index == 0)
        {
            // The only line has no end of line
            return -1;
        }

        // Determine the style from the second-to-last line
        return EndsWithCrlf(file.Line(index - 1)) ? 1 : 0;

        static bool EndsWithCrlf(ReadOnlySpan<byte> line) => line.Length > 1 && line[^2] == (byte)'\r';
    }

    /// <summary>
    /// Matches the style of the lines before the hunk in the postimages, or of the
    /// first line of the preimage, and is LF when undecided.
    /// </summary>
    private static bool IsCrNeeded(MergeFile original, MergeFile ours, MergeFile theirs, in MergeHunk m)
    {
        int needsCr = IsEolCrlf(ours, m.I1 != 0 ? m.I1 - 1 : 0);

        if (needsCr != 0)
        {
            needsCr = IsEolCrlf(theirs, m.I2 != 0 ? m.I2 - 1 : 0);
        }

        if (needsCr != 0)
        {
            needsCr = IsEolCrlf(original, 0);
        }

        return needsCr > 0;
    }

    /// <summary>
    /// A conflict marker line: <paramref name="marker"/> repeated, then the name (when given) after a space.
    /// </summary>
    private static void WriteMarker<TSink>(ref TSink sink, byte marker, int markerSize, byte[]? name, bool needsCr)
        where TSink : struct, IMergeSink
    {
        sink.Fill(marker, markerSize);

        if (name != null)
        {
            sink.Write((byte)' ');
            sink.Write(name);
        }

        if (needsCr)
        {
            sink.Write((byte)'\r');
        }

        sink.Write((byte)'\n');
    }

    /// <summary>
    /// The lines from <paramref name="start"/> of side #1, then the conflict.
    /// </summary>
    private static void FillConflictHunk<TSink>(
        ref TSink sink,
        MergeFile original,
        MergeFile ours,
        MergeFile theirs,
        int start,
        in MergeHunk m,
        in XMergeParameters parameters)
        where TSink : struct, IMergeSink
    {
        bool needsCr = IsCrNeeded(original, ours, theirs, in m);
        int markerSize = parameters.MarkerSize > 0 ? parameters.MarkerSize : DefaultConflictMarkerSize;

        // Before the conflicting part
        CopyLines(ref sink, ours, start, m.I1 - start, false, false);

        WriteMarker(ref sink, (byte)'<', markerSize, parameters.Name1, needsCr);

        // Postimage from side #1
        CopyLines(ref sink, ours, m.I1, m.Chg1, needsCr, true);

        if (parameters.Style is XMergeStyle.Diff3 or XMergeStyle.ZealousDiff3)
        {
            // Shared preimage
            WriteMarker(ref sink, (byte)'|', markerSize, parameters.AncestorName, needsCr);
            CopyLines(ref sink, original, m.I0, m.Chg0, needsCr, true);
        }

        WriteMarker(ref sink, (byte)'=', markerSize, null, needsCr);

        // Postimage from side #2
        CopyLines(ref sink, theirs, m.I2, m.Chg2, needsCr, true);

        WriteMarker(ref sink, (byte)'>', markerSize, parameters.Name2, needsCr);
    }

    /// <summary>
    /// Fills the merge output (the favored side is already applied to the hunks).
    /// </summary>
    private static void FillMergeBuffer<TSink>(
        ref TSink sink,
        MergeFile original,
        MergeFile ours,
        MergeFile theirs,
        ReadOnlySpan<MergeHunk> hunks,
        in XMergeParameters parameters)
        where TSink : struct, IMergeSink
    {
        int i = 0;

        foreach (ref readonly var m in hunks)
        {
            if (m.Mode == 0)
            {
                FillConflictHunk(ref sink, original, ours, theirs, i, in m, in parameters);
            }
            else if ((m.Mode & 3) != 0)
            {
                // Before the conflicting part
                CopyLines(ref sink, ours, i, m.I1 - i, false, false);

                // Postimage from side #1
                if ((m.Mode & 1) != 0)
                {
                    bool needsCr = IsCrNeeded(original, ours, theirs, in m);

                    CopyLines(ref sink, ours, m.I1, m.Chg1, needsCr, (m.Mode & 2) != 0);
                }

                // Postimage from side #2
                if ((m.Mode & 2) != 0)
                {
                    CopyLines(ref sink, theirs, m.I2, m.Chg2, false, false);
                }
            }
            else
            {
                continue;
            }

            i = m.I1 + m.Chg1;
        }

        CopyLines(ref sink, ours, i, ours.Records.Length - i, false, false);
    }
}
