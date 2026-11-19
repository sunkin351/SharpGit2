namespace SharpGit2.Managed.Tests.Network;

/// <summary>
/// Tests of the stock user name and password credential, <see cref="GitUserPassCredential"/>.
/// </summary>
public sealed class CredentialTests
{
    private const string NotPorted = "The stock userpass credential callback (git_credential_userpass) isn't ported yet";

    [Fact(Skip = NotPorted)]
    public void StockUserpassValidatesArgs()
    {
    }

    [Fact(Skip = NotPorted)]
    public void StockUserpassValidatesThatMethodIsAllowed()
    {
    }

    [Fact(Skip = NotPorted)]
    public void StockUserpassProperlyHandlesUsernameInUrl()
    {
    }
}
