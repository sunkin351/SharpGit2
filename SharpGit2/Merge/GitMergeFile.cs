using System.Text;

using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;

namespace SharpGit2.Managed.Merge;

/// <summary>
/// Three-way merges of files.
/// </summary>
public static class GitMergeFile
{
    /// <summary>
    /// Only the first 8000 bytes are examined for binaryness (like git).
    /// </summary>
    private const int BinarySampleSize = 8000;

    /// <summary>
    /// The largest file xdiff can handle. Larger files are treated as binary.
    /// </summary>
    private const long XDiffMaxSize = 1024L * 1024 * 1023;

    /// <summary>
    /// A side of a merge: its contents may be a span (of a blob).
    /// </summary>
    private readonly ref struct Input
    {
        public readonly ReadOnlySpan<byte> Content;
        public readonly string? Path;
        public readonly uint Mode;

        public Input(ReadOnlySpan<byte> content, string? path, uint mode)
        {
            this.Content = content;
            this.Path = path;
            this.Mode = mode;
        }
    }

    /// <summary>
    /// Merges the changes from <paramref name="ancestor"/> to <paramref name="ours"/> and to
    /// <paramref name="theirs"/>.
    /// </summary>
    /// <param name="ancestor">The common ancestor, or <see langword="null"/> for none (like an empty file).</param>
    /// <remarks>
    /// A side without a path is named <c>file.txt</c>, and one without a mode is a regular file. When any side is
    /// binary, the result is the favored side, or no content (not automergeable) when no side is favored.
    /// </remarks>
    /// <param name="ours">Our side.</param>
    /// <param name="theirs">Their side.</param>
    /// <param name="options">The merge options, or <see langword="null"/> for the defaults.</param>
    public static GitMergeFileResult Merge(
        GitMergeFileInput? ancestor,
        GitMergeFileInput ours,
        GitMergeFileInput theirs,
        GitMergeFileOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(ours);
        ArgumentNullException.ThrowIfNull(theirs);

        // A missing ancestor has no path or mode.
        var ancestorInput = ancestor != null ? Normalize(ancestor) : default;
        var ourInput = Normalize(ours);
        var theirInput = Normalize(theirs);

        return FromInputs(in ancestorInput, in ourInput, in theirInput, options);

        static Input Normalize(GitMergeFileInput input)
        {
            return new Input(
                input.Content.Span,
                input.Path ?? "file.txt",
                input.Mode != 0 ? (uint)input.Mode : (uint)GitFileMode.Blob);
        }
    }

    /// <summary>
    /// Merges the blobs of index entries; a missing side is like an empty file without a path or mode.
    /// </summary>
    /// <exception cref="ArgumentException">Every side is missing.</exception>
    internal static GitMergeFileResult FromIndex(
        GitRepository repository,
        in GitIndexEntry? ancestor,
        in GitIndexEntry? ours,
        in GitIndexEntry? theirs,
        GitMergeFileOptions? options)
    {
        if (ancestor == null && ours == null && theirs == null)
        {
            throw new ArgumentException("A side of the merge must exist.");
        }

        var ancestorContent = Read(repository, in ancestor);
        var ourContent = Read(repository, in ours);
        var theirContent = Read(repository, in theirs);

        var ancestorInput = new Input(ancestorContent.Span, ancestor?.Path, ancestor?.Mode ?? 0);
        var ourInput = new Input(ourContent.Span, ours?.Path, ours?.Mode ?? 0);
        var theirInput = new Input(theirContent.Span, theirs?.Path, theirs?.Mode ?? 0);

        return FromInputs(in ancestorInput, in ourInput, in theirInput, options);

        static ReadOnlyMemory<byte> Read(GitRepository repository, in GitIndexEntry? entry)
        {
            return entry is { } e ? repository.Objects.LookupBlob(in e.Id).GetRawContent() : default;
        }
    }

    /// <summary>
    /// Whether the content is binary: a NUL byte in the first 8000 bytes, or too large for xdiff.
    /// </summary>
    private static bool IsBinary(ReadOnlySpan<byte> content)
    {
        if (content.Length > XDiffMaxSize)
        {
            return true;
        }

        return content[..Math.Min(content.Length, BinarySampleSize)].Contains((byte)0);
    }

    /// <summary>Merges already normalized inputs.</summary>
    private static GitMergeFileResult FromInputs(
        in Input ancestor,
        in Input ours,
        in Input theirs,
        GitMergeFileOptions? options)
    {
        if (IsBinary(ancestor.Content) || IsBinary(ours.Content) || IsBinary(theirs.Content))
        {
            return Binary(in ours, in theirs, options);
        }

        return XDiffMerge(in ancestor, in ours, in theirs, options);
    }

    /// <summary>The binary merge: the favored side, or nothing.</summary>
    private static GitMergeFileResult Binary(in Input ours, in Input theirs, GitMergeFileOptions? options)
    {
        var favor = options?.Favor ?? GitMergeFileFavor.Normal;

        if (favor is not (GitMergeFileFavor.Ours or GitMergeFileFavor.Theirs))
        {
            return new GitMergeFileResult(false, null, GitFileMode.Unreadable, default);
        }

        ref readonly var favored = ref favor == GitMergeFileFavor.Ours ? ref ours : ref theirs;

        return new GitMergeFileResult(true, favored.Path, (GitFileMode)favored.Mode, favored.Content.ToArray());
    }

    /// <summary>The content merge with xdiff.</summary>
    private static GitMergeFileResult XDiffMerge(
        in Input ancestor,
        in Input ours,
        in Input theirs,
        GitMergeFileOptions? options)
    {
        options ??= new GitMergeFileOptions();

        var flags = options.Flags;
        var xdiffFlags = XDiffFlags.None;

        if ((flags & GitMergeFileFlags.IgnoreWhitespace) != 0)
        {
            xdiffFlags |= XDiffFlags.IgnoreWhitespace;
        }

        if ((flags & GitMergeFileFlags.IgnoreWhitespaceChange) != 0)
        {
            xdiffFlags |= XDiffFlags.IgnoreWhitespaceChange;
        }

        if ((flags & GitMergeFileFlags.IgnoreWhitespaceEol) != 0)
        {
            xdiffFlags |= XDiffFlags.IgnoreWhitespaceAtEOL;
        }

        if ((flags & GitMergeFileFlags.DiffPatience) != 0)
        {
            xdiffFlags |= XDiffFlags.PatienceDiff;
        }

        if ((flags & GitMergeFileFlags.DiffMinimal) != 0)
        {
            xdiffFlags |= XDiffFlags.NeedMinimal;
        }

        var style = XMergeStyle.Normal;

        if ((flags & GitMergeFileFlags.StyleDiff3) != 0)
        {
            style = XMergeStyle.Diff3;
        }

        if ((flags & GitMergeFileFlags.StyleZDiff3) != 0)
        {
            style = XMergeStyle.ZealousDiff3;
        }

        // A side's name is only written when it has content
        var parameters = new XMergeParameters
        {
            Flags = xdiffFlags,
            Level = (flags & GitMergeFileFlags.SimplifyAlnum) != 0 ? XMergeLevel.ZealousAlnum : XMergeLevel.Zealous,
            Style = style,
            Favor = (XMergeFavor)options.Favor,
            MarkerSize = options.MarkerSize,
            AncestorName = Name(ancestor.Content, options.AncestorLabel ?? ancestor.Path),
            Name1 = Name(ours.Content, options.OurLabel ?? ours.Path),
            Name2 = Name(theirs.Content, options.TheirLabel ?? theirs.Path)
        };

        byte[] merged = XDiff.Merge(ancestor.Content, ours.Content, theirs.Content, in parameters, out int conflicts);

        string? path = BestPath(ancestor.Path, ours.Path, theirs.Path);
        uint mode = BestMode(ancestor.Mode, ours.Mode, theirs.Mode);

        return new GitMergeFileResult(conflicts == 0, path, (GitFileMode)mode, merged);

        static byte[]? Name(ReadOnlySpan<byte> content, string? name)
        {
            return !content.IsEmpty && name != null ? Encoding.UTF8.GetBytes(name) : null;
        }
    }

    /// <summary>
    /// The path of the merge result: the path changed from the ancestor, or <see langword="null"/> when both sides
    /// changed it.
    /// </summary>
    internal static string? BestPath(string? ancestor, string? ours, string? theirs)
    {
        if (ancestor == null)
        {
            if (ours != null && theirs != null && string.Equals(ours, theirs, StringComparison.Ordinal))
            {
                return ours;
            }

            if (ours != null && theirs == null)
            {
                return ours;
            }

            if (theirs != null && ours == null)
            {
                return theirs;
            }

            return null;
        }

        if (ours != null && string.Equals(ancestor, ours, StringComparison.Ordinal))
        {
            return theirs;
        }

        if (theirs != null && string.Equals(ancestor, theirs, StringComparison.Ordinal))
        {
            return ours;
        }

        return null;
    }

    /// <summary>
    /// The mode of the merge result: without an ancestor, executable when a side is; otherwise the mode changed from the
    /// ancestor.
    /// </summary>
    internal static uint BestMode(uint ancestor, uint ours, uint theirs)
    {
        if (ancestor == 0)
        {
            return ours == (uint)GitFileMode.BlobExecutable || theirs == (uint)GitFileMode.BlobExecutable
                ? (uint)GitFileMode.BlobExecutable
                : (uint)GitFileMode.Blob;
        }

        if (ours != 0 && theirs != 0)
        {
            return ancestor == ours ? theirs : ours;
        }

        return 0;
    }
}
