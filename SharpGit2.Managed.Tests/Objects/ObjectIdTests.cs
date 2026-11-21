using System.Security.Cryptography;
using System.Text;

namespace SharpGit2.Managed.Tests.Objects;

/// <summary>
/// Object IDs: parsing, comparison, conversion, sizes and prefixes.
/// <see cref="GitObjectID.Parse(ReadOnlySpan{char}, GitObjectIDType)"/> parses an ID from its hexadecimal form,
/// <see cref="GitObjectID.TryParsePrefix(ReadOnlySpan{char}, out GitObjectID, out ushort, GitObjectIDType)"/>
/// parses a prefix, and the <see cref="GitObjectID(GitObjectIDType, ReadOnlySpan{byte})"/> constructor takes raw bytes.
/// </summary>
/// <remarks>
/// <see cref="GitObjectID.TryFormat(Span{char}, out int, ReadOnlySpan{char}, IFormatProvider?)"/> follows the .NET contract:
/// it fails and writes nothing when the buffer is too small, so the convert tests check that contract.
/// The loose backend's file layout is checked by <see cref="RawWriteTests"/>.
/// </remarks>
public class ObjectIdTests
{
    private static readonly byte[] Expected =
    [
        0x16, 0xa6, 0x77, 0x70, 0xb7,
        0xd8, 0xd7, 0x23, 0x17, 0xc4,
        0xb7, 0x75, 0x21, 0x3c, 0x23,
        0xa8, 0xbd, 0x74, 0xf5, 0xe0,
    ];

    private static ReadOnlySpan<byte> Bytes(in GitObjectID id) => ((ReadOnlySpan<byte>)id.Id)[..id.IdType.HashSize];

