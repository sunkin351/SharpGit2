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
    public void CanDetectInvalidFormats(string name)
    {
        Assert.False(GitRemote.RemoteNameIsValid(name));
    }

    [Theory]
    [InlineData("webmatrix")]
    [InlineData("yishaigalatzer/rules")]
    public void WontHopefullyChokeOnValidFormats(string name)
    {
        Assert.True(GitRemote.RemoteNameIsValid(name));
    }
}