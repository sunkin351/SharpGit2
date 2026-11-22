using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed.Tests.Network.Remote;

public class RemoteNameValidationTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("//")]
    [InlineData(".lock")]
    [InlineData("a.lock")]
    [InlineData("/no/leading/slash")]
    [InlineData("no/trailing/slash/")]
    [InlineData("")]
    [InlineData(null)]
    public void CanDetectInvalidFormats(string? name)
    {
        Assert.False(GitRemote.IsValidRemoteName(name));
    }

    [Theory]
    [InlineData("webmatrix")]
    [InlineData("yishaigalatzer/rules")]
    public void WontHopefullyChokeOnValidFormats(string name)
    {
        Assert.True(GitRemote.IsValidRemoteName(name));
    }

    // The refspec built around the name ("refs/heads/test:refs/remotes/<name>/test", 34 chars more) lives on the
    // stack up to 256 chars and in a pooled array beyond, so cover both sides of that limit
    [Theory]
    [InlineData(222)]
    [InlineData(223)]
    [InlineData(1000)]
    public void LongNamesAreValidatedWholly(int length)
    {
        string name = new('a', length);

        Assert.True(GitRemote.IsValidRemoteName(name));
        Assert.False(GitRemote.IsValidRemoteName(name[..^2] + ".."));
    }
}