using SharpGit2.Managed.Config;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.ReferenceDB;

namespace SharpGit2.Managed.Tests.ObjectDB;

public class NoBackendTest
{
    private readonly GitRepository repository;

    public NoBackendTest()
    {
        this.repository = new GitRepository(GitObjectIDType.SHA1);

        this.repository.Config = new GitConfig();
        this.repository.ObjectDatabase = new GitObjectDatabase(GitObjectIDType.SHA1);
        this.repository.ReferenceDatabase = new GitReferenceDatabase(this.repository);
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