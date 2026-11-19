namespace SharpGit2.Managed.Tests.Threads;

/// <summary>
/// Tests of the cache shared by threads. Setting an error on one thread and exiting a thread have no managed
/// counterpart (exceptions, <see cref="Thread"/>). Atomic and thread-local storage primitives are .NET's own, so
/// they aren't tested here.
/// </summary>
public sealed class ThreadsBasicTests : SharpGit2RepositoryTestBase
{
    // Several threads poll the cache at the same time, with one repository shared by all threads.
    [Fact]
    public void Cache()
    {
        this.InitSandbox(nameof(ThreadsBasicTests), nameof(Cache), "testrepo");
        var repo = this.Repository;

        var ids = repo.ObjectDatabase.Enumerate().ToArray();

        ThreadHelpers.RunInParallel(1, 8, _ =>
        {
            foreach (var id in ids)
            {
                var obj = repo.Objects.Lookup(in id, GitObjectType.Any);
                Assert.Equal(id, obj.Oid);
            }
        });
    }

    [Fact]
    public void MultipleInit()
    {
        using (GitRepository.Open(Fixture("testrepo.git")))
        {
        }

        using (GitRepository.Open(Fixture("testrepo.git")))
        {
        }
    }
}
