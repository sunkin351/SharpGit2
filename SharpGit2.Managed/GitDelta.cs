using System.Buffers;
using System.Diagnostics;
using System.Runtime.Intrinsics;

namespace SharpGit2.Managed;

internal static class GitDelta
{
    internal static void Apply(ReadOnlySpan<byte> @base, ReadOnlySpan<byte> delta, IBufferWriter<byte> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        int baseSZ = checked((int)HeaderSize(ref delta)),
            resultSZ = checked((int)HeaderSize(ref delta));

        if (baseSZ != @base.Length)
        {
            throw new ArgumentException("Failed to apply delta: Base size does not match given data!");
        }

        int i = 0;
        long written = 0;
        while (i < delta.Length)
        {
            byte cmd = delta[i++];

            if ((cmd & 0x80) != 0)
            {
                int off = 0, len = 0;

                if ((cmd & 0x01) != 0)
                {
                    if ((uint)i < (uint)delta.Length)
                    {
                        off |= delta[i++];
                    }
                    else
                    {
                        goto fail_delta_too_short;
                    }
                }

                if ((cmd & 0x02) != 0)
                {
                    if ((uint)i < (uint)delta.Length)
                    {
                        off |= delta[i++] << 8;
                    }
                    else
                    {
                        goto fail_delta_too_short;
                    }
                }

                if ((cmd & 0x04) != 0)
                {
                    if ((uint)i < (uint)delta.Length)
                    {
                        off |= delta[i++] << 16;
                    }
                    else
                    {
                        goto fail_delta_too_short;
                    }
                }

                if ((cmd & 0x08) != 0)
                {
                    if ((uint)i < (uint)delta.Length)
                    {
                        off |= delta[i++] << 24;
                    }
                    else
                    {
                        goto fail_delta_too_short;
                    }
                }

                if ((cmd & 0x10) != 0)
                {
                    if ((uint)i < (uint)delta.Length)
                    {
                        len |= delta[i++];
                    }
                    else
                    {
                        goto fail_delta_too_short;
                    }
                }

                if ((cmd & 0x20) != 0)
                {
                    if ((uint)i < (uint)delta.Length)
                    {
                        len |= delta[i++] << 8;
                    }
                    else
                    {
                        goto fail_delta_too_short;
                    }
                }

                if ((cmd & 0x40) != 0)
                {
                    if ((uint)i < (uint)delta.Length)
                    {
                        len |= delta[i++] << 16;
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

                if ((ulong)(uint)off + (ulong)(uint)len > (ulong)@base.Length)
                {
                    throw new InvalidDataException("Failed to apply delta! Invalid offset + length");
                }

                destination.Write(@base.Slice(off, len));
                written += len;
            }
            else if (cmd != 0)
            {
                int length = cmd;

                destination.Write(delta.Slice(i, length));

                i += length;
                written += length;
            }
            else
            {
                // cmd == 0 is reserved for future encodings.
                goto fail_delta_too_short;
            }
        }

        if (written != resultSZ)
        {
            throw new InvalidDataException("Failed to apply delta: Result size does not match given data!");
        }

        return;

    fail_delta_too_short:
        throw new InvalidDataException("Failed to apply delta! Delta truncated!");
    }

    internal static ulong HeaderSize(ref ReadOnlySpan<byte> delta)
    {
        var deltaLocal = delta;

        const int maxIntegerChain = 64 / 7 + 1; // 64 bits, 7 bits per byte, '+ 1' factors in the remainder

        int idx;
        if (Vector128.IsHardwareAccelerated && deltaLocal.Length >= Vector128<byte>.Count)
        {
            Debug.Assert(Vector128<byte>.Count > maxIntegerChain);
            Debug.Assert(Vector128<byte>.Count == 16);
            idx = Vector128.IndexOfWhereAllBitsSet(
                Vector128.LessThan(
                    Vector128.Create(deltaLocal),
                    Vector128.Create((byte)0x80)));
        }
        else
        {
            idx = ((uint)deltaLocal.Length <= 16u ? deltaLocal : deltaLocal.Slice(0, 16))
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
                c = deltaLocal[i++];

                result |= checked((ulong)(c & 0x7f) * (1ul << shift));
                shift += 7;
            }
            while ((c & 0x80) != 0);

            delta = deltaLocal.Slice(i);

            return result;
        }
        catch (OverflowException e)
        {
            throw new InvalidDataException("Invalid Delta: Invalid integer header size! (Decode overflow)", e);
        }
    }

    public static (long baseSize, long resultSize) ReadHeaderFromStream(Stream stream)
    {
        Span<byte> buffer = stackalloc byte[20];

        int read = stream.ReadAtLeast(buffer, 20, false);

        ReadOnlySpan<byte> readBytes = buffer.Slice(0, read);

        long baseSize = checked((long)HeaderSize(ref readBytes));
        long resultSize = checked((long)HeaderSize(ref readBytes));

        return (baseSize, resultSize);
    }
}