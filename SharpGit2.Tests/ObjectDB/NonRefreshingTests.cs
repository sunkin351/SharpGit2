namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Without refresh support, every lookup asks the backend once.
/// </summary>
public sealed class NonRefreshingTests() : OdbRefreshTestBase(false)
{
    [Fact]
    public void ExistsIsInvokedOnceOnFailure()
    {
        Assert.False(this.Odb.Exists(in NonExistingId));
        Assert.Equal(1, this.Fake.ExistsCalls);
    }

    [Fact]
    public void ReadIsInvokedOnceOnFailure()
    {
        Assert.Throws<GitObjectNotFoundException>(() => this.Repository!.Objects.Lookup(in NonExistingId));
        Assert.Equal(1, this.Lookups);
    }

    [Fact]
    public void ReadPrefixIsInvokedOnceOnFailure()
    {
        Assert.Throws<GitObjectNotFoundException>(() => this.Repository!.Objects.LookupPrefix(in NonExistingId, 7));
        Assert.Equal(1, this.PrefixLookups);
    }

    [Fact]
    public void ReadHeaderIsInvokedOnceOnFailure()
    {
        Assert.False(this.Odb.TryReadHeader(in NonExistingId, out _, out _));
        Assert.Equal(1, this.Fake.ReadHeaderCalls);
    }

    [Fact]
    public void ExistsIsInvokedOnceOnSuccess()
    {
        Assert.True(this.Odb.Exists(in ExistingId));
        Assert.Equal(1, this.Fake.ExistsCalls);
    }

    [Fact]
    public void ReadIsInvokedOnceOnSuccess()
    {
        Assert.IsType<GitBlob>(this.Repository!.Objects.Lookup(in ExistingId));
        Assert.Equal(1, this.Fake.ReadCalls);
    }

    [Fact]
    public void ReadPrefixIsInvokedOnceOnSuccess()
    {
        Assert.IsType<GitBlob>(this.Repository!.Objects.LookupPrefix(in ExistingId, 7));
        Assert.Equal(1, this.PrefixLookups);
    }

    [Fact]
    public void ReadHeaderIsInvokedOnceOnSuccess()
    {
        Assert.True(this.Odb.TryReadHeader(in ExistingId, out _, out _));
        Assert.Equal(1, this.Fake.ReadHeaderCalls);
    }

    [Fact]
    public void ReadIsInvokedOnceWhenRevparsingAFullOid()
    {
        Assert.ThrowsAny<GitException>(() => this.Repository!.RevParseSingle("deadbeefdeadbeefdeadbeefdeadbeefdeadbeef"));
        Assert.Equal(1, this.Lookups);
    }
}
