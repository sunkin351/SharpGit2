using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Threads;

/// <summary>
/// Diffs on many threads, each with its own repository object, over the same "status" sandbox.
/// </summary>
public sealed class ThreadsDiffTests : SharpGit2RepositoryTestBase
{
    private const int Threads = 20;

    private GitTree? a, b;
    private readonly int[] counts = new int[4];
    private bool checkCounts;

    private void SetupTrees()
    {
        // reopen sandbox to flush caches
        string path = this.Repository!.RepositoryPath!;
        this.Repository.Dispose();
        this.Repository = GitRepository.Open(path);

        // avoid competing to load initial index
        _ = this.Repository.Index;

        this.a = (GitTree)this.Repository.RevParseSingle("0017bd4ab1^{tree}")!;
        this.b = (GitTree)this.Repository.RevParseSingle("26a125ee1b^{tree}")!;

        Array.Clear(this.counts);
    }

    private void FreeTrees()
    {
        this.a = null;
        this.b = null;

        if (this.checkCounts)
        {
            Assert.Equal(288, Volatile.Read(ref this.counts[0]));
            Assert.Equal(112, Volatile.Read(ref this.counts[1]));
            Assert.Equal(80, Volatile.Read(ref this.counts[2]));
            Assert.Equal(96, Volatile.Read(ref this.counts[3]));
        }
    }

    private void RunIndexDiffs(int thread)
    {
        using var repo = GitRepository.Open(this.Repository!.RepositoryPath!);
        var opts = new GitDiffOptions();
        int[] exp = [0, 0, 0, 0];

        var diff = (thread & 0x03) switch
        {
            // diff index to workdir
            0 => GitDiff.IndexToWorkDir(repo, null, opts),
            // diff tree 'a' to index
            1 => GitDiff.TreeToIndex(repo, this.a, null, opts),
            // diff tree 'b' to index
            2 => GitDiff.TreeToIndex(repo, this.b, null, opts),
            // diff index to workdir (explicit index)
            _ => GitDiff.IndexToWorkDir(repo, repo.Index, opts),
        };

        // Record the entry count, so the results can be checked against the expected ones
        int i = diff.Count;
        Interlocked.Add(ref this.counts[0], i);
        exp[0] = i;

        while (i > 0)
        {
            switch (diff[--i].Status)
            {
                case GitDeltaType.Modified: exp[1]++; Interlocked.Increment(ref this.counts[1]); break;
                case GitDeltaType.Added: exp[2]++; Interlocked.Increment(ref this.counts[2]); break;
                case GitDeltaType.Deleted: exp[3]++; Interlocked.Increment(ref this.counts[3]); break;
            }
        }

        switch (thread & 0x03)
        {
            case 0:
            case 3:
                Assert.Equal([8, 4, 0, 4], exp);
                break;
            case 1:
                Assert.Equal([12, 3, 7, 2], exp);
                break;
            case 2:
                Assert.Equal([8, 3, 3, 2], exp);
                break;
        }
    }

    [Fact]
    public void ConcurrentDiffs()
    {
        this.InitSandbox(nameof(ThreadsDiffTests), nameof(ConcurrentDiffs), "status");
        this.checkCounts = true;

        ThreadHelpers.RunInParallel(5, 32, this.RunIndexDiffs, this.SetupTrees, this.FreeTrees);
    }

    private void RunIndexDiffsWithModifier(int thread)
    {
        using var repo = GitRepository.Open(this.Repository!.RepositoryPath!);
        var idx = repo.Index;

        // The first thread changes the index while the others diff
        if (thread == 0)
        {
            for (int i = 0; i < 300; ++i)
            {
                try
                {
                    switch (i & 0x03)
                    {
                        case 0: idx.AddByPath("new_file"); break;
                        case 1: idx.RemoveByPath("modified_file"); break;
                        case 2: idx.RemoveByPath("new_file"); break;
                        case 3: idx.AddByPath("modified_file"); break;
                    }
                }
                catch (GitException)
                {
                    // The result of adding the file is ignored
                }

                Thread.Yield();
            }

            return;
        }

        // Use only the explicit index in this test, so it isn't reloaded
        switch (thread & 0x03)
        {
            case 0: // diff index to workdir
                GitDiff.IndexToWorkDir(repo, idx, new GitDiffOptions());
                break;
            case 1: // diff tree 'a' to index
                GitDiff.TreeToIndex(repo, this.a, idx, new GitDiffOptions());
                break;
            case 2: // diff tree 'b' to index
                GitDiff.TreeToIndex(repo, this.b, idx, new GitDiffOptions());
                break;
            case 3: // diff index to workdir reversed
                GitDiff.IndexToWorkDir(repo, idx, new GitDiffOptions { Flags = GitDiffOptionFlags.Reverse });
                break;
        }

        // Results aren't predictable while the index-modifying thread runs
    }

    [Fact]
    public void WithConcurrentIndexModified()
    {
        this.InitSandbox(nameof(ThreadsDiffTests), nameof(WithConcurrentIndexModified), "status");
        this.checkCounts = false;

        ThreadHelpers.RunInParallel(5, 16, this.RunIndexDiffsWithModifier, this.SetupTrees, this.FreeTrees);
    }
}
