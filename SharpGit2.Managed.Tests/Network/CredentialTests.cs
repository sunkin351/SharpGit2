using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed.Tests.Network;

/// <summary>
/// Tests of the stock user name and password credential: <see cref="GitUserPassCredential.FromRequest"/> and
/// <see cref="GitUserPassCredential.Callback"/>. A null credential means the callback gave up; a missing payload or
/// password is an <see cref="ArgumentNullException"/>.
/// </summary>
public sealed class CredentialTests
{
    private static GitCredentialRequest Request(GitCredentialType allowedTypes, string? usernameFromUrl = null) =>
        new("https://example.com/repo.git", usernameFromUrl, allowedTypes, GitCredentialTarget.Remote, 1, null);

    [Fact]
    public void StockUserpassValidatesArgs()
    {
        // no payload / no password
        Assert.Throws<ArgumentNullException>(() => GitUserPassCredential.FromRequest(Request(0), "user", null!));
        Assert.Throws<ArgumentNullException>(() => GitUserPassCredential.Callback("user", null!));

        // no user name, in the payload or the URL
        Assert.Null(GitUserPassCredential.FromRequest(Request(0), null, "pass"));
    }

    [Fact]
    public void StockUserpassValidatesThatMethodIsAllowed()
    {
        Assert.Null(GitUserPassCredential.FromRequest(Request(0), "user", "pass"));

        var credential = Assert.IsType<GitUserPassCredential>(GitUserPassCredential.FromRequest(Request(GitCredentialType.UserPassPlaintext), "user", "pass"));
        Assert.Equal("user", credential.Username);
        Assert.Equal("pass", credential.Password);
    }

    [Fact]
    public void StockUserpassProperlyHandlesUsernameInUrl()
    {
        Assert.Equal("alice", GitUserPassCredential.FromRequest(Request(GitCredentialType.UserPassPlaintext), "alice", "password")!.Username);

        // the payload's user name wins over the URL's
        Assert.Equal("alice", GitUserPassCredential.FromRequest(Request(GitCredentialType.UserPassPlaintext, "bob"), "alice", "password")!.Username);

        // without one in the payload, the URL's is used
        Assert.Equal("bob", GitUserPassCredential.FromRequest(Request(GitCredentialType.UserPassPlaintext, "bob"), null, "password")!.Username);
    }

    // A server asking only for a user name (SSH's first step) gets a user name credential.
    [Fact]
    public void StockUserpassAnswersAUsernameRequest()
    {
        var credential = GitUserPassCredential.FromRequest(Request(GitCredentialType.Username | GitCredentialType.UserPassPlaintext), "user", "pass");

        Assert.Equal("user", Assert.IsType<GitUsernameCredential>(credential).Username);
    }

    // The callback form answers like FromRequest.
    [Fact]
    public async Task CallbackAnswersLikeFromRequest()
    {
        var callback = GitUserPassCredential.Callback(null, "pass");

        var credential = await callback(Request(GitCredentialType.UserPassPlaintext, "bob"), TestContext.Current.CancellationToken);
        Assert.Equal("bob", Assert.IsType<GitUserPassCredential>(credential).Username);

        Assert.Null(await callback(Request(GitCredentialType.UserPassPlaintext), TestContext.Current.CancellationToken));
    }
}
