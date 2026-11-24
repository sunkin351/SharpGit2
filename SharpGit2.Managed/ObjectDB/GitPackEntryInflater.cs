using System.Buffers;
using System.IO.Compression;
using System.IO.Hashing;
using System.Security.Cryptography;

namespace SharpGit2.Managed.ObjectDB;

internal enum GitPackEntryInflateResult
{
    /// <summary>The entry's zlib stream has ended, checksum included.</summary>
    Complete,

    /// <summary>All of the data available has been used, and the entry hasn't ended yet. Continue once more data has arrived.</summary>
    Incomplete
}

/// <summary>
/// Inflates the zlib data of the entries of a pack which is still arriving, one entry at a time.
/// An entry cut off where the data ends so far continues when more data arrives, using the stream kept between appends.
/// </summary>
/// <remarks>
/// The entries of a pack do not state how long they are, so an entry ends where its zlib stream does.
/// The data is read back from the pack file, which only ever grows, so data read ahead stays valid between calls.
/// </remarks>
internal sealed class GitPackEntryInflater : IDisposable
{
    private const int InputBufferSize = 16 * 1024;

    private readonly ZLibDecoder decoder = new();
    private readonly Crc32 crc = new();
    private readonly byte[] input = new byte[InputBufferSize];

    // input[inputStart..inputEnd] holds the data just before filePosition which the decoder hasn't consumed yet.
    private int inputStart, inputEnd;
    private long filePosition;
    private long remaining;

    /// <summary>Whether an entry has been started and hasn't ended yet.</summary>
    public bool IsActive { get; private set; }

    /// <summary>The position just past the end of the entry, once it is complete.</summary>
    public long EndPosition { get; private set; }

    /// <summary>The CRC-32 of the whole entry, its header included, once it is complete.</summary>
    public uint Crc32 { get; private set; }

    public void Dispose()
    {
        this.decoder.Dispose();
    }

    /// <summary>
    /// Starts on the entry at <paramref name="entryStart"/>, whose zlib data begins at <paramref name="dataStart"/>.
    /// </summary>
    /// <param name="pack">The (partial) pack file, which must hold everything up to <paramref name="dataStart"/>.</param>
    /// <param name="declaredSize">The inflated size the entry's header states.</param>
    /// <param name="entryStart">Where the entry starts, its header included.</param>
    /// <param name="dataStart">Where the zlib data of the entry starts.</param>
    public void Begin(FileStream pack, long entryStart, long dataStart, long declaredSize)
    {
        this.decoder.Reset();
        this.crc.Reset();

        // The entry's header goes into its CRC as well.
        Span<byte> header = stackalloc byte[64];
        int headerLength = checked((int)(dataStart - entryStart));
        header = header[..headerLength];

        pack.Position = entryStart;
        pack.ReadExactly(header);
        this.crc.Append(header);

        this.inputStart = this.inputEnd = 0;
        this.filePosition = dataStart;
        this.remaining = declaredSize;
        this.EndPosition = 0;
        this.Crc32 = 0;
        this.IsActive = true;
    }

    /// <summary>
    /// Inflates as much of the entry as the data available allows.
    /// </summary>
    /// <param name="pack">The (partial) pack file.</param>
    /// <param name="buffer">Scratch space for the inflated data. Must not be empty.</param>
    /// <param name="hash">If not null, receives the inflated data.</param>
    /// <param name="capture">If not null, receives the inflated data.</param>
    /// <exception cref="InvalidDataException">The compressed data is corrupt, or does not inflate to the declared size.</exception>
    public GitPackEntryInflateResult Continue(FileStream pack, Span<byte> buffer, IncrementalHash? hash, IBufferWriter<byte>? capture)
    {
        if (!this.IsActive)
        {
            throw new InvalidOperationException("No entry has been started!");
        }

        while (true)
        {
            if (this.inputStart == this.inputEnd && this.filePosition < pack.Length)
            {
                pack.Position = this.filePosition;
                int read = pack.Read(this.input);

                this.inputStart = 0;
                this.inputEnd = read;
                this.filePosition += read;
            }

            var source = this.input.AsSpan(this.inputStart, this.inputEnd - this.inputStart);

            // One byte more than is still expected is always offered. ZLibDecoder doesn't read anything when it has
            // nowhere to write, not even the checksum at the end, and the spare byte catches data that is too long.
            var destination = this.remaining < buffer.Length ? buffer[..((int)this.remaining + 1)] : buffer;

            var status = this.decoder.Decompress(source, destination, out int consumed, out int written);

            this.crc.Append(source[..consumed]);
            this.inputStart += consumed;

            if (written > this.remaining)
            {
                throw new InvalidDataException("Decompressed object size does not match expected size!");
            }

            this.remaining -= written;

            if (written > 0)
            {
                var chunk = destination[..written];

                hash?.AppendData(chunk);
                capture?.Write(chunk);
            }

            switch (status)
            {
                case OperationStatus.Done:
                    if (this.remaining != 0)
                    {
                        throw new InvalidDataException("Decompressed object size does not match expected size!");
                    }

                    this.EndPosition = this.filePosition - (this.inputEnd - this.inputStart);
                    this.Crc32 = this.crc.GetCurrentHashAsUInt32();
                    this.IsActive = false;
                    return GitPackEntryInflateResult.Complete;
                case OperationStatus.DestinationTooSmall:
                    break;
                case OperationStatus.NeedMoreData:
                    if (this.inputStart == this.inputEnd && this.filePosition >= pack.Length)
                    {
                        return GitPackEntryInflateResult.Incomplete;
                    }

                    break;
                default:
                    throw new InvalidDataException("Pack entry has corrupt compressed data!");
            }

            // Both input and room for output were given, so the decoder has to do something with them.
            if (consumed == 0 && written == 0 && !source.IsEmpty)
            {
                throw new InvalidDataException("Pack entry has corrupt compressed data!");
            }
        }
    }
}
