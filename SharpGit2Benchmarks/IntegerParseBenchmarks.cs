using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;

using SharpGit2.Managed;

namespace SharpGit2Benchmarks;

/// <summary>
/// Compares two ways of detecting overflow in <c>Utilities.TryParseInt64</c>: widening to <see cref="Int128"/>
/// versus <see cref="Math.BigMul(long, long, out long)"/> plus a manual add-overflow check.
/// Both copies are identical apart from the accumulate step.
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByParams)]
[SimpleJob(RuntimeMoniker.Net10_0, baseline: true)]
[SimpleJob(RuntimeMoniker.Net11_0)]
public class IntegerParseBenchmarks
{
    [Params("7", "1048576", "-42", "0x7fffffff", "9223372036854775807", "-9223372036854775808", "99999999999999999999")]
    public string Input { get; set; } = "";

    private byte[] _utf8 = [];

    [GlobalSetup]
    public void Setup()
    {
        this._utf8 = Encoding.UTF8.GetBytes(this.Input);
        VerifyEquivalence();
    }

    [Benchmark]
    public long Int128Char()
    {
        TryParseInt128<char>(this.Input, out long value, out _, 0);
        return value;
    }

    [Benchmark]
    public long BigMulChar()
    {
        TryParseBigMul<char>(this.Input, out long value, out _, 0);
        return value;
    }

    [Benchmark]
    public long Int128Utf8()
    {
        TryParseInt128<byte>(this._utf8, out long value, out _, 0);
        return value;
    }

    [Benchmark]
    public long BigMulUtf8()
    {
        TryParseBigMul<byte>(this._utf8, out long value, out _, 0);
        return value;
    }

    [Benchmark(Baseline = true, Description = "long.TryParse() for utf16")]
    public long BCLChar()
    {
        long.TryParse(this.Input, out long value);
        return value;
    }

    [Benchmark(Description = "long.TryParse() for utf8")]
    public long BCLUtf8()
    {
        long.TryParse(this._utf8, out long value);
        return value;
    }

