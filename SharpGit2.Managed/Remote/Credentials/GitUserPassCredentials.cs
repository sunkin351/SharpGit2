namespace SharpGit2.Managed.Remote.Credentials;

public class GitUserPassCredentials : GitCredential
{
    public string UserName { get; }

    public string Password { get; }

    public GitUserPassCredentials(string username, string password)
    {
        this.UserName = username;
        this.Password = password;
    }
}