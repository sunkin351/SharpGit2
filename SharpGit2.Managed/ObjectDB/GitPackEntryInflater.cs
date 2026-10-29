using System.Buffers;
using System.IO.Compression;
using System.Security.Cryptography;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.ObjectDB;

internal enum GitPackEntryInflateResult
{
    /// <summary>The entry's compressed data ends within the data that is available.</summary>
    Complete,

    /// <summary>The data available ended before the end of the entry. More data is needed to know where the entry ends.</summary>
    Incomplete
}

/// <summary>
/// Inflates the zlib data of a single entry in a pack file, finding out where that data ends.
/// This is the only part of <see cref="GitIndexer"/> that depends on how the compressed data is read,
/// so that it can be replaced as a whole by the .NET 11 compression primitives.
/// </summary>
/// <remarks>
/// The pack entries do not state how long they are, so the end of the entry is the end of its zlib stream.
/// <see cref="ZLibStream"/> neither reports data that ends early nor how much of the input it consumed, which is
/// worked around here: a zlib stream that isn't finished consumes <i>all</i> of the input it is given,
/// whereas a finished one leaves behind any bytes that follow it. So if the stream stops short of the data that is available,
/// the entry is complete. If it uses up everything, then the entry might have been cut off, and it is
/// reported as incomplete, as there is no telling whether the checksum at the end of the stream is yet to come.
/// </remarks>
internal static class GitPackEntryInflater
{
    /// <summary>
    /// Inflates the entry whose compressed data begins at <paramref name="dataStart"/>.
    /// </summary>
    /// <param name="pack">The (partial) pack file.</param>
    /// <param name="dataStart">The position of the start of the entry's zlib data</param>
    /// <param name="declaredSize">The inflated size the entry's header states</param>
    /// <param name="buffer">Scratch space</param>
    /// <param name="hash">If not null, receives the inflated data</param>
    /// <param name="capture">If not null, receives the inflated data</param>
    /// <param name="endPosition">The position just past the end of the entry. Only meaningful if the result is <see cref="GitPackEntryInflateResult.Complete"/>.</param>
    /// <exception cref="InvalidDataException">The compressed data is corrupt, or does not inflate to the declared size.</exception>
    public static GitPackEntryInflateResult Inflate(
        FileStream pack,
        long dataStart,
        long declaredSize,
        Span<byte> buffer,
        IncrementalHash? hash,
        IBufferWriter<byte>? capture,
        out long endPosition)
    {
        long available = pack.Length;

        pack.Position = dataStart;

        using var zstream = new ZLibStream(pack, CompressionMode.Decompress, leaveOpen: true);

        long produced = 0;
        int read;
        while ((read = zstream.Read(buffer)) > 0)
        {
            produced += read;

            if (produced > declaredSize)
            {
                throw new InvalidDataException("Decompressed object size does not match expected size!");
            }

            var chunk = buffer[..read];

            hash?.AppendData(chunk);
            capture?.Write(chunk);
        }

        endPosition = pack.Position - Utilities.GetExcessRead(zstream);

        if (endPosition >= available)
        {
            return GitPackEntryInflateResult.Incomplete;
        }

        // The stream finished, with data left over. If it didn't amount to the declared size, nothing more can change that.
        if (produced != declaredSize)
        {
            throw new InvalidDataException("Decompressed object size does not match expected size!");
        }

        return GitPackEntryInflateResult.Complete;
    }
}
