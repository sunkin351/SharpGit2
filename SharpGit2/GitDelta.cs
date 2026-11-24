using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

using CommunityToolkit.HighPerformance.Buffers;

namespace SharpGit2.Managed;

internal static class GitDelta
{
    internal static void Apply(ReadOnlySpan<byte> @base, ReadOnlySpan<byte> rawDelta, IBufferWriter<byte> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        // Malformed size headers throw. Valid but huge ones, up to ulong.MaxValue, fail the checks below
        ulong baseSize = HeaderSize(rawDelta, out int consumed);
        ulong resultSize = HeaderSize(rawDelta.Slice(consumed), out int consumed2);

        if (baseSize != (ulong)@base.Length)
        {
            throw new ArgumentException("Failed to apply delta: Base size does not match given data!");
        }

        ThrowIfObjectTooLarge(resultSize);

        int resultSZ = (int)resultSize; // The limit cannot exceed int.MaxValue

        int i = consumed + consumed2;
        long written = 0;
        while (i < rawDelta.Length)
        {
            byte cmd = rawDelta[i++];

            if ((cmd & 0x80) != 0)
            {
                int off = 0, len = 0;

                if ((cmd & 0x01) != 0)
                {
                    if ((uint)i < (uint)rawDelta.Length)
                    {
                        off |= rawDelta[i++];
                    }
                    else
                    {
                        goto fail_delta_too_short;
                    }
                }

                if ((cmd & 0x02) != 0)
                {
                    if ((uint)i < (uint)rawDelta.Length)
                    {
                        off |= rawDelta[i++] << 8;
                    }
                    else
                    {
                        goto fail_delta_too_short;
                    }
                }

                if ((cmd & 0x04) != 0)
                {
                    if ((uint)i < (uint)rawDelta.Length)
                    {
                        off |= rawDelta[i++] << 16;
                    }
                    else
                    {
                        goto fail_delta_too_short;
                    }
                }

                if ((cmd & 0x08) != 0)
                {
                    if ((uint)i < (uint)rawDelta.Length)
                    {
                        off |= rawDelta[i++] << 24;
                    }
                    else
                    {
                        goto fail_delta_too_short;
                    }
                }

                if ((cmd & 0x10) != 0)
                {
                    if ((uint)i < (uint)rawDelta.Length)
                    {
                        len |= rawDelta[i++];
                    }
                    else
                    {
                        goto fail_delta_too_short;
                    }
                }

                if ((cmd & 0x20) != 0)
                {
                    if ((uint)i < (uint)rawDelta.Length)
                    {
                        len |= rawDelta[i++] << 8;
                    }
                    else
                    {
                        goto fail_delta_too_short;
                    }
                }

                if ((cmd & 0x40) != 0)
                {
                    if ((uint)i < (uint)rawDelta.Length)
                    {
                        len |= rawDelta[i++] << 16;
                    }
                    else
                    {
                        goto fail_delta_too_short;
                    }
                }

                if (len == 0)
                {
                    len = 0x10000;
                }

                if ((ulong)(uint)off + (uint)len > (ulong)@base.Length)
                {
                    throw new InvalidDataException("Failed to apply delta! Invalid offset + length");
                }

                if (len > resultSZ - written)
                {
                    goto fail_result_overrun;
                }

                destination.Write(@base.Slice(off, len));
                written += len;
            }
            else if (cmd != 0)
            {
                int length = cmd;

                if (length > rawDelta.Length - i)
                {
                    goto fail_delta_too_short;
                }

                if (length > resultSZ - written)
                {
                    goto fail_result_overrun;
                }

                destination.Write(rawDelta.Slice(i, length));

                i += length;
                written += length;
            }
            else
            {
                // cmd == 0 is reserved for future encodings.
                throw new InvalidDataException("Delta Instruction with numeric value 0x00 is reserved and is invalid");
            }
        }

        if (written != resultSZ)
        {
            throw new InvalidDataException("Failed to apply delta: Result size does not match given data!");
        }

        return;

    fail_delta_too_short:
        throw new InvalidDataException("Failed to apply delta! Delta truncated!");

    fail_result_overrun:
        throw new InvalidDataException("Failed to apply delta: Result size does not match given data!");
    }

    private static void ThrowIfObjectTooLarge(ulong size)
    {
        if (size > (ulong)GitOptions.MaxPackObjectSize)
        {
            ThrowObjectTooLarge(size);
        }
    }

    // A negative size is not valid either, so it ends up as a huge ulong that is reported as too large
    private static void ThrowIfObjectTooLarge(long size) => ThrowIfObjectTooLarge(unchecked((ulong)size));

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowObjectTooLarge(ulong size)
    {
        throw new GitObjectDatabaseException(
            $"Failed to apply delta: Overly large object! ({size} bytes, but the limit is {GitOptions.MaxPackObjectSize} bytes)");
    }

