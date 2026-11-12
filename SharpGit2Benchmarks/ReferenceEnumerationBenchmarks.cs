using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using SharpGit2Benchmarks.LibGit2;

using NativeRepository = SharpGit2Benchmarks.LibGit2.Git2.Repository;
using NativeReferenceIterator = SharpGit2Benchmarks.LibGit2.Git2.ReferenceIterator;
using ManagedRepository = SharpGit2.Managed.GitRepository;

using static SharpGit2Benchmarks.LibGit2.GitNativeApi;

using GitRepositoryOpenFlags = SharpGit2.Managed.GitRepositoryOpenFlags;

namespace SharpGit2Benchmarks;

[SimpleJob]
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public unsafe class ReferenceEnumerationBenchmarks
{
    private ManagedRepository ManagedRepository;
    private NativeRepository* NativeRepository;

    private static void ThrowIfError(GitError error)
    {
        Git2.ThrowIfError(error);
    }

    [GlobalSetup]
    public void Setup()
    {
        string repoPath = Path.GetFullPath("../../../../TestingResources/testrepo.git");
        this.ManagedRepository = ManagedRepository.Open(repoPath, GitRepositoryOpenFlags.Bare | GitRepositoryOpenFlags.NoSearch);

        NativeRepository* repo = null;
        ThrowIfError(git_repository_open(&repo, repoPath));
        this.NativeRepository = repo;
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        git_repository_free(this.NativeRepository);
        this.NativeRepository = null;

        this.ManagedRepository.Dispose();
        this.ManagedRepository = null;
    }

    [Benchmark(Description = "Managed"), BenchmarkCategory("enumerate-names")]
    public void EnumerateReferenceNamesManaged()
    {
        foreach (string name in this.ManagedRepository.References.EnumerateReferenceNames())
        {
        }
    }

    [Benchmark(Baseline = true, Description = "Native"), BenchmarkCategory("enumerate-names")]
    public void EnumerateReferenceNamesNative()
    {
        NativeReferenceIterator* iterator = null;
        ThrowIfError(git_reference_iterator_new(&iterator, this.NativeRepository));
        try
        {
            byte* name = null;
            while (git_reference_next_name(&name, iterator) == 0)
            {
                name = null;
            }
        }
        finally
        {
            git_reference_iterator_free(iterator);
        }
    }
}