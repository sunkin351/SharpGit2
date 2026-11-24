using System.Buffers;
using System.Security.Cryptography;

namespace SharpGit2.Managed.Diff;

public sealed partial class GitDiff
{
    /// <summary>
    /// The patch id of the diff, like <c>git patch-id --stable</c>: a hash of the patch without whitespace, index
    /// lines, hunk headers or line numbers, that's the same for the same changes (whatever the order of the files).
    /// </summary>
    public GitObjectID GetPatchId()
    {
        var oidType = this.options.ObjectIdType;
        int size = oidType.HexSize / 2;

        Span<byte> result = stackalloc byte[GitObjectID.MaxHexSize / 2];
        result.Clear();

        using var hash = IncrementalHash.CreateHash(oidType.GetHashAlgorithmName());

        var line = new ArrayBufferWriter<byte>();
        var stripped = new ArrayBufferWriter<byte>();
        bool firstFile = true;

        foreach (var printed in this.Print(GitDiffFormat.PatchId))
        {
            var origin = printed.Line.Origin;

            if (origin is GitDiffLineType.ContextEOFNL or GitDiffLineType.AddEOFNL or GitDiffLineType.DeleteEOFNL)
            {
                continue;
            }

            line.Clear();
            DiffPrinter.AppendLine(line, printed.Line);

            StripSpaces(line.WrittenSpan, stripped);

            if (origin == GitDiffLineType.FileHDR && !firstFile)
            {
                FlushHunk(result[..size], hash);
            }

            hash.AppendData(stripped.WrittenSpan);

            if (origin == GitDiffLineType.FileHDR)
            {
                firstFile = false;
            }
        }

        FlushHunk(result[..size], hash);

        return new GitObjectID(oidType, result[..size]);
    }

    // Adds the hash so far to the result (with carries, from the first byte up) and starts a new one
    private static void FlushHunk(Span<byte> result, IncrementalHash hash)
    {
        Span<byte> digest = stackalloc byte[GitObjectID.MaxHexSize / 2];
        int written = hash.GetHashAndReset(digest);

        int carry = 0;

        for (int i = 0; i < result.Length && i < written; i++)
        {
            carry += result[i] + digest[i];
            result[i] = (byte)carry;
            carry >>= 8;
        }
    }

    // The line without whitespace; the line ends at a NUL byte.
    private static void StripSpaces(ReadOnlySpan<byte> line, ArrayBufferWriter<byte> output)
    {
        output.Clear();

        var span = output.GetSpan(line.Length);
        int length = 0;

        foreach (byte c in line)
        {
            if (c == 0)
            {
                break;
            }

            if (c is not ((byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\v' or (byte)'\f' or (byte)'\r'))
            {
                span[length++] = c;
            }
        }

        output.Advance(length);
    }
}
