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
        var data = new string('0', 64);

        _ = GitObjectID.Parse(data, GitObjectIDType.SHA256);

        Assert.True(GitObjectID.TryParse(data, out _, GitObjectIDType.SHA256));
        Assert.True(GitObjectID.TryParse(data.AsSpan(0, 40), out _, GitObjectIDType.SHA1));
    }

    [Fact]
    public void CopyPrefixLength()
    {
        var id = GitObjectID.Parse(new string('1', 64), GitObjectIDType.SHA256);
        GitObjectID.CopyPrefix(in id, 64);
    }


}