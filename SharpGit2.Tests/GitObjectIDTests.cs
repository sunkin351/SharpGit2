using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Security.Cryptography;

namespace SharpGit2.Managed.Tests;

// These tests could be expanded further
public class GitObjectIDTests
{
    [Fact]
    public void IsZeroChecksAllBytes()
    {
        GitObjectID id = default;
        
        Assert.True(id.IsZero);
        
        for (int i = 0; i < SHA1.HashSizeInBytes; ++i)
        {
            id = default;
            id.IdType = GitObjectIDType.SHA1;
            id.Id[i] = 1;
            
            Assert.False(id.IsZero);
        }

        // SHA1 will ignore bytes beyond the SHA1 limit
        id = default;
        id.IdType = GitObjectIDType.SHA1;
        id.Id[SHA1.HashSizeInBytes] = 1;

        Assert.True(id.IsZero);

        for (int i = 0; i < SHA256.HashSizeInBytes; ++i)
        {
            id = default;
            id.IdType = GitObjectIDType.SHA256;
            id.Id[i] = 1;

            Assert.False(id.IsZero);
        }
    }

    [Fact]
    public void EqualityTest()
    {
        byte[] bytes = new byte[SHA1.HashSizeInBytes];
        Random.Shared.NextBytes(bytes);
        
        var id0 = new GitObjectID(GitObjectIDType.SHA1, bytes);
        var id1 = id0;
        
        Assert.True(GitObjectID.Equals(in id0, in id1));
    }

    [Fact]
    public void ParseLengthTest()
    {
        var data = new string('0', 100);

        _ = GitObjectID.Parse(data.AsSpan(..64), GitObjectIDType.SHA256);
        _ = GitObjectID.Parse(data.AsSpan(..40), GitObjectIDType.SHA1);

        Assert.True(GitObjectID.TryParse(data.AsSpan(..64), out _, GitObjectIDType.SHA256));
        Assert.True(GitObjectID.TryParse(data.AsSpan(..40), out _, GitObjectIDType.SHA1));

        for (int i = 0; i < 100; ++i)
        {
            if (i != 40)
            {
                Assert.ThrowsAny<ArgumentException>(() => GitObjectID.Parse(data.AsSpan(0, i), GitObjectIDType.SHA1));
                Assert.False(GitObjectID.TryParse(data.AsSpan(0, i), out _, GitObjectIDType.SHA1));
            }

            if (i != 64)
            {
                Assert.ThrowsAny<ArgumentException>(() => GitObjectID.Parse(data.AsSpan(0, i), GitObjectIDType.SHA256));
                Assert.False(GitObjectID.TryParse(data.AsSpan(0, i), out _, GitObjectIDType.SHA256));
            }
        }
    }

    [Fact]
    public void CopyPrefixLength()
    {
        var testString = new string('1', 64);
        var id = GitObjectID.Parse(testString, GitObjectIDType.SHA256);

        Assert.Equal(testString, (GitObjectID.CopyPrefix(in id, 64) with { IdType = GitObjectIDType.SHA256 }).ToString());
        Assert.Equal(testString[..40], (GitObjectID.CopyPrefix(in id, 40) with { IdType = GitObjectIDType.SHA1 }).ToString());
    }

    [Fact(DisplayName = "SHA1 CompareTo() ignores extra bytes")]
    public void SHA1CompareToIgnoresExtraBytes()
    {
        GitObjectID x = GitObjectID.Parse("1385f264afb75a56a5bec74243be9b367ba4ca08", GitObjectIDType.SHA1), y = x;

        Assert.True(typeof(GitObjectID).IsValueType);

        Assert.Equal(0, x.CompareTo(y));

        x.Id[20] = 0;
        y.Id[20] = 1;

        Assert.Equal(0, x.CompareTo(y));

        y.Id[20] = 0xF0; // Ensure the upper 4 bits are also ignored

        Assert.Equal(0, x.CompareTo(y));
    }

    [Fact(DisplayName = "SHA1 Equals() ignores extra bytes")]
    public void SHA1EqualsIgnoresExtraBytes()
    {
        GitObjectID x = GitObjectID.Parse("1385f264afb75a56a5bec74243be9b367ba4ca08", GitObjectIDType.SHA1), y = x;

        Assert.True(typeof(GitObjectID).IsValueType);

        Assert.True(x.Equals(y));

        x.Id[20] = 0;
        y.Id[20] = 1;

        Assert.True(x.Equals(y));

        y.Id[20] = 0xF0; // Ensure the upper 4 bits are also ignored

        Assert.True(x.Equals(y));
    }
}