    internal static ulong HeaderSize(ReadOnlySpan<byte> delta, out int consumed)
    {
        const int maxIntegerChain = 64 / 7 + 1; // 64 bits, 7 bits per byte, '+ 1' factors in the remainder

        int idx;
        if (Vector128.IsHardwareAccelerated && delta.Length >= Vector128<byte>.Count)
        {
            Debug.Assert(Vector128<byte>.Count > maxIntegerChain);
            Debug.Assert(Vector128<byte>.Count == 16);
            idx = Vector128.IndexOfWhereAllBitsSet(
                Vector128.LessThan(
                    Vector128.Create(delta),
                    Vector128.Create((byte)0x80)));
        }
        else
        {
            idx = ((uint)delta.Length <= 16u ? delta : delta.Slice(0, 16))
                .IndexOfAnyInRange((byte)0, (byte)127);
        }

        if (idx < 0 || idx + 1 > maxIntegerChain)
        {
            throw new InvalidDataException("Invalid Delta: Invalid integer header size!");
        }

        try
        {
            ulong result = 0;
            int i = 0, shift = 0;
            byte c;

            do
            {
                c = delta[i++];

                result |= checked((ulong)(c & 0x7f) * (1ul << shift));
                shift += 7;
            }
            while ((c & 0x80) != 0);

            consumed = i;

            return result;
        }
        catch (OverflowException e)
        {
            throw new InvalidDataException("Invalid Delta: Invalid integer header size! (Decode overflow)", e);
        }
    }

    public static (long baseSize, long resultSize) ReadHeaderFromStream(Stream stream)
    {
        var source = new DataBuffer<StreamDataSource>(new StreamDataSource(stream), stackalloc byte[32]);

        return ReadHeader(ref source);
    }

    private static (long baseSize, long resultSize) ReadHeader<TSource>(ref DataBuffer<TSource> source)
        where TSource : IDataSource, allows ref struct
    {
        source.EnsureBuffered(20);

        var data = source.buffer.Slice(source.bufferPosition, source.bufferedAmount - source.bufferPosition);

        ulong x = HeaderSize(data, out int consumed);
        ulong y = HeaderSize(data.Slice(consumed), out int consumed2);

        // No real object has a size that doesn't fit in 63 bits. This is not about the object size limit, which is
        // enforced where memory is about to be used, as this is also what reads the header of an object to report its size.
        if (x > long.MaxValue || y > long.MaxValue)
        {
            throw new InvalidDataException("Invalid Delta: Invalid size in header!");
        }

        long baseSize = (long)x;
        long resultSize = (long)y;

        source.bufferPosition += consumed + consumed2;

        return (baseSize, resultSize);
    }

    internal enum InstructionType
    {
        Invalid = 0,
        BaseOffsetLength = 1,
        Insert = 2
    }

    [DebuggerDisplay("{Type}, [{Offset}, {Length}]")]
    internal readonly struct Instruction(InstructionType type, int offset, int length)
    {
        public InstructionType Type { get; } = type;
        public int Offset { get; } = offset;
        public int Length { get; } = length;

        public Instruction Slice(int start)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(start);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(start, this.Length);

            Debug.Assert(this.Offset >= 0 && this.Length > 0);

            return new Instruction(this.Type, checked(this.Offset + start), this.Length - start);
        }

        public Instruction Slice(int start, int length)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(start);
            ArgumentOutOfRangeException.ThrowIfNegative(length);

