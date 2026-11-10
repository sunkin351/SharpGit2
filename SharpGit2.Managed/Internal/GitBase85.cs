using System.Text;

namespace SharpGit2.Managed.Internal;

/// <summary>
/// The base85 encoding of git binary patches.
/// </summary>
internal static class GitBase85
{
    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz!#$%&()*+-;<=>?@^_`{|}~";

    /// <summary>
    /// Encodes <paramref name="data"/>: each group of 4 bytes (the last one zero-padded) becomes 5 characters.
    /// </summary>
    public static void Encode(StringBuilder output, ReadOnlySpan<byte> data)
    {
        Span<char> group = stackalloc char[5];

        while (!data.IsEmpty)
        {
            uint accumulator = 0;

            for (int shift = 24; shift >= 0; shift -= 8)
            {
                accumulator |= (uint)data[0] << shift;
                data = data[1..];

                if (data.IsEmpty)
                {
                    break;
                }
            }

            for (int i = 4; i >= 0; i--)
            {
                group[i] = Alphabet[(int)(accumulator % 85)];
                accumulator /= 85;
            }

            output.Append(group);
        }
    }

    public static string Encode(ReadOnlySpan<byte> data)
    {
        var output = new StringBuilder(((data.Length + 3) / 4) * 5);
        Encode(output, data);
        return output.ToString();
    }

    /// <summary>
    /// Decodes <paramref name="outputLength"/> bytes from <paramref name="base85"/> into <paramref name="output"/>.
    /// </summary>
    /// <returns><see langword="false"/> (with nothing written) for invalid input.</returns>
    public static bool TryDecode(ReadOnlySpan<byte> base85, int outputLength, List<byte> output)
    {
        int originalCount = output.Count;

        if (base85.Length % 5 != 0 || outputLength > base85.Length * 4 / 5)
        {
            return false;
        }

        int position = 0;

        while (outputLength > 0)
        {
            uint accumulator = 0;
            int digit;

            for (int count = 0; count < 4; count++)
            {
                if ((digit = Decode(base85[position++])) < 0)
                {
                    output.RemoveRange(originalCount, output.Count - originalCount);
                    return false;
                }

                accumulator = (accumulator * 85) + (uint)digit;
            }

            // Detect overflow
            if ((digit = Decode(base85[position++])) < 0
                || 0xffffffff / 85 < accumulator
                || 0xffffffff - (uint)digit < (accumulator *= 85))
            {
                output.RemoveRange(originalCount, output.Count - originalCount);
                return false;
            }

            accumulator += (uint)digit;

            int bytes = Math.Min(outputLength, 4);
            outputLength -= bytes;

            for (int i = 0; i < bytes; i++)
            {
                accumulator = (accumulator << 8) | (accumulator >> 24);
                output.Add((byte)accumulator);
            }
        }

        return true;
    }

    // The value of a base85 character, or -1
    private static int Decode(byte c) => c < 128 ? Alphabet.IndexOf((char)c) : -1;
}