    /// <summary>
    /// Fails the run if the two variants (or the Int128 copy and the real implementation) ever disagree.
    /// </summary>
    private static void VerifyEquivalence()
    {
        var inputs = new List<string>
        {
            "", " ", "-", "+", "0", "00", "0x", "0x0", "0X1F", "-0x8000000000000000", "0x8000000000000000",
            "0777", "-0777", "1777777777777777777777", "2000000000000000000000",
            "9223372036854775807", "9223372036854775808", "-9223372036854775808", "-9223372036854775809",
            "18446744073709551616", "99999999999999999999", "  12abc", "+5k", "z",
        };

        var rng = new Random(1234);

        for (int i = 0; i < 200_000; ++i)
        {
            int length = rng.Next(1, 24);
            var sb = new StringBuilder(length + 1);

            if (rng.Next(3) == 0)
            {
                sb.Append('-');
            }

            for (int j = 0; j < length; ++j)
            {
                sb.Append("0123456789abcdefxX"[rng.Next(j == 0 ? 10 : 18)]);
            }

            inputs.Add(sb.ToString());
        }

        int[] bases = [0, 2, 8, 10, 16, 36];

        foreach (string input in inputs)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(input);

            foreach (int numberBase in bases)
            {
                // The char path is the reference; every other variant and encoding must agree with it
                bool ok = TryParseInt128<char>(input, out long value, out int consumed, numberBase);

                Check(ok, value, consumed, TryParseBigMul<char>(input, out long v, out int c, numberBase), v, c, "BigMul char");
                Check(ok, value, consumed, TryParseInt128<byte>(utf8, out v, out c, numberBase), v, c, "Int128 UTF-8");
                Check(ok, value, consumed, TryParseBigMul<byte>(utf8, out v, out c, numberBase), v, c, "BigMul UTF-8");
                Check(ok, value, consumed, Utilities.TryParseInt64(input, out v, out c, numberBase), v, c, "Real char");
                Check(ok, value, consumed, Utilities.TryParseInt64(utf8, out v, out c, numberBase), v, c, "Real UTF-8");

                void Check(bool expectedOk, long expectedValue, int expectedConsumed, bool actualOk, long actualValue, int actualConsumed, string variant)
                {
                    if (expectedOk != actualOk || expectedValue != actualValue || expectedConsumed != actualConsumed)
                    {
                        throw new InvalidOperationException(
                            $"{variant} mismatch for '{input}' base {numberBase}: expected ({expectedOk},{expectedValue},{expectedConsumed}), "
                            + $"got ({actualOk},{actualValue},{actualConsumed})");
                    }
                }
            }
        }
    }

    private static bool TryParseInt128<TChar>(
        ReadOnlySpan<TChar> input,
        out long value,
        out int consumed,
        int numberBase)
        where TChar : struct, INumberBase<TChar>, IBitwiseOperators<TChar, TChar, TChar>
    {
        if (!TryParsePrefix(input, ref numberBase, out int p, out bool neg))
        {
            goto fail;
        }

        long result = 0;
        int digits = 0;

        for (; (uint)p < (uint)input.Length; ++p)
        {
            int intermediate = DigitValue(input[p]);

            if ((uint)intermediate >= (uint)numberBase)
            {
                break;
            }

            Int128 next = (Int128)result * numberBase + (neg ? -intermediate : intermediate);

            if (next > long.MaxValue || next < long.MinValue)
            {
                goto fail;
            }

            result = (long)next;
            digits += 1;
        }

        if (digits == 0)
        {
            goto fail;
        }

        consumed = p;
        value = result;
        return true;

    fail:
        value = default;
        consumed = 0;
        return false;
    }

    private static bool TryParseBigMul<TChar>(
        ReadOnlySpan<TChar> input,
        out long value,
        out int consumed,
        int numberBase)
        where TChar : struct, INumberBase<TChar>, IBitwiseOperators<TChar, TChar, TChar>
    {
        if (!TryParsePrefix(input, ref numberBase, out int p, out bool neg))
        {
            goto fail;
        }

        long result = 0;
        int digits = 0;

        for (; (uint)p < (uint)input.Length; ++p)
        {
            int intermediate = DigitValue(input[p]);

            if ((uint)intermediate >= (uint)numberBase)
            {
                break;
            }

            // The product fits in a long when the high half is just the sign extension of the low half
            long high = Math.BigMul(result, numberBase, out long low);

            if (high != (low >> 63))
            {
                goto fail;
            }

            long digit = neg ? -intermediate : intermediate;
            long sum = low + digit;

            // Signed add overflows when both operands share a sign that the sum does not
            if (((low ^ sum) & (digit ^ sum)) < 0)
            {
                goto fail;
            }

            result = sum;
            digits += 1;
        }

        if (digits == 0)
        {
            goto fail;
        }

        consumed = p;
        value = result;
        return true;

    fail:
        value = default;
        consumed = 0;
        return false;
    }

    /// <summary>
    /// Whitespace, sign and base-prefix handling, copied from <c>Utilities.TryParseInt64</c>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryParsePrefix<TChar>(ReadOnlySpan<TChar> input, ref int numberBase, out int p, out bool neg)
        where TChar : struct, INumberBase<TChar>, IBitwiseOperators<TChar, TChar, TChar>
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(numberBase, 36);
        ArgumentOutOfRangeException.ThrowIfNegative(numberBase);

        neg = false;

        for (p = 0; (uint)p < (uint)input.Length; p += 1)
        {
            if (!Utilities.IsSpace(input[p]))
            {
                break;
            }
        }

        if ((uint)p >= (uint)input.Length)
        {
            return false;
        }

        if (input[p] == TChar.CreateChecked('+') || input[p] == TChar.CreateChecked('-'))
        {
            neg = input[p] == TChar.CreateChecked('-');

            p += 1;

            if ((uint)p >= (uint)input.Length)
            {
                return false;
            }
        }

        var toLowerConst = TChar.CreateChecked(0x20);

        if (numberBase == 0)
        {
            if (input[p] == TChar.CreateChecked('0'))
            {
                if ((uint)p + 1 < (uint)input.Length && (input[p + 1] | toLowerConst) == TChar.CreateChecked('x'))
                {
                    numberBase = 16;
                    p += 2;

                    if ((uint)p >= (uint)input.Length)
                    {
                        return false;
                    }
                }
                else
                {
                    numberBase = 8;
                }
            }
            else
            {
                numberBase = 10;
            }
        }
        else if (numberBase == 16
                 && (uint)p + 1 < (uint)input.Length
                 && input[p] == TChar.CreateChecked('0')
                 && (input[p + 1] | toLowerConst) == TChar.CreateChecked('x'))
        {
            p += 2;

            if ((uint)p >= (uint)input.Length)
            {
                return false;
            }
        }

        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int DigitValue<TChar>(TChar ch)
        where TChar : struct, INumberBase<TChar>
    {
        char c = (char)ushort.CreateChecked(ch);

        if (char.IsBetween(c, '0', '9'))
        {
            return c - '0';
        }

        c = (char)(c | 0x20);

        return char.IsBetween(c, 'a', 'z') ? c - 'a' + 10 : -1;
    }
}