    [Fact]
    public void FindInvalidCharsInOid()
    {
        char[] input = "16a67770b7d8d72317c4b775213c23a8bd74f5e0".ToCharArray();
        byte[] expected = (byte[])Expected.Clone();

        for (int i = 0; i < 256; i++)
        {
            input[38] = (char)i;
            int value = HexValue(i);

            if (value >= 0)
            {
                expected[19] = (byte)(value << 4);
                var id = GitObjectID.Parse(input, GitObjectIDType.SHA1);
                Assert.Equal(expected, Bytes(in id).ToArray());
            }
            else
            {
                Assert.False(GitObjectID.TryParse(input, out _, GitObjectIDType.SHA1), $"char {i}");
            }
        }

        static int HexValue(int c) => c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'a' and <= 'f' => c - 'a' + 10,
            >= 'A' and <= 'F' => c - 'A' + 10,
            _ => -1
        };
    }

    [Fact]
    public void BuildValidOidFromRawBytes()
    {
        var id = new GitObjectID(GitObjectIDType.SHA1, Expected);
        Assert.Equal(Expected, Bytes(in id).ToArray());
    }

    [Fact]
    public void SucceedOnCopyOid()
    {
        var a = new GitObjectID(GitObjectIDType.SHA1, Expected);
        var b = a;
        Assert.Equal(Expected, Bytes(in b).ToArray());
        Assert.Equal(a, b);
    }

    // Comparison: lesser, equal and greater IDs
    [Theory]
    [InlineData(0xf0, -1)]
    [InlineData(0xe0, 0)]
    [InlineData(0xd0, 1)]
    public void SucceedOnOidComparison(byte lastByteOfB, int expectedSign)
    {
        byte[] b = (byte[])Expected.Clone();
        b[19] = lastByteOfB;

        var idA = new GitObjectID(GitObjectIDType.SHA1, Expected);
        var idB = new GitObjectID(GitObjectIDType.SHA1, b);

        Assert.Equal(expectedSign, Math.Sign(idA.CompareTo(idB)));
        Assert.Equal(expectedSign == 0, idA.Equals(idB));
    }

    [Fact]
    public void CompareFmtOids()
    {
        const string exp = "16a0123456789abcdef4b775213c23a8bd74f5e0";
        var id = GitObjectID.Parse(exp, GitObjectIDType.SHA1);

        // Formatting doesn't touch what follows the ID
        char[] output = new char[41];
        output[40] = 'Z';
        Assert.True(id.TryFormat(output, out int written));
        Assert.Equal(40, written);
        Assert.Equal('Z', output[40]);
        Assert.Equal(exp, new string(output, 0, 40));

        byte[] utf8 = new byte[41];
        utf8[40] = (byte)'Z';
        Assert.True(id.TryFormat(utf8, out written));
        Assert.Equal(40, written);
        Assert.Equal((byte)'Z', utf8[40]);
        Assert.Equal(exp, Encoding.ASCII.GetString(utf8, 0, 40));
    }

    [Fact]
    public void CompareStaticOids()
    {
        const string exp = "16a0123456789abcdef4b775213c23a8bd74f5e0";
        Assert.Equal(exp, GitObjectID.Parse(exp, GitObjectIDType.SHA1).ToString());
    }

    [Fact]
    public void SucceedOnOidToStringConversion()
    {
        const string exp = "16a0123456789abcdef4b775213c23a8bd74f5e0";
        var id = GitObjectID.Parse(exp, GitObjectIDType.SHA1);

        // Every buffer that is too small fails and leaves the buffer as it was
        for (int i = 0; i < 40; i++)
        {
            char[] output = new char[i + 1];
            Array.Fill(output, 'Z');

            Assert.False(id.TryFormat(output.AsSpan(0, i), out int written));
            Assert.Equal(0, written);
            Assert.All(output, c => Assert.Equal('Z', c));
        }

        Span<char> exact = stackalloc char[40];
        Assert.True(id.TryFormat(exact, out int exactWritten));
        Assert.Equal(exp, exact[..exactWritten].ToString());
    }

    [Fact]
    public void SucceedOnOidToStringConversionBig()
    {
        const string exp = "16a0123456789abcdef4b775213c23a8bd74f5e0";
        var id = GitObjectID.Parse(exp, GitObjectIDType.SHA1);

        char[] big = new char[44];
        big[40] = 'W';
        big[41] = 'X';
        big[42] = 'Y';
        big[43] = 'Z';

        Assert.True(id.TryFormat(big, out int written));
        Assert.Equal(40, written);
        Assert.Equal(exp, new string(big, 0, 40));

        // Nothing past the ID is written (not even a terminator)
        Assert.Equal("WXYZ", new string(big, 40, 4));
    }

    // Converting a prefix of the hexadecimal form
    [Theory]
    [InlineData(1, "1")]
    [InlineData(2, "16")]
    [InlineData(3, "16a")]
    [InlineData(4, "16a0")]
    [InlineData(5, "16a01")]
    [InlineData(37, "16a0123456789abcdef4b775213c23a8bd74f")]
    [InlineData(38, "16a0123456789abcdef4b775213c23a8bd74f5")]
    [InlineData(39, "16a0123456789abcdef4b775213c23a8bd74f5e")]
    [InlineData(40, "16a0123456789abcdef4b775213c23a8bd74f5e0")]
    public void ConvertOidPartially(int count, string expected)
    {
        var id = GitObjectID.Parse("16a0123456789abcdef4b775213c23a8bd74f5e0", GitObjectIDType.SHA1);

        // The abbreviation of an ID is its prefix; a prefix ID formats back to the same digits
        Assert.Equal(expected, id.ToString()[..count]);
        Assert.True(GitObjectID.TryParsePrefix(expected, out var prefix, out ushort length, GitObjectIDType.SHA1));
        Assert.Equal(count, length);
        Assert.Equal(expected, prefix.ToString()[..count]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("moo")]
    [InlineData("16a67770b7d8d72317c4b775213c23a8bd74f5ez")]
    public void FailOnInvalidOidString(string input)
    {
        Assert.False(GitObjectID.TryParse(input, out _, GitObjectIDType.SHA1));
        Assert.ThrowsAny<Exception>(() => GitObjectID.Parse(input, GitObjectIDType.SHA1));
    }

    [Theory]
    [InlineData("16a67770b7d8d72317c4b775213c23a8bd74f5e0")]
    [InlineData("16A67770B7D8D72317C4b775213C23A8BD74F5E0")]
    public void SucceedOnValidOidString(string input)
    {
        var id = GitObjectID.Parse(input, GitObjectIDType.SHA1);
        Assert.Equal(Expected, Bytes(in id).ToArray());
    }

    [Fact]
    public void ValidateOidSize()
    {
        Assert.Equal(20, GitObjectIDType.SHA1.HashSize);
        Assert.Equal(40, GitObjectIDType.SHA1.HexSize);
        var zero = default(GitObjectID);
        Assert.Equal(GitObjectID.MaxByteSize, ((ReadOnlySpan<byte>)zero.Id).Length);
    }

    [Fact]
    public void OidShortenerNoDuplicates()
    {
        var shortener = new GitObjectIDShortener(0);

        shortener.Add("22596363b3de40b06f981fb85d82312e8c0ed511");
        shortener.Add("ce08fe4884650f067bd5703b6a59a8b3b3c99a09");
        shortener.Add("16a0123456789abcdef4b775213c23a8bd74f5e0");
        int minLength = shortener.Add("ce08fe4884650f067bd5703b6a59a8b3b3c99a09");

        Assert.Equal(GitObjectIDType.SHA1.HexSize + 1, minLength);
    }

    // Adds the SHA-1 of "0", "1", ...; from index `fail` on, adding must fail
    private static (string[] Oids, int MinLength) InsertSequentialOids(GitObjectIDShortener shortener, int n, int fail)
    {
        var oids = new string[n];
        int minLength = 0;

        for (int i = 0; i < n; ++i)
        {
            oids[i] = Convert.ToHexStringLower(SHA1.HashData(Encoding.ASCII.GetBytes(i.ToString(System.Globalization.CultureInfo.InvariantCulture))));

            if (fail >= 0 && i >= fail)
            {
                Assert.Throws<InvalidOperationException>(() => shortener.Add(oids[i]));
                minLength = -1;
            }
            else
            {
                minLength = shortener.Add(oids[i]);
                Assert.True(minLength >= 0);
            }
        }

        return (oids, minLength);
    }

    [Fact]
    public void OidShortenerStressTest()
    {
        const int MaxOids = 1000;

        var shortener = new GitObjectIDShortener(0);

        var (oids, minLength) = InsertSequentialOids(shortener, MaxOids, MaxOids);
        Assert.True(minLength > 0);

        // The first minLength - 1 characters collide somewhere ...
        bool foundCollision = false;
        for (int i = 0; i < MaxOids; ++i)
        {
            for (int j = i + 1; j < MaxOids; ++j)
            {
                foundCollision |= oids[i].AsSpan(0, minLength - 1).SequenceEqual(oids[j].AsSpan(0, minLength - 1));
            }
        }

        Assert.True(foundCollision);

        // ... and the first minLength are unique
        foundCollision = false;
        for (int i = 0; i < MaxOids; ++i)
        {
            for (int j = i + 1; j < MaxOids; ++j)
            {
                foundCollision |= oids[i].AsSpan(0, minLength).SequenceEqual(oids[j].AsSpan(0, minLength));
            }
        }

        Assert.False(foundCollision);
    }

    [Fact]
    public void OidShortenerTooMuchOids()
    {
        // The number of oids at which a shortener fails, established experimentally
        const int MaxOids = 24556;

        var shortener = new GitObjectIDShortener(0);

        Assert.True(InsertSequentialOids(shortener, MaxOids, MaxOids - 1).MinLength < 0);

        // Once full, it stays full
        Assert.Throws<InvalidOperationException>(() => shortener.Add("22596363b3de40b06f981fb85d82312e8c0ed511"));
    }

    [Fact]
    public void OidShortenerTakesObjectIdsAndSha256()
    {
        var shortener = new GitObjectIDShortener(4);

        Assert.Equal(4, shortener.Add(GitObjectID.Parse("22596363b3de40b06f981fb85d82312e8c0ed511", GitObjectIDType.SHA1)));
        Assert.Equal(4, shortener.Add("d3e63d2f2e43d1fee23a74bf19a0ede156cba2d1bd602eba13de433cea1bb512"));
        // Shares "d3e63d" with the previous one, so 7 characters tell them apart
        Assert.Equal(7, shortener.Add("d3e63d" + new string('0', 58)));
        Assert.Equal(7, shortener.MinimumLength);

        Assert.Throws<ArgumentException>(() => shortener.Add("22596363"));
        Assert.Throws<ArgumentException>(() => shortener.Add("x2596363b3de40b06f981fb85d82312e8c0ed511"));
    }

    // A capacity only presizes the trie: results and the full limit are the same as without one
    [Theory]
    [InlineData(1)]
    [InlineData(1000)]
    [InlineData(1_000_000)]
    public void OidShortenerCapacityDoesNotChangeResults(int capacity)
    {
        var sized = new GitObjectIDShortener(0, capacity);
        var unsized = new GitObjectIDShortener(0);

        for (int i = 0; i < 1000; ++i)
        {
            string hex = Convert.ToHexStringLower(SHA1.HashData(Encoding.ASCII.GetBytes(i.ToString(System.Globalization.CultureInfo.InvariantCulture))));
            Assert.Equal(unsized.Add(hex), sized.Add(hex));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => new GitObjectIDShortener(0, -1));
    }

    [Fact]
    public void OidShortenerCapacityStillFillsAtTheLimit()
    {
        const int MaxOids = 24556;

        var shortener = new GitObjectIDShortener(0, MaxOids);

        Assert.True(InsertSequentialOids(shortener, MaxOids, MaxOids - 1).MinLength < 0);
    }

    // Leaves made from IDs keep the ID's digits, not a string: splitting them must read the same digits
    [Fact]
    public void OidShortenerObjectIdsMatchStrings()
    {
        const int Count = 2000;

        var fromStrings = new GitObjectIDShortener(0);
        var fromIds = new GitObjectIDShortener(0);
        var mixed = new GitObjectIDShortener(0);

        for (int i = 0; i < Count; ++i)
        {
            byte[] hash = SHA256.HashData(Encoding.ASCII.GetBytes(i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            string sha1 = Convert.ToHexStringLower(hash.AsSpan(0, 20));
            string sha256 = Convert.ToHexStringLower(hash);

            // Alternate algorithms so SHA-256 tails (digits past 40) get split too
            string hex = (i % 3 == 0) ? sha256 : sha1;
            var id = GitObjectID.Parse(hex, hex.Length == 64 ? GitObjectIDType.SHA256 : GitObjectIDType.SHA1);

            int expected = fromStrings.Add(hex);

            Assert.Equal(expected, fromIds.Add(id));
            Assert.Equal(expected, (i % 2 == 0) ? mixed.Add(id) : mixed.Add(hex));
        }

        // A duplicate is length + 1 whichever way either copy was added
        Assert.Equal(GitObjectIDType.SHA256.HexSize + 1, fromIds.Add(Convert.ToHexStringLower(SHA256.HashData("0"u8))));
    }

    private const string OidSha1 = "ae90f12eea699729ed24555e40b9fd669da12a12";
    private const string OidSha1Prefix = "ae90f12eea699729ed";
    private const string OidSha1WithGarbage = "ae90f12eea699729ed24555e40b9fd669da12a12THIS IS EXTRA TEXT THAT SHOULD GET IGNORED";

    private const string OidSha256 = "d3e63d2f2e43d1fee23a74bf19a0ede156cba2d1bd602eba13de433cea1bb512";
    private const string OidSha256Prefix = "d3e63d2f2e43d1fee2";
    private const string OidSha256WithGarbage = "d3e63d2f2e43d1fee23a74bf19a0ede156cba2d1bd602eba13de433cea1bb512 GARBAGE EXTRA TEXT AT THE END";

    [Theory]
    [InlineData(GitObjectIDType.SHA1, OidSha1, OidSha1Prefix, OidSha1WithGarbage)]
    [InlineData(GitObjectIDType.SHA256, OidSha256, OidSha256Prefix, OidSha256WithGarbage)]
    public void PrefixParsing(GitObjectIDType type, string full, string prefix, string withGarbage)
    {
        Assert.True(GitObjectID.TryParse(full, out _, type));
        Assert.True(GitObjectID.TryParsePrefix(prefix, out _, out ushort length, type));
        Assert.Equal(prefix.Length, length);
        Assert.False(GitObjectID.TryParsePrefix(withGarbage, out _, out _, type));
    }

    // Comparing a prefix with an ID: they agree on the prefix's digits (SHA-1 and SHA-256)
    [Theory]
    [InlineData(GitObjectIDType.SHA1, OidSha1, OidSha1Prefix)]
    [InlineData(GitObjectIDType.SHA256, OidSha256, OidSha256Prefix)]
    public void PrefixComparison(GitObjectIDType type, string full, string prefixText)
    {
        var id = GitObjectID.Parse(full, type);
        Assert.True(GitObjectID.TryParsePrefix(prefixText, out var prefix, out _, type));

        int hexSize = type.HexSize;

        // Prefixes are at least 4 digits long
        for (int n = 4; n <= hexSize; n++)
        {
            bool expectedEqual = n <= prefixText.Length;

            Assert.Equal(expectedEqual, GitObjectID.RawEqualsCompare(in id, Bytes(in prefix), n));
            Assert.True(GitObjectID.RawEqualsCompare(in id, Bytes(in id), n));

            // CopyPrefix is how a prefix is made from a full ID
            Assert.Equal(expectedEqual, GitObjectID.CopyPrefix(in id, (ushort)n).Equals(GitObjectID.CopyPrefix(in prefix, (ushort)n)));
        }
    }

    // An ID against strings that are or aren't (prefixes of) it. There is no string-equality helper: parsing the string
    // and comparing does the same.
    [Theory]
    [InlineData(GitObjectIDType.SHA1, OidSha1, OidSha1, 0)]
    [InlineData(GitObjectIDType.SHA1, OidSha1, "deadbeefdeadbeefdeadbeefdeadbeefdeadbeef", -1)]
    [InlineData(GitObjectIDType.SHA1, OidSha1Prefix, "ae90f12eea699729ed0000000000000000000000", 0)]
    [InlineData(GitObjectIDType.SHA1, OidSha1Prefix, "ae90f12eea699729ed1000000000000000000000", -1)]
    [InlineData(GitObjectIDType.SHA1, OidSha1Prefix, "ae90f12eea699729ec0000000000000000000000", 1)]
    [InlineData(GitObjectIDType.SHA256, OidSha256, OidSha256, 0)]
    [InlineData(GitObjectIDType.SHA256, OidSha256, "deadbeefdeadbeefdeadbeefdeadbeefdeadbeefdeadbeefdeadbeefdeadbeef", -1)]
    [InlineData(GitObjectIDType.SHA256, OidSha256Prefix, "d3e63d2f2e43d1fee20000000000000000000000000000000000000000000000", 0)]
    [InlineData(GitObjectIDType.SHA256, OidSha256Prefix, "d3e63d2f2e43d1fee21000000000000000000000000000000000000000000000", -1)]
    [InlineData(GitObjectIDType.SHA256, OidSha256Prefix, "d3e63d2f2e43d1fee10000000000000000000000000000000000000000000000", 1)]
    public void StringComparison(GitObjectIDType type, string idText, string other, int expectedSign)
    {
        Assert.True(GitObjectID.TryParsePrefix(idText, out var id, out _, type));
        var otherId = GitObjectID.Parse(other, type);

        Assert.Equal(expectedSign, Math.Sign(id.CompareTo(otherId)));
    }

    // Strings that aren't IDs don't parse
    [Theory]
    [InlineData(GitObjectIDType.SHA1, "deadbeef")]
    [InlineData(GitObjectIDType.SHA1, "I'm not an oid.... :)")]
    [InlineData(GitObjectIDType.SHA256, "deadbeef")]
    [InlineData(GitObjectIDType.SHA256, "I'm not an oid.... :)")]
    [InlineData(GitObjectIDType.SHA256, OidSha1)]
    public void NonIdStringsDoNotParse(GitObjectIDType type, string text)
    {
        Assert.False(GitObjectID.TryParse(text, out _, type));
    }

    [Theory]
    [InlineData("deadbeefdeadbeefdeadbeefdeadbeefdeadbeef", true)]
    [InlineData("deadbeefdeadbeef", false)]
    [InlineData("zeadbeefdeadbeefdeadbeefdeadbeefdeadbeef", false)]
    [InlineData("deadbeefdeadbeefdeadbeefdeadbeefdeadbeef1", false)]
    public void IsHexString(string text, bool expected)
    {
        Assert.Equal(expected, GitObjectID.TryParse(text, out _, GitObjectIDType.SHA1));
    }

    [Theory]
    [InlineData(0, 40, OidSha1)]
    [InlineData(0, 18, OidSha1Prefix)]
    [InlineData(0, 5, "ae90f")]
    [InlineData(5, 5, "12eea")]
    [InlineData(5, 6, "12eea6")]
    public void FormatSubstring(int start, int length, string expected)
    {
        Assert.Equal(expected, GitObjectID.Parse(OidSha1, GitObjectIDType.SHA1).ToString().Substring(start, length));
    }

    [Fact]
    public void TypeLookup()
    {
        Assert.True(GitRepository.TryParseObjectFormat("sha1", out var type));
        Assert.Equal(GitObjectIDType.SHA1, type);
        Assert.Equal("sha1", GitRepository.GetObjectFormatName(GitObjectIDType.SHA1));

        Assert.True(GitRepository.TryParseObjectFormat("sha256", out type));
        Assert.Equal(GitObjectIDType.SHA256, type);
        Assert.Equal("sha256", GitRepository.GetObjectFormatName(GitObjectIDType.SHA256));

        Assert.False(GitRepository.TryParseObjectFormat("sha42", out _));
        Assert.False(GitRepository.TryParseObjectFormat("sha", out _));
        Assert.False(GitRepository.TryParseObjectFormat("sha1.", out _));
        Assert.False(GitRepository.TryParseObjectFormat("SHA1", out _));

        // An unknown ID type has no name
        Assert.Throws<ArgumentOutOfRangeException>(() => GitRepository.GetObjectFormatName((GitObjectIDType)42));
    }

    [Fact]
    public void ZeroSuffixed()
    {
        var id = GitObjectID.Parse("0000000000000000000000000000000000000000", GitObjectIDType.SHA1);

        Assert.Equal(GitObjectIDType.SHA1, id.IdType);
        Assert.True(((ReadOnlySpan<byte>)id.Id).IndexOfAnyExcept((byte)0) < 0);

        id = new GitObjectID(GitObjectIDType.SHA1, new byte[20]);

        Assert.Equal(GitObjectIDType.SHA1, id.IdType);
        Assert.True(((ReadOnlySpan<byte>)id.Id).IndexOfAnyExcept((byte)0) < 0);
    }

    // Hashing in blocks, in a single call and from a vector: the SHA-1 of the data makes the ID
    [Theory]
    [InlineData("hello world\n", "22596363b3de40b06f981fb85d82312e8c0ed511")]
    [InlineData("bye world\n", "ce08fe4884650f067bd5703b6a59a8b3b3c99a09")]
    public void HashRawData(string text, string expected)
    {
        byte[] data = Encoding.ASCII.GetBytes(text);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(data.AsSpan(0, 4));
        hash.AppendData(data.AsSpan(4));

        var byBlocks = new GitObjectID(GitObjectIDType.SHA1, hash.GetHashAndReset());
        var single = new GitObjectID(GitObjectIDType.SHA1, SHA1.HashData(data));

        Assert.Equal(expected, byBlocks.ToString());
        Assert.Equal(expected, single.ToString());
    }
}
