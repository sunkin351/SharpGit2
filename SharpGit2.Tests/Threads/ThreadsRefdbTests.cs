namespace SharpGit2.Managed.Tests.Threads;

/// <summary>
/// Creates, deletes and compresses references from several threads. A thread retries while an operation fails
/// with <see cref="GitReferenceLockedException"/>, and for compression also <see cref="GitReferenceModifiedException"/>.
/// </summary>
public sealed class ThreadsRefdbTests : SharpGit2RepositoryTestBase
{
    private const int Threads = 20;

    /// <summary>How many references each thread creates or deletes.</summary>
    private const int NRefs = 10;

    // Compression isn't run concurrently on Windows
    private static bool ConcurrentCompress => !OperatingSystem.IsWindows();

    private int expected;

    private static T RetryLocked<T>(Func<T> action)
    {
        while (true)
        {
            try
            {
                return action();
            }
            catch (GitReferenceLockedException)
            {
                // The reference is locked by another operation; retry
            }
        }
    }

    private static void Compress(GitRepository repo)
    {
        while (true)
        {
            try
            {
                repo.ReferenceDatabase.Compress();
                return;
            }
            catch (GitReferenceLockedException)
            {
                // The reference is locked by another operation; retry
            }
            catch (GitReferenceModifiedException)
            {
                // The reference changed during the compression; retry
            }
        }
    }

    private void IterateRefs(string path)
    {
        using var repo = GitRepository.Open(path);

        var refs = RetryLocked(() => repo.References.EnumerateReferences().ToList());
        int count = 0;

        foreach (var reference in refs)
        {
            Assert.NotNull(reference);
            count++;
        }

        if (this.expected > 0)
        {
            Assert.Equal(this.expected, count);
        }
    }

    private static void CreateRefs(string path, int id)
    {
        using var repo = GitRepository.Open(path);

        var head = RetryLocked(() => repo.References.NameToId("HEAD"));

        for (int i = 0; i < NRefs; ++i)
        {
            string name = $"refs/heads/thread-{id:D3}-{i:D2}";
            RetryLocked(() => repo.References.Create(name, in head, false));

            if (ConcurrentCompress && i == NRefs / 2)
            {
                Compress(repo);
            }
        }
    }

    private static void DeleteRefs(string path, int id)
    {
        using var repo = GitRepository.Open(path);

        for (int i = 0; i < NRefs; ++i)
        {
            string name = $"refs/heads/thread-{id & ~0x3:D3}-{i:D2}";

            if (repo.References.TryLookup(name, out var reference))
            {
                try
                {
                    RetryLocked(() =>
                    {
                        reference.Delete();
                        return 0;
                    });
                }
                catch (GitReferenceNotFoundException)
                {
                    // Sometimes we race with other deleter threads
                }
            }

            if (ConcurrentCompress && i == NRefs / 2)
            {
                Compress(repo);
            }
        }
    }

    [Fact]
    public void EditWhileIterate()
    {
        this.InitSandbox(nameof(ThreadsRefdbTests), nameof(EditWhileIterate), "testrepo2");

        var head = this.Repository.References.NameToId("HEAD");

        // make a bunch of references
        for (int r = 0; r < 50; ++r)
        {
            this.Repository.References.Create($"refs/heads/starter-{r:D3}", in head, false);
        }

        this.Repository.ReferenceDatabase.Compress();

        this.expected = -1;

        // reopen to flush caches
        string path = this.Repository.RepositoryPath!;
        this.Repository.Dispose();
        this.Repository = GitRepository.Open(path);

        ThreadHelpers.RunThreads(Threads, t =>
        {
            switch (t & 0x3)
            {
                case 0: CreateRefs(path, t); break;
                case 1: DeleteRefs(path, t); break;
                default: this.IterateRefs(path); break;
            }
        });

        ThreadHelpers.RunThreads(Threads, _ => this.IterateRefs(path));
    }
}