            Debug.Assert(this.Offset >= 0 && this.Length > 0);

            ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)start + (uint)length, (uint)this.Length);

            return new Instruction(this.Type, checked(this.Offset + start), length);
        }
    }

    internal sealed class Merger : IDisposable
    {
        public long ExpectedInputSize { get; private set; }
        public long ExpectedOutputSize { get; private set; }

        private List<Instruction> currentInstructions = new(32);
        private List<Instruction>? instructionBuffer;
        private byte[]? insertData;

        private bool initialized;
        private bool disposed;

        public int LastDeltaByteSize { get; private set; }

        /// <summary>
        /// Makes the merger ready to merge a different chain of deltas, as if it was new, keeping the memory it has grown.
        /// </summary>
        public void Reset()
        {
            if (this.insertData != null)
            {
                ArrayPool<byte>.Shared.Return(this.insertData);
                this.insertData = null;
            }

            this.currentInstructions.Clear();
            this.instructionBuffer?.Clear();

            this.initialized = false;
            this.ExpectedInputSize = 0;
            this.ExpectedOutputSize = 0;
            this.LastDeltaByteSize = 0;
        }

        /// <summary>Ends the life of the merger. It can't be used afterwards, unlike after <see cref="Reset"/>.</summary>
        public void Dispose()
        {
            if (this.disposed)
                return;

            this.Reset();
            this.disposed = true;
        }

        public void AddDelta(Stream rawDelta)
        {
            this.AddDelta(new StreamDataSource(rawDelta));
        }

        public void AddDelta(ReadOnlySpan<byte> rawDelta)
        {
            this.AddDelta(new SpanDataSource(rawDelta));
        }

        private void AddDelta<TSource>(TSource source)
            where TSource : IDataSource, allows ref struct
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);

            var buffer = new DataBuffer<TSource>(source, stackalloc byte[256]);
            InsertDataBuilder insertDataBuilder = default;
            long[]? offsetArray = null;
            bool succeeded = false;

            try
            {
                if (this.initialized)
                {
                    Debug.Assert(this.insertData != null);

                    (long input, long output) = ReadHeader(ref buffer);

                    if (this.ExpectedOutputSize != input)
                    {
                        throw new InvalidDataException("Invalid Delta: Unexpected input size!");
                    }

                    ThrowIfObjectTooLarge(output);

                    var originalInstructions = this.currentInstructions;

                    offsetArray = ArrayPool<long>.Shared.Rent(originalInstructions.Count);
                    Span<long> offsets = offsetArray.AsSpan(0, originalInstructions.Count);

                    long outputLength = 0;
                    for (int i = 0; i < originalInstructions.Count; ++i)
                    {
                        offsets[i] = outputLength;

                        outputLength += originalInstructions[i].Length;
                    }

                    Debug.Assert(outputLength == this.ExpectedOutputSize);

                    var instructionList = this.instructionBuffer ?? new List<Instruction>(32);
                    long actualOutputSize = 0;

                    insertDataBuilder = new InsertDataBuilder(this.insertData.Length);

                    while (TryReadInstruction(ref buffer, ref insertDataBuilder, outputLength, out var instruction))
                    {
                        actualOutputSize += instruction.Length;

                        // Don't keep collecting instructions once the delta has produced more than it declared
                        if (actualOutputSize > output)
                        {
                            throw new InvalidDataException("Invalid Delta: Output size does not match expected size!");
                        }

                        if (instruction.Type == InstructionType.Insert)
                        {
                            instructionList.Add(instruction);
                            continue;
                        }

                        Debug.Assert(instruction.Type == InstructionType.BaseOffsetLength);

                        long instructionOffset = unchecked((uint)instruction.Offset);

                        int index = offsets.BinarySearch(instructionOffset);

                        if (index < 0)
                        {
                            index = ~index - 1;

                            Debug.Assert((uint)index < (uint)offsets.Length);
                        }

                        int startAt = checked((int)(instructionOffset - offsets[index]));
                        Debug.Assert(startAt >= 0);

                        var currentInstruction = originalInstructions[index];

                        if (startAt + instruction.Length > currentInstruction.Length)
                        {
                            instructionList.Add(AdjustIfInsert(ref insertDataBuilder, this.insertData!, currentInstruction[startAt..]));

                            int instructionLength = instruction.Length - (currentInstruction.Length - startAt);

                            for (int i = index + 1; instructionLength > 0; ++i)
                            {
                                Debug.Assert((uint)i < (uint)originalInstructions.Count);

                                currentInstruction = originalInstructions[i];

                                int instrLen = currentInstruction.Length;

                                Debug.Assert(instrLen > 0);

                                if (instrLen > instructionLength)
                                {
                                    instructionList.Add(
                                        AdjustIfInsert(
                                            ref insertDataBuilder,
                                            this.insertData!,
                                            currentInstruction[..instructionLength]));
                                    break;
                                }

                                instructionList.Add(
                                    AdjustIfInsert(
                                        ref insertDataBuilder,
                                        this.insertData!,
                                        originalInstructions[i]));
                                instructionLength -= instrLen;
                            }
                        }
                        else
                        {
                            instructionList.Add(
                                AdjustIfInsert(
                                    ref insertDataBuilder,
                                    this.insertData!,
                                    currentInstruction.Slice(startAt, instruction.Length)));
                        }
                    }

                    if (actualOutputSize != output)
                    {
                        throw new InvalidDataException("Invalid Delta: Output size does not match expected size!");
                    }

                    Debug.Assert(instructionList.All(x => x.Length > 0));

                    MergeConsecutiveInstructions(instructionList);

                    Debug.Assert(instructionList.Sum(x => (long)x.Length) == output);

                    this.ExpectedOutputSize = output;

                    byte[] tmp = this.insertData;
                    this.insertData = null;
                    ArrayPool<byte>.Shared.Return(tmp);

                    this.insertData = insertDataBuilder.GetResultArray();

                    originalInstructions.Clear();

                    this.currentInstructions = instructionList;
                    this.instructionBuffer = originalInstructions; // cache the list object to remove as many allocations as possible on subsequent calls

                    [MethodImpl(MethodImplOptions.AggressiveInlining)]
                    static Instruction AdjustIfInsert(ref InsertDataBuilder insertDataBuilder, byte[] insertArray, Instruction instruction)
                    {
                        if (instruction.Type == InstructionType.Insert)
                        {
                            instruction = insertDataBuilder.Add(insertArray.AsSpan(instruction.Offset, instruction.Length));
                        }

                        return instruction;
                    }
                }
                else
                {
                    (this.ExpectedInputSize, this.ExpectedOutputSize) = ReadHeader(ref buffer);

                    ThrowIfObjectTooLarge(this.ExpectedOutputSize);

                    insertDataBuilder = new InsertDataBuilder();

                    // The declared output size is only worth anything if the instructions are made to match it.
                    // A copy instruction can produce 16 MiB each, so a tiny delta could otherwise expand to far more than declared.
                    long producedSize = 0;

                    while (TryReadInstruction(ref buffer, ref insertDataBuilder, this.ExpectedInputSize, out var instruction))
                    {
                        producedSize += instruction.Length;

                        if (producedSize > this.ExpectedOutputSize)
                        {
                            throw new InvalidDataException("Invalid Delta: Output size does not match expected size!");
                        }

                        this.currentInstructions.Add(instruction);
                    }

                    if (producedSize != this.ExpectedOutputSize)
                    {
                        throw new InvalidDataException("Invalid Delta: Output size does not match expected size!");
                    }

                    MergeConsecutiveInstructions(this.currentInstructions);

                    this.insertData = insertDataBuilder.GetResultArray();
                    this.initialized = true;
                }

                this.LastDeltaByteSize = buffer.ReadAmount;
                succeeded = true;
            }
            finally
            {
                if (offsetArray != null)
                    ArrayPool<long>.Shared.Return(offsetArray);

                insertDataBuilder.Dispose();

                // A delta which failed part way leaves the lists and sizes out of step with each other
                if (!succeeded)
                {
                    this.Reset();
                }
            }
        }

        private static bool TryReadInstruction<TSource>(ref DataBuffer<TSource> source, ref InsertDataBuilder insertDataBuilder, long expectedInputSize, out Instruction instruction)
            where TSource : IDataSource, allows ref struct
        {
            if (!source.TryGetNextByte(out byte instructionByte))
            {
                instruction = default;
                return false;
            }

            if ((instructionByte & 0x80) != 0)
            {
                source.EnsureBuffered(BitOperations.PopCount((uint)instructionByte & 0x7f));

                uint off = 0;
                int len = 0;

                if ((instructionByte & 0x01) != 0)
                {
                    off |= source.GetNextByte();
                }

                if ((instructionByte & 0x02) != 0)
                {
                    off |= (uint)source.GetNextByte() << 8;
                }

                if ((instructionByte & 0x04) != 0)
                {
                    off |= (uint)source.GetNextByte() << 16;
                }

                if ((instructionByte & 0x08) != 0)
                {
                    off |= (uint)source.GetNextByte() << 24;
                }

                if ((instructionByte & 0x10) != 0)
                {
                    len |= source.GetNextByte();
                }

                if ((instructionByte & 0x20) != 0)
                {
                    len |= source.GetNextByte() << 8;
                }

                if ((instructionByte & 0x40) != 0)
                {
                    len |= source.GetNextByte() << 16;
                }

                if (len == 0)
                {
                    len = 0x10000;
                }

                if (unchecked((ulong)off + (uint)len) > (ulong)expectedInputSize)
                {
                    throw new InvalidDataException("Out of Bounds offset + length in delta!");
                }

                instruction = new Instruction(InstructionType.BaseOffsetLength, unchecked((int)off), len);
            }
            else if (instructionByte > 0)
            {
                Debug.Assert(instructionByte < 128);
                source.EnsureBuffered(instructionByte);

                int available = source.bufferedAmount - source.bufferPosition;

                if (available < instructionByte)
                {
                    throw new EndOfStreamException();
                }

                instruction = insertDataBuilder.Add(source.buffer.Slice(source.bufferPosition, instructionByte));

                source.bufferPosition += instructionByte;
            }
            else
            {
                // instruction 0x00 is reserved for future use
                throw new InvalidDataException("Invalid delta instruction byte!");
            }

            return true;
        }

        /// <summary>
        /// Optimize instruction count, fold consecutive insertions into one big insertion
        /// </summary>
        /// <param name="instructions"></param>
        private static void MergeConsecutiveInstructions(List<Instruction> instructions)
        {
            if (instructions.Count < 2)
            {
                return;
            }

            // One pass, moving what is kept to the front, as removing from the middle of a list moves everything after it
            var span = CollectionsMarshal.AsSpan(instructions);
            int last = 0;

            for (int i = 1; i < span.Length; ++i)
            {
                var currentInstruction = span[last];
                var nextInstruction = span[i];

                Debug.Assert(Enum.IsDefined(currentInstruction.Type) && currentInstruction.Type != InstructionType.Invalid);
                Debug.Assert(Enum.IsDefined(nextInstruction.Type) && nextInstruction.Type != InstructionType.Invalid);

                if (currentInstruction.Type == nextInstruction.Type)
                {
                    switch (currentInstruction.Type)
                    {
                        case InstructionType.BaseOffsetLength:
                        {
                            long offset = unchecked((uint)currentInstruction.Offset);
                            long offset2 = unchecked((uint)nextInstruction.Offset);
                            int length = currentInstruction.Length;
                            int length2 = nextInstruction.Length;

                            if (offset + length == offset2 && (uint)length + (uint)length2 <= 0x00ffffff)
                            {
                                span[last] = new Instruction(InstructionType.BaseOffsetLength, (int)(uint)offset, length + length2);
                                continue;
                            }

                            break;
                        }
                        case InstructionType.Insert:
                            if (currentInstruction.Offset + currentInstruction.Length == nextInstruction.Offset)
                            {
                                span[last] = new Instruction(
                                    InstructionType.Insert,
                                    currentInstruction.Offset,
                                    currentInstruction.Length + nextInstruction.Length);
                                continue;
                            }

                            break;
                    }
                }

                span[++last] = nextInstruction;
            }

            instructions.RemoveRange(last + 1, instructions.Count - (last + 1));
        }

        public void Apply(ReadOnlySpan<byte> inputData, IBufferWriter<byte> output)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);

            if (inputData.Length != this.ExpectedInputSize)
            {
                ThrowDeltaInputSizeMismatch();
            }

            if (output is ArrayBufferWriter<byte> or ArrayPoolBufferWriter<byte>)
            {
                foreach (var instruction in this.currentInstructions)
                {
                    switch (instruction.Type)
                    {
                        case InstructionType.BaseOffsetLength:
                        {
                            inputData.Slice(instruction.Offset, instruction.Length).CopyTo(output.GetSpan(instruction.Length));
                            break;
                        }
                        case InstructionType.Insert:
                        {
                            this.insertData.AsSpan(instruction.Offset, instruction.Length).CopyTo(output.GetSpan(instruction.Length));
                            break;
                        }
                        default:
                            throw new UnreachableException();
                    }

                    output.Advance(instruction.Length);
                }
            }
            else
            {
                foreach (var instruction in this.currentInstructions)
                {
                    switch (instruction.Type)
                    {
                        case InstructionType.BaseOffsetLength:
                        {
                            output.Write(inputData.Slice(instruction.Offset, instruction.Length));
                            break;
                        }
                        case InstructionType.Insert:
                        {
                            output.Write(this.insertData.AsSpan(instruction.Offset, instruction.Length));
                            break;
                        }
                        default:
                            throw new UnreachableException();
                    }
                }
            }
        }

        public void Apply(Stream inputStream, IBufferWriter<byte> output)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);

            ArgumentNullException.ThrowIfNull(inputStream);
            ArgumentNullException.ThrowIfNull(output);

            using var reader = this.OpenReadStream(inputStream, leaveOpen: true);

            int read;
            while ((read = reader.Read(output.GetSpan(DeltaApplyBufferSize))) > 0)
            {
                output.Advance(read);
            }
        }

        public void Apply(Stream inputStream, Stream outputStream)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);

            ArgumentNullException.ThrowIfNull(inputStream);
            ArgumentNullException.ThrowIfNull(outputStream);

            if (!outputStream.CanWrite)
            {
                throw new ArgumentException("Output stream cannot be written to!");
            }

            using var reader = this.OpenReadStream(inputStream, leaveOpen: true);

            reader.CopyTo(outputStream);
        }

        private const int DeltaApplyBufferSize = 8 * 1024;

        /// <summary>
        /// The largest base which is buffered in memory when the deltas need random access to it. Larger bases go to a temporary file.
        /// </summary>
        public long BaseMemoryLimit { get; set; } = Constants.DeltaBaseMemoryLimit;

        /// <summary>
        /// Whether the merged deltas only copy from the base moving forward, so that the base can be read in a single pass.
        /// </summary>
        private bool ReadsBaseSequentially()
        {
            long nextAllowed = 0;

            foreach (var instruction in CollectionsMarshal.AsSpan(this.currentInstructions))
            {
                if (instruction.Type == InstructionType.BaseOffsetLength)
                {
                    long offset = unchecked((uint)instruction.Offset);

                    if (offset < nextAllowed)
                    {
                        return false;
                    }

                    nextAllowed = offset + instruction.Length;
                }
            }

            return true;
        }

        /// <summary>
        /// Opens a stream which produces the result of applying the merged deltas to the base.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A base which can't seek is read in a single pass when the deltas allow it. Otherwise it is first copied into memory
        /// (up to <see cref="BaseMemoryLimit"/>) or into a temporary file, which is removed when the stream is disposed.
        /// </para>
        /// <para>
        /// The merger must not be used, reset or disposed until the returned stream is disposed.
        /// If this method throws, nothing was taken over and <paramref name="onDisposed"/> isn't called.
        /// </para>
        /// </remarks>
        /// <param name="baseInput">The base object's contents.</param>
        /// <param name="leaveOpen">Whether <paramref name="baseInput"/> stays open after the returned stream is disposed.</param>
        /// <param name="onDisposed">Called once the returned stream is disposed, after the base has been released.</param>
        public Stream OpenReadStream(Stream baseInput, bool leaveOpen = false, Action? onDisposed = null)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            ArgumentNullException.ThrowIfNull(baseInput);

            if (!baseInput.CanRead)
            {
                throw new ArgumentException("Input stream cannot be read from!");
            }

            Stream input = baseInput;
            bool ownsInput = !leaveOpen;
            bool seekable = baseInput.CanSeek;

            if (seekable)
            {
                if (baseInput.Length != this.ExpectedInputSize)
                {
                    ThrowDeltaInputSizeMismatch();
                }
            }
            else if (!this.ReadsBaseSequentially())
            {
                input = this.CopyBaseForRandomAccess(baseInput);
                seekable = true;

                if (!leaveOpen)
                {
                    baseInput.Dispose();
                }

                ownsInput = true;
            }

            return new DeltaReadStream(this, input, ownsInput, seekable, onDisposed);
        }

        private Stream CopyBaseForRandomAccess(Stream source)
        {
            long size = this.ExpectedInputSize;

            Stream destination;
            if (size <= this.BaseMemoryLimit)
            {
                destination = GitRepository.StreamManager.GetStream("GitDelta_InputTemporary", size);
            }
            else
            {
                destination = new FileStream(
                    Path.Combine(Path.GetTempPath(), $"sharpgit2-delta-{Guid.NewGuid():N}.tmp"),
                    new FileStreamOptions
                    {
                        Mode = FileMode.CreateNew,
                        Access = FileAccess.ReadWrite,
                        Share = FileShare.None,
                        Options = FileOptions.DeleteOnClose | FileOptions.RandomAccess,
                        UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    });
            }

            byte[] buffer = ArrayPool<byte>.Shared.Rent(81920);
            try
            {
                long total = 0;
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += read;

                    if (total > size)
                    {
                        ThrowDeltaInputSizeMismatch();
                    }

                    destination.Write(buffer, 0, read);
                }

                if (total != size)
                {
                    ThrowDeltaInputSizeMismatch();
                }

                destination.Position = 0;
                return destination;
            }
            catch
            {
                destination.Dispose();
                throw;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        private sealed class DeltaReadStream : Stream
        {
            private readonly Instruction[] instructions;
            private readonly byte[]? insertData;
            private readonly long expectedOutputSize;
            private readonly long expectedInputSize;
            private readonly bool ownsInput;
            private readonly bool seekable;
            private Action? onDisposed;
            private Stream? input;
            private byte[]? skipBuffer;

            private int nextInstruction;
            private InstructionType currentType;
            private int remaining;
            private int insertPosition;
            private long inputPosition;
            private long written;
            private bool finished;

            public DeltaReadStream(Merger merger, Stream input, bool ownsInput, bool seekable, Action? onDisposed)
            {
                // Taken as a copy, so the stream doesn't depend on the merger's list being left alone.
                this.instructions = merger.currentInstructions.ToArray();
                this.insertData = merger.insertData;
                this.expectedOutputSize = merger.ExpectedOutputSize;
                this.expectedInputSize = merger.ExpectedInputSize;
                this.input = input;
                this.ownsInput = ownsInput;
                this.seekable = seekable;
                this.onDisposed = onDisposed;
            }

            private bool StartNextInstruction()
            {
                if (this.nextInstruction >= this.instructions.Length)
                {
                    return false;
                }

                var instruction = this.instructions[this.nextInstruction++];
                this.currentType = instruction.Type;
                this.remaining = instruction.Length;

                switch (instruction.Type)
                {
                    case InstructionType.BaseOffsetLength:
                    {
                        long offset = unchecked((uint)instruction.Offset);

                        if (this.seekable)
                        {
                            this.input!.Position = offset;
                        }
                        else
                        {
                            this.SkipTo(offset);
                        }

                        this.inputPosition = offset;
                        break;
                    }
                    case InstructionType.Insert:
                        this.insertPosition = instruction.Offset;
                        break;
                    default:
                        throw new UnreachableException();
                }

                return true;
            }

            private void SkipTo(long offset)
            {
                if (offset < this.inputPosition)
                {
                    ThrowDeltaInputSizeMismatch();
                }

                long toSkip = offset - this.inputPosition;

                if (toSkip == 0)
                {
                    return;
                }

                byte[] buffer = this.skipBuffer ??= ArrayPool<byte>.Shared.Rent(DeltaApplyBufferSize);

                while (toSkip > 0)
                {
                    int read = this.input!.Read(buffer, 0, (int)Math.Min(buffer.Length, toSkip));

                    if (read <= 0)
                    {
                        ThrowDeltaInputSizeMismatch();
                    }

                    toSkip -= read;
                    this.inputPosition += read;
                }
            }

            /// <summary>
            /// A base which is read in a single pass is read to its end once the deltas are done with it, even if they
            /// didn't copy its last part. That checks that the base is as large as the deltas expect, and lets the base
            /// check itself, such as a compressed base checking that its data isn't cut off.
            /// </summary>
            private void ReadRestOfInput()
            {
                if (this.seekable)
                {
                    // The base was checked when it was opened or copied
                    return;
                }

                this.SkipTo(this.expectedInputSize);

                Span<byte> extra = stackalloc byte[1];
                if (this.input!.Read(extra) != 0)
                {
                    ThrowDeltaInputSizeMismatch();
                }
            }

            public override int Read(Span<byte> buffer)
            {
                ObjectDisposedException.ThrowIf(this.input is null, this);

                int total = 0;

                while (!buffer.IsEmpty)
                {
                    if (this.remaining == 0)
                    {
                        if (!this.StartNextInstruction())
                        {
                            if (!this.finished)
                            {
                                this.finished = true;
                                this.ReadRestOfInput();
                            }

                            break;
                        }

                        continue;
                    }

                    int count = Math.Min(buffer.Length, this.remaining);

                    if (this.currentType == InstructionType.BaseOffsetLength)
                    {
                        count = this.input!.Read(buffer[..count]);

                        if (count <= 0)
                        {
                            if (this.seekable)
                            {
                                throw new EndOfStreamException();
                            }

                            ThrowDeltaInputSizeMismatch();
                        }

                        this.inputPosition += count;
                    }
                    else
                    {
                        this.insertData.AsSpan(this.insertPosition, count).CopyTo(buffer);
                        this.insertPosition += count;
                    }

                    this.remaining -= count;
                    this.written += count;
                    buffer = buffer[count..];
                    total += count;
                }

                if (this.finished && total == 0 && this.written != this.expectedOutputSize)
                {
                    throw new InvalidDataException("The result of the delta did not match its declared size!");
                }

                return total;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                ValidateBufferArguments(buffer, offset, count);
                return this.Read(buffer.AsSpan(offset, count));
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override void Flush() { }

            public override bool CanRead => this.input is not null;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && this.input is not null)
                {
                    var stream = this.input;
                    var callback = this.onDisposed;
                    this.input = null;
                    this.onDisposed = null;

                    try
                    {
                        if (this.ownsInput)
                        {
                            stream.Dispose();
                        }
                    }
                    finally
                    {
                        if (this.skipBuffer != null)
                        {
                            ArrayPool<byte>.Shared.Return(this.skipBuffer);
                            this.skipBuffer = null;
                        }

                        callback?.Invoke();
                    }
                }

                base.Dispose(disposing);
            }
        }

        private struct InsertDataBuilder : IDisposable
        {
            private byte[]? array;
            private int arrayPosition;

            public InsertDataBuilder()
            {
                this.array = ArrayPool<byte>.Shared.Rent(256);
            }

            public InsertDataBuilder(int initialCapacity)
            {
                this.array = ArrayPool<byte>.Shared.Rent(int.Max(256, initialCapacity));
            }

            public void Dispose()
            {
                if (this.array != null)
                {
                    ArrayPool<byte>.Shared.Return(this.array);
                    this.array = null;
                    this.arrayPosition = 0;
                }
            }

            public Instruction Add(ReadOnlySpan<byte> data)
            {
                byte[]? currentArray = this.array;
                int currentPosition = this.arrayPosition;
                int newPosition = checked(currentPosition + data.Length);

                if (currentArray is null)
                {
                    Debug.Assert(currentPosition == 0);

                    this.array = currentArray = ArrayPool<byte>.Shared.Rent(int.Max(256, data.Length));
                }
                else if (newPosition > currentArray.Length)
                {
                    byte[] nextArray = ArrayPool<byte>.Shared.Rent(newPosition);

                    Array.Copy(currentArray, nextArray, currentPosition);

                    this.array = nextArray;
                    ArrayPool<byte>.Shared.Return(currentArray);
                    currentArray = nextArray;
                }

                data.CopyTo(currentArray.AsSpan(currentPosition));
                this.arrayPosition = newPosition;

                return new Instruction(InstructionType.Insert, currentPosition, data.Length);
            }

            public byte[] GetResultArray()
            {
                if (this.array == null || this.arrayPosition == 0)
                {
                    return [];
                }

                byte[] result = this.array;
                this.array = null;
                this.arrayPosition = 0;

                return result;
            }
        }
    }

    internal ref struct DataBuffer<TDataSource>
        where TDataSource : IDataSource, allows ref struct
    {
        private TDataSource source;
        internal readonly Span<byte> buffer;

        internal int bufferPosition = 0;
        internal int bufferedAmount = 0;
        internal bool atEnd = false;

        internal int ReadAmount { get; private set; }

        public DataBuffer(TDataSource source, Span<byte> buffer)
        {
            this.source = source;
            this.buffer = buffer;
        }

        public byte GetNextByte()
        {
            if (this.bufferPosition >= this.bufferedAmount)
            {
                this.EnsureBuffered(1);

                if (this.bufferPosition >= this.bufferedAmount)
                {
                    throw new EndOfStreamException();
                }
            }

            return this.buffer[this.bufferPosition++];
        }

        public bool TryGetNextByte(out byte value)
        {
            if (this.bufferPosition >= this.bufferedAmount)
            {
                this.EnsureBuffered(1);

                if (this.bufferPosition >= this.bufferedAmount)
                {
                    value = default;
                    return false;
                }
            }

            value = this.buffer[this.bufferPosition++];
            return true;
        }

        public void EnsureBuffered(int byteCount)
        {
            Debug.Assert(byteCount <= this.buffer.Length);

            if (this.atEnd)
            {
                return;
            }

            int position = this.bufferPosition;
            int endPosition = this.bufferedAmount;

            Debug.Assert(position >= 0);
            Debug.Assert(endPosition >= 0);

            int available = endPosition - position;

            if (byteCount > available)
            {
                var buffer = this.buffer;

                if (endPosition > 0 && position > 0)
                {
                    if (position < endPosition)
                    {
                        buffer.Slice(position, available)
                            .CopyTo(buffer);

                        position = 0;
                        endPosition = available;
                    }
                    else
                    {
                        position = 0;
                        endPosition = 0;
                    }

                    this.bufferPosition = position;
                    this.bufferedAmount = endPosition;
                }

                while (true)
                {
                    int read = this.source.Read(buffer.Slice(endPosition));

                    if (read == 0)
                    {
                        this.bufferedAmount = endPosition;
                        this.atEnd = true;
                        return;
                    }

                    Debug.Assert(read > 0);

                    endPosition += read;
                    this.ReadAmount = checked(this.ReadAmount + read);

                    if (endPosition >= byteCount)
                    {
                        break;
                    }
                }

                this.bufferedAmount = endPosition;
            }
        }
    }

    internal interface IDataSource
    {
        int Read(Span<byte> buffer);
    }

    internal readonly struct StreamDataSource(Stream stream) : IDataSource
    {
        public int Read(Span<byte> buffer)
        {
            return stream.Read(buffer);
        }
    }

    internal ref struct SpanDataSource(ReadOnlySpan<byte> data) : IDataSource
    {
        private readonly ReadOnlySpan<byte> data = data;
        private int position = 0;

        public int Read(Span<byte> buffer)
        {
            if ((uint)this.position >= (uint)this.data.Length)
            {
                return 0;
            }

            var source = this.data.Slice(this.position);

            if (source.Length > buffer.Length)
            {
                source[..buffer.Length].CopyTo(buffer);

                this.position += buffer.Length;

                return buffer.Length;
            }
            else
            {
                source.CopyTo(buffer);

                this.position += source.Length;

                return source.Length;
            }
        }
    }

    private static void ThrowDeltaInputSizeMismatch()
    {
        throw new GitException("Error applying Delta: Input did not match expected size!");
    }
}