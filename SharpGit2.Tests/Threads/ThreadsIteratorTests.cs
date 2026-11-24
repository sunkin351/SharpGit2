using SharpGit2.Managed.Internal;

using Xunit.Sdk;

namespace SharpGit2.Managed.Tests.Threads;

/// <summary>
/// Walks the working directory and the repository from several threads at once,
/// each with its own repository object.
/// </summary>
public sealed class ThreadsIteratorTests : SharpGit2RepositoryTestBase
{
    private void RunWorkDirIterator(int thread)
    {
        using var repo = GitRepository.Open(this.Repository!.RepositoryPath!);
        var iter = (GitFileSystemIterator)GitIterator.ForWorkDir(repo, null, null, new GitIteratorOptions { Flags = GitIteratorFlags.DontAutoExpand });

        bool hasEntry = iter.TryGetCurrent(out var entry);

        while (hasEntry)
        {
            _ = iter.CurrentIsIgnored;

            if (entry.Mode == (uint)GitFileMode.Tree)
            {
                hasEntry = iter.AdvanceInto(out entry) switch
                {
                    GitIteratorResult.Entry => true,
                    GitIteratorResult.Over => false,
                    GitIteratorResult.NotFound => iter.Advance(out entry),
                    var result => throw new XunitException($"unexpected {result} advancing into '{entry.Path}'")
                };
            }
            else
            {
                hasEntry = iter.Advance(out entry);
            }
        }
    }

    [Fact]
    public void WorkDir()
    {
        this.InitSandbox(nameof(ThreadsIteratorTests), nameof(WorkDir), "status");

        ThreadHelpers.RunInParallel(1, 20, this.RunWorkDirIterator);
    }
}
