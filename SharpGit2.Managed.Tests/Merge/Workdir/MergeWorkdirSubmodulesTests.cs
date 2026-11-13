using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Merge.Workdir;

/// <summary>
/// Merges in a working directory with submodules, against the merge-resolve fixture: automerge, taking the
/// changed submodule, and update/delete conflicts.
/// </summary>
public class MergeWorkdirSubmodulesTests : MergeWorkdirTestBase
{
    public MergeWorkdirSubmodulesTests() : base(nameof(MergeWorkdirSubmodulesTests), "merge-resolve")
    {
    }

    [Fact]
    public void Automerge()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "caff6b7d44973f53e3e0cf31d0d695188b19aec6", 0, ".gitmodules"),
            E(100644, "950a663a6a7b2609eed1ed1ba9f41eb1a3192a9f", 0, "file1.txt"),
            E(100644, "343e660b9cb4bee5f407c2e33fcb9df24d9407a4", 0, "file2.txt"),
            E(160000, "d3d806a4bef96889117fd7ebac0e3cb5ec152932", 1, "submodule"),
            E(160000, "297aa6cd028b3336c7802c7a6f49143da4e1602d", 2, "submodule"),
            E(160000, "ae39c77c70cb6bad18bb471912460c4e1ba0f586", 3, "submodule"),
        ];

        var repo = this.Repository!;

        repo.Reset(repo.Objects.LookupCommit(repo.References.Lookup("refs/heads/submodules").Peel(GitObjectType.Commit).Oid), GitResetType.Hard);

        var theirHead = repo.GetAnnotatedCommit(repo.References.Lookup("refs/heads/submodules-branch"));

        repo.Merge([theirHead]);

        AssertIndex(this.RepoIndex, mergeIndexEntries);

        Assert.True(this.RepoIndex.HasConflicts());

        // Puts a real Git repository at the submodule path, adds it to the index, and expects the conflict to be resolved.
        string submodule = this.SandboxFilePath("submodule");
        FileSystemCopyDirectory(Fixture("testrepo"), submodule);
        FileSystemRename(Path.Join(submodule, ".gitted"), Path.Join(submodule, ".git"));

        this.RepoIndex.AddByPath("submodule");
        Assert.False(this.RepoIndex.HasConflicts());
    }

    [Fact]
    public void TakeChanged()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "caff6b7d44973f53e3e0cf31d0d695188b19aec6", 0, ".gitmodules"),
            E(100644, "b438ff23300b2e0f80b84a6f30140dfa91e71423", 0, "file1.txt"),
            E(100644, "f27fbafdfa6693f8f7a5128506fe3e338dbfcad2", 0, "file2.txt"),
            E(160000, "297aa6cd028b3336c7802c7a6f49143da4e1602d", 0, "submodule"),
        ];

        var repo = this.Repository!;

        repo.Reset(repo.Objects.LookupCommit(repo.References.Lookup("refs/heads/submodules").Peel(GitObjectType.Commit).Oid), GitResetType.Hard);

        var theirHead = repo.GetAnnotatedCommit(repo.References.Lookup("refs/heads/submodules-branch2"));

        repo.Merge([theirHead]);

        AssertIndex(this.RepoIndex, mergeIndexEntries);
    }

    [Fact]
    public void UpdateDeleteConflict()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "e69de29bb2d1d6434b8b29ae775ad8c2e48c5391", 0, ".gitmodules"),
            E(100644, "5887a5e516c53bd58efb0f02ec6aa031b6fe9ad7", 0, "file1.txt"),
            E(100644, "4218670ab81cc219a9f94befb5c5dad90ec52648", 0, "file2.txt"),
            E(160000, "d3d806a4bef96889117fd7ebac0e3cb5ec152932", 1, "submodule"),
            E(160000, "297aa6cd028b3336c7802c7a6f49143da4e1602d", 3, "submodule"),
        ];

        var repo = this.Repository!;

        repo.Reset(repo.Objects.LookupCommit(repo.References.Lookup("refs/heads/delete-submodule").Peel(GitObjectType.Commit).Oid), GitResetType.Hard);

        var theirHead = repo.GetAnnotatedCommit(repo.References.Lookup("refs/heads/submodules"));

        repo.Merge([theirHead]);

        AssertIndex(this.RepoIndex, mergeIndexEntries);
    }
}
