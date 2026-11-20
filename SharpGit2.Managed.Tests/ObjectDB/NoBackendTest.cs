using SharpGit2.Managed.Config;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.ReferenceDB;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Object lookups when the database has no backends.
/// </summary>
public class NoBackendTest
{
    private readonly GitRepository repository;

    public NoBackendTest()
    {
        this.repository = GitRepository.CreateInMemory(GitObjectIDType.SHA1);

        this.repository.SetConfig(new GitConfig(), repositoryOwns: true);
        this.repository.SetObjectDatabase(new GitObjectDatabase(GitObjectIDType.SHA1), repositoryOwns: true);
        this.repository.SetReferenceDatabase(new GitReferenceDatabase(this.repository), repositoryOwns: true);
    }

    [Fact]
    public void WriteFailsWithException()
    {
        Assert.Throws<GitObjectDatabaseException>(() =>
        {
            this.repository.ObjectDatabase.Write("Hello world!\n"u8, GitObjectType.Blob);
        });
    }
}