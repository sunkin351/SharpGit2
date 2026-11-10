using System.Buffers;
using System.Text;
using System.Text.Unicode;

namespace SharpGit2.Managed.Index;

/// <summary>
/// Path handling for the index.
/// </summary>
/// <remarks>
/// <para>
/// Index paths are bytes on disk, and git sorts them byte-wise, or with an ASCII-only case fold when ignoring case.
/// Paths are kept as strings here; for valid UTF-8, comparing UTF-16 code units gives the same order as comparing the
/// UTF-8 bytes, except that surrogates (U+D800-U+DFFF) sort before U+E000-U+FFFF in UTF-16 but after them in UTF-8.
/// <see cref="FixupForByteOrder"/> corrects that.
/// </para>
/// <para>
/// A path that isn't valid UTF-8 keeps its raw bytes next to the (lossy) string, and is compared by those bytes.
/// </para>
/// </remarks>
internal static class GitIndexPath
{
    /// <summary>
    /// Decodes an on-disk path. <paramref name="raw"/> is only set when the bytes aren't valid UTF-8.
    /// </summary>
    public static string Decode(ReadOnlySpan<byte> bytes, out byte[]? raw)
    {
        raw = null;

        if (bytes.IsEmpty)
        {
            return "";
        }

        if (Utf8.IsValid(bytes))
        {
            return Encoding.UTF8.GetString(bytes);
        }

        raw = bytes.ToArray();
        return Encoding.UTF8.GetString(bytes);
    }

    public static int GetByteCount(string path, byte[]? raw)
    {
        return raw?.Length ?? Encoding.UTF8.GetByteCount(path);
    }

    public static byte[] GetBytes(string path, byte[]? raw)
    {
        return raw ?? Encoding.UTF8.GetBytes(path);
    }

    public static void Write(IBufferWriter<byte> writer, string path, byte[]? raw)
    {
        if (raw != null)
        {
            writer.Write(raw);
        }
        else
        {
            Encoding.UTF8.GetBytes(path, writer);
        }
    }

    /// <summary>
    /// Compares index paths byte-wise, or with an ASCII-only case fold when ignoring case.
    /// </summary>
    public static int Compare(string a, byte[]? rawA, string b, byte[]? rawB, bool ignoreCase)
    {
        if (rawA == null && rawB == null)
        {
            return Compare(a.AsSpan(), b.AsSpan(), ignoreCase);
        }

        return CompareBytes(GetBytes(a, rawA), GetBytes(b, rawB), ignoreCase);
    }

    /// <summary>
    /// Compares a search key with an entry's path.
    /// </summary>
    public static int Compare(ReadOnlySpan<char> key, string path, byte[]? raw, bool ignoreCase)
    {
        if (raw == null)
        {
            return Compare(key, path.AsSpan(), ignoreCase);
        }

        byte[]? pooled = null;
        int maxBytes = Encoding.UTF8.GetMaxByteCount(key.Length);
        Span<byte> keyBytes = maxBytes <= 512 ? stackalloc byte[512] : (pooled = ArrayPool<byte>.Shared.Rent(maxBytes));

        try
        {
            int written = Encoding.UTF8.GetBytes(key, keyBytes);
            return CompareBytes(keyBytes[..written], raw, ignoreCase);
        }
        finally
        {
            if (pooled != null)
            {
                ArrayPool<byte>.Shared.Return(pooled);
            }
        }
    }

    public static int Compare(ReadOnlySpan<char> a, ReadOnlySpan<char> b, bool ignoreCase)
    {
        int length = Math.Min(a.Length, b.Length);

        if (!ignoreCase)
        {
            int common = a.CommonPrefixLength(b);

            if (common < length)
            {
                return FixupForByteOrder(a[common]) - FixupForByteOrder(b[common]);
            }
        }
        else
        {
            for (int i = 0; i < length; ++i)
            {
                int ca = Utilities.ToLowerAscii(a[i]), cb = Utilities.ToLowerAscii(b[i]);

                if (ca != cb)
                {
                    return FixupForByteOrder(ca) - FixupForByteOrder(cb);
                }
            }
        }

        return a.Length - b.Length;
    }

    public static int CompareBytes(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, bool ignoreCase)
    {
        if (!ignoreCase)
        {
            return a.SequenceCompareTo(b);
        }

        int length = Math.Min(a.Length, b.Length);

        for (int i = 0; i < length; ++i)
        {
            int ca = Utilities.ToLowerAscii(a[i]), cb = Utilities.ToLowerAscii(b[i]);

            if (ca != cb)
            {
                return ca - cb;
            }
        }

        return a.Length - b.Length;
    }

    /// <summary>
    /// Whether a path starts with a prefix. Always case-sensitive.
    /// </summary>
    public static bool StartsWith(string path, byte[]? raw, ReadOnlySpan<char> prefix)
    {
        if (raw == null)
        {
            return path.AsSpan().StartsWith(prefix, StringComparison.Ordinal);
        }

        return raw.AsSpan().StartsWith(Encoding.UTF8.GetBytes(prefix.ToString()));
    }

    /// <summary>
    /// Maps a UTF-16 code unit so that comparing mapped values orders strings like their UTF-8 bytes.
    /// </summary>
    private static int FixupForByteOrder(int c)
    {
        if (c >= 0xD800)
        {
            // U+E000-U+FFFF move down into the surrogate range, surrogates move above them.
            return c >= 0xE000 ? c - 0x800 : c + 0x2000;
        }

        return c;
    }

}

/// <summary>
/// Orders index entries by path and then stage.
/// </summary>
internal sealed class GitIndexEntryComparer : IComparer<GitIndexEntry>
{
    public static readonly GitIndexEntryComparer CaseSensitive = new(false);
    public static readonly GitIndexEntryComparer IgnoreCase = new(true);

    private readonly bool ignoreCase;

    private GitIndexEntryComparer(bool ignoreCase)
    {
        this.ignoreCase = ignoreCase;
    }

    public static GitIndexEntryComparer Get(bool ignoreCase) => ignoreCase ? IgnoreCase : CaseSensitive;

    public int Compare(GitIndexEntry x, GitIndexEntry y) => Compare(in x, in y, this.ignoreCase);

    /// <remarks>
    /// When ignoring case, entries whose paths only differ in case are ordered case-sensitively, so the order is
    /// always the same.
    /// </remarks>
    public static int Compare(in GitIndexEntry x, in GitIndexEntry y, bool ignoreCase)
    {
        int diff = GitIndexPath.Compare(x.Path, x.RawPath, y.Path, y.RawPath, ignoreCase);

        if (diff == 0)
        {
            diff = x.Stage - y.Stage;
        }

        if (diff == 0 && ignoreCase)
        {
            diff = GitIndexPath.Compare(x.Path, x.RawPath, y.Path, y.RawPath, false);
        }

        return diff;
    }
}
