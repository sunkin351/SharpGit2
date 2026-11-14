using System.Text;

using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Merge;

using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Merge.Workdir;

/// <summary>
/// Merges of branches in a working directory, against the merge-resolve fixture: automerge, conflict styles,
/// favor options, unrelated histories and binary files.
/// </summary>
public class MergeWorkdirSimpleTests : MergeWorkdirTestBase
{
    public MergeWorkdirSimpleTests() : base(nameof(MergeWorkdirSimpleTests), "merge-resolve")
    {

        // The user's merge.conflictstyle must not interfere
        this.Repository!.Config.Set("merge.conflictstyle", "merge");
    }

    private void MergeSimpleBranch(GitMergeFileFavor favor, GitCheckoutStrategy additionalStrategy)
    {
        var theirHead = this.Repository!.GetAnnotatedCommit(Oid("7cb63eed597130ba4abb87b3e544b85021905520"));

        var mergeOpts = new GitMergeOptions { FileFavor = favor };
        var checkoutOpts = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.AllowConflicts | additionalStrategy };

        this.Repository!.Merge([theirHead], mergeOpts, checkoutOpts);
    }

    [Fact]
    public void Automerge()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "f2e1550a0c9e53d5811175864a29536642ae3821", 0, "automergeable.txt"),
            E(100644, "4eb04c9e79e88f6640d01ff5b25ca2a60764f216", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),

            E(100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", 1, "conflicting.txt"),
            E(100644, "4e886e602529caa9ab11d71f86634bd1b6e0de10", 2, "conflicting.txt"),
            E(100644, "2bd0a343aeef7a2cf0d158478966a6e587ff3863", 3, "conflicting.txt"),

            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        MergeReucEntry[] mergeReucEntries =
        [
            R("automergeable.txt", 100644, 100644, 100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", "058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe"),
            R("removed-in-branch.txt", 100644, 100644, 0, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", "dfe3f22baa1f6fce5447901c3086bae368de6bdd", ""),
            R("removed-in-master.txt", 100644, 0, 100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", "", "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5")
        ];

        this.Repository!.Config.Set("core.autocrlf", false);

        this.MergeSimpleBranch(GitMergeFileFavor.Normal, 0);

        Assert.Equal(ConflictData.AutomergeableMergedFile, this.ReadSandboxFile("automergeable.txt"));

        AssertIndex(this.RepoIndex, mergeIndexEntries);
        AssertReuc(this.RepoIndex, mergeReucEntries);

        Assert.True(this.RepoIndex.TryGetByPath("automergeable.txt", 0, out var entry));
        Assert.Equal((uint)ConflictData.AutomergeableMergedFile.Length, entry.FileSize);
    }

    [Fact]
    public void IndexReload()
    {
        using var tmpRepo = GitRepository.Open(this.Repository!.WorkingDirectory!);
        var tmpIndex = tmpRepo.Index;

        this.RepoIndex.Read(false);

        this.RepoIndex.Add(new GitIndexEntry
        {
            Mode = (uint)GitFileMode.Blob,
            Id = Oid("11deab00b2d3a6f5a3073988ac050c2d7b6655e2"),
            Path = "automergeable.txt"
        });

        tmpIndex.AddByPath("automergeable.txt");
        tmpIndex.Write();

        var theirHead = this.Repository!.GetAnnotatedCommit(Oid("7cb63eed597130ba4abb87b3e544b85021905520"));

        this.Repository!.Merge([theirHead]);
    }

    [FactOnWin32]
    public void AutomergeCrlf()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "f2e1550a0c9e53d5811175864a29536642ae3821", 0, "automergeable.txt"),
            E(100644, "4eb04c9e79e88f6640d01ff5b25ca2a60764f216", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),

            E(100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", 1, "conflicting.txt"),
            E(100644, "4e886e602529caa9ab11d71f86634bd1b6e0de10", 2, "conflicting.txt"),
            E(100644, "2bd0a343aeef7a2cf0d158478966a6e587ff3863", 3, "conflicting.txt"),

            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        MergeReucEntry[] mergeReucEntries =
        [
            R("automergeable.txt", 100644, 100644, 100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", "058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe"),
            R("removed-in-branch.txt", 100644, 100644, 0, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", "dfe3f22baa1f6fce5447901c3086bae368de6bdd", ""),
            R("removed-in-master.txt", 100644, 0, 100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", "", "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5")
        ];

        this.Repository!.Config.Set("core.autocrlf", true);

        this.MergeSimpleBranch(GitMergeFileFavor.Normal, 0);

        Assert.Equal(ConflictData.AutomergeableMergedFileCrlf, this.ReadSandboxFile("automergeable.txt"));

        AssertIndex(this.RepoIndex, mergeIndexEntries);
        AssertReuc(this.RepoIndex, mergeReucEntries);

        Assert.True(this.RepoIndex.TryGetByPath("automergeable.txt", 0, out var entry));
        Assert.Equal((uint)ConflictData.AutomergeableMergedFileCrlf.Length, entry.FileSize);
    }

    [Fact]
    public void Mergefile()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "f2e1550a0c9e53d5811175864a29536642ae3821", 0, "automergeable.txt"),
            E(100644, "4eb04c9e79e88f6640d01ff5b25ca2a60764f216", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),

            E(100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", 1, "conflicting.txt"),
            E(100644, "4e886e602529caa9ab11d71f86634bd1b6e0de10", 2, "conflicting.txt"),
            E(100644, "2bd0a343aeef7a2cf0d158478966a6e587ff3863", 3, "conflicting.txt"),

            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        MergeReucEntry[] mergeReucEntries =
        [
            R("automergeable.txt", 100644, 100644, 100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", "058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe"),
            R("removed-in-branch.txt", 100644, 100644, 0, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", "dfe3f22baa1f6fce5447901c3086bae368de6bdd", ""),
            R("removed-in-master.txt", 100644, 0, 100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", "", "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5")
        ];

        this.Repository!.Config.Set("core.autocrlf", false);

        this.MergeSimpleBranch(GitMergeFileFavor.Normal, 0);

        Assert.Equal(ConflictData.ConflictingMergeFile, this.ReadSandboxFile("conflicting.txt"));
        Assert.Equal("Merge commit '7cb63eed597130ba4abb87b3e544b85021905520'\n\n#Conflicts:\n#\tconflicting.txt\n", this.ReadSandboxFile(".git/MERGE_MSG"));

        AssertIndex(this.RepoIndex, mergeIndexEntries);
        AssertReuc(this.RepoIndex, mergeReucEntries);
    }

    // A merge base whose message can't be decoded has no summary, so the ancestor is labeled with its
    // abbreviated id, as git labels a single merge base.
    [Fact]
    public void Diff3UndecodableAncestorMessage()
    {
        var repo = this.Repository!;
        var theirId = Oid("7cb63eed597130ba4abb87b3e544b85021905520");
        var ours = repo.Objects.LookupCommit(repo.References.Lookup("HEAD").Peel(GitObjectType.Commit).Oid);
        var their = repo.Objects.LookupCommit(in theirId);
        Assert.True(repo.TryFindMergeBase(ours.ObjectID, in theirId, out var baseId));

        // Copies of the three commits, the base with a Latin-1 message and no encoding header (invalid UTF-8).
        var signature = new GitSignature("A U Thor", "author@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000000));
        byte[] rawBase =
        [
            .. Encoding.UTF8.GetBytes(
                $"tree {repo.Objects.LookupCommit(in baseId).TreeId}\n"
                + "author A U Thor <author@example.com> 1700000000 +0000\n"
                + "committer A U Thor <author@example.com> 1700000000 +0000\n\n"),
            0x63, 0x61, 0x66, 0xE9, (byte)'\n', // "caf\xE9"
        ];
        var newBaseId = repo.ObjectDatabase.Write(rawBase, GitObjectType.Commit);
        var newBase = repo.Objects.LookupCommit(in newBaseId);
        Assert.IsType<byte[]>(newBase.Message.Value);

        var newOursId = repo.CreateCommitInternal(null, signature, signature, "ours\n", null, ours.TreeId, [newBaseId], true);
        var newTheirId = repo.CreateCommitInternal(null, signature, signature, "theirs\n", null, their.TreeId, [newBaseId], true);

        repo.SetHeadDetached(in newOursId); // Same tree as before, so the index and working directory still match.
        repo.Config.Set("core.autocrlf", false);

        repo.Merge(
            [repo.GetAnnotatedCommit(newTheirId)],
            new GitMergeOptions(),
            new GitCheckoutOptions { Strategy = GitCheckoutStrategy.AllowConflicts | GitCheckoutStrategy.ConflictStyleDiff3 });

        Assert.Contains($"\n||||||| {newBase.GetShortId()}\n", this.ReadSandboxFile("conflicting.txt"));
    }

    [Fact]
    public void Diff3()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "f2e1550a0c9e53d5811175864a29536642ae3821", 0, "automergeable.txt"),
            E(100644, "4eb04c9e79e88f6640d01ff5b25ca2a60764f216", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),

            E(100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", 1, "conflicting.txt"),
            E(100644, "4e886e602529caa9ab11d71f86634bd1b6e0de10", 2, "conflicting.txt"),
            E(100644, "2bd0a343aeef7a2cf0d158478966a6e587ff3863", 3, "conflicting.txt"),

            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        MergeReucEntry[] mergeReucEntries =
        [
            R("automergeable.txt", 100644, 100644, 100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", "058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe"),
            R("removed-in-branch.txt", 100644, 100644, 0, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", "dfe3f22baa1f6fce5447901c3086bae368de6bdd", ""),
            R("removed-in-master.txt", 100644, 0, 100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", "", "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5")
        ];

        this.Repository!.Config.Set("core.autocrlf", false);

        this.MergeSimpleBranch(GitMergeFileFavor.Normal, GitCheckoutStrategy.ConflictStyleDiff3);

        Assert.Equal(ConflictData.ConflictingDiff3File, this.ReadSandboxFile("conflicting.txt"));

        AssertIndex(this.RepoIndex, mergeIndexEntries);
        AssertReuc(this.RepoIndex, mergeReucEntries);
    }

    [Fact]
    public void Zdiff3()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "f2e1550a0c9e53d5811175864a29536642ae3821", 0, "automergeable.txt"),
            E(100644, "4eb04c9e79e88f6640d01ff5b25ca2a60764f216", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),

            E(100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", 1, "conflicting.txt"),
            E(100644, "4e886e602529caa9ab11d71f86634bd1b6e0de10", 2, "conflicting.txt"),
            E(100644, "2bd0a343aeef7a2cf0d158478966a6e587ff3863", 3, "conflicting.txt"),

            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        MergeReucEntry[] mergeReucEntries =
        [
            R("automergeable.txt", 100644, 100644, 100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", "058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe"),
            R("removed-in-branch.txt", 100644, 100644, 0, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", "dfe3f22baa1f6fce5447901c3086bae368de6bdd", ""),
            R("removed-in-master.txt", 100644, 0, 100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", "", "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5")
        ];

        this.Repository!.Config.Set("core.autocrlf", false);

        this.MergeSimpleBranch(GitMergeFileFavor.Normal, GitCheckoutStrategy.ConflictStyleZDiff3);

        Assert.Equal(ConflictData.ConflictingZdiff3File, this.ReadSandboxFile("conflicting.txt"));

        AssertIndex(this.RepoIndex, mergeIndexEntries);
        AssertReuc(this.RepoIndex, mergeReucEntries);
    }

    [Fact]
    public void Union()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "f2e1550a0c9e53d5811175864a29536642ae3821", 0, "automergeable.txt"),
            E(100644, "4eb04c9e79e88f6640d01ff5b25ca2a60764f216", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),

            E(100644, "72cdb057b340205164478565e91eb71647e66891", 0, "conflicting.txt"),

            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        MergeReucEntry[] mergeReucEntries =
        [
            R("automergeable.txt", 100644, 100644, 100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", "058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe"),
            R("conflicting.txt", 100644, 100644, 100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", "4e886e602529caa9ab11d71f86634bd1b6e0de10", "2bd0a343aeef7a2cf0d158478966a6e587ff3863"),
            R("removed-in-branch.txt", 100644, 100644, 0, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", "dfe3f22baa1f6fce5447901c3086bae368de6bdd", ""),
            R("removed-in-master.txt", 100644, 0, 100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", "", "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5")
        ];

        this.Repository!.Config.Set("core.autocrlf", false);

        this.MergeSimpleBranch(GitMergeFileFavor.Union, 0);

        Assert.Equal(ConflictData.ConflictingUnionFile, this.ReadSandboxFile("conflicting.txt"));

        AssertIndex(this.RepoIndex, mergeIndexEntries);
        AssertReuc(this.RepoIndex, mergeReucEntries);
    }

    [Fact]
    public void GitattributesUnion()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "f2e1550a0c9e53d5811175864a29536642ae3821", 0, "automergeable.txt"),
            E(100644, "4eb04c9e79e88f6640d01ff5b25ca2a60764f216", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),

            E(100644, "72cdb057b340205164478565e91eb71647e66891", 0, "conflicting.txt"),

            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        MergeReucEntry[] mergeReucEntries =
        [
            R("automergeable.txt", 100644, 100644, 100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", "058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe"),
            R("conflicting.txt", 100644, 100644, 100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", "4e886e602529caa9ab11d71f86634bd1b6e0de10", "2bd0a343aeef7a2cf0d158478966a6e587ff3863"),
            R("removed-in-branch.txt", 100644, 100644, 0, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", "dfe3f22baa1f6fce5447901c3086bae368de6bdd", ""),
            R("removed-in-master.txt", 100644, 0, 100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", "", "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5")
        ];

        this.Repository!.Config.Set("core.autocrlf", false);
        File.WriteAllText(this.SandboxFilePath(".gitattributes"), "conflicting.txt merge=union\n");

        this.MergeSimpleBranch(GitMergeFileFavor.Normal, 0);

        Assert.Equal(ConflictData.ConflictingUnionFile, this.ReadSandboxFile("conflicting.txt"));

        AssertIndex(this.RepoIndex, mergeIndexEntries);
        AssertReuc(this.RepoIndex, mergeReucEntries);
    }

    [Fact]
    public void Diff3FromConfig()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "f2e1550a0c9e53d5811175864a29536642ae3821", 0, "automergeable.txt"),
            E(100644, "4eb04c9e79e88f6640d01ff5b25ca2a60764f216", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),

            E(100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", 1, "conflicting.txt"),
            E(100644, "4e886e602529caa9ab11d71f86634bd1b6e0de10", 2, "conflicting.txt"),
            E(100644, "2bd0a343aeef7a2cf0d158478966a6e587ff3863", 3, "conflicting.txt"),

            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        MergeReucEntry[] mergeReucEntries =
        [
            R("automergeable.txt", 100644, 100644, 100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", "058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe"),
            R("removed-in-branch.txt", 100644, 100644, 0, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", "dfe3f22baa1f6fce5447901c3086bae368de6bdd", ""),
            R("removed-in-master.txt", 100644, 0, 100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", "", "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5")
        ];
        this.Repository!.Config.Set("merge.conflictstyle", "diff3");

        this.Repository!.Config.Set("core.autocrlf", false);

        this.MergeSimpleBranch(GitMergeFileFavor.Normal, 0);

        Assert.Equal(ConflictData.ConflictingDiff3File, this.ReadSandboxFile("conflicting.txt"));

        AssertIndex(this.RepoIndex, mergeIndexEntries);
        AssertReuc(this.RepoIndex, mergeReucEntries);
    }

    [Fact]
    public void Zdiff3FromConfig()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "f2e1550a0c9e53d5811175864a29536642ae3821", 0, "automergeable.txt"),
            E(100644, "4eb04c9e79e88f6640d01ff5b25ca2a60764f216", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),

            E(100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", 1, "conflicting.txt"),
            E(100644, "4e886e602529caa9ab11d71f86634bd1b6e0de10", 2, "conflicting.txt"),
            E(100644, "2bd0a343aeef7a2cf0d158478966a6e587ff3863", 3, "conflicting.txt"),

            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        MergeReucEntry[] mergeReucEntries =
        [
            R("automergeable.txt", 100644, 100644, 100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", "058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe"),
            R("removed-in-branch.txt", 100644, 100644, 0, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", "dfe3f22baa1f6fce5447901c3086bae368de6bdd", ""),
            R("removed-in-master.txt", 100644, 0, 100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", "", "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5")
        ];
        this.Repository!.Config.Set("merge.conflictstyle", "zdiff3");

        this.Repository!.Config.Set("core.autocrlf", false);

        this.MergeSimpleBranch(GitMergeFileFavor.Normal, 0);

        Assert.Equal(ConflictData.ConflictingZdiff3File, this.ReadSandboxFile("conflicting.txt"));

        AssertIndex(this.RepoIndex, mergeIndexEntries);
        AssertReuc(this.RepoIndex, mergeReucEntries);
    }

    [Fact]
    public void MergeOverridesConfig()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "f2e1550a0c9e53d5811175864a29536642ae3821", 0, "automergeable.txt"),
            E(100644, "4eb04c9e79e88f6640d01ff5b25ca2a60764f216", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),

            E(100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", 1, "conflicting.txt"),
            E(100644, "4e886e602529caa9ab11d71f86634bd1b6e0de10", 2, "conflicting.txt"),
            E(100644, "2bd0a343aeef7a2cf0d158478966a6e587ff3863", 3, "conflicting.txt"),

            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        MergeReucEntry[] mergeReucEntries =
        [
            R("automergeable.txt", 100644, 100644, 100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", "058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe"),
            R("removed-in-branch.txt", 100644, 100644, 0, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", "dfe3f22baa1f6fce5447901c3086bae368de6bdd", ""),
            R("removed-in-master.txt", 100644, 0, 100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", "", "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5")
        ];
        this.Repository!.Config.Set("merge.conflictstyle", "diff3");

        this.Repository!.Config.Set("core.autocrlf", false);

        this.MergeSimpleBranch(GitMergeFileFavor.Normal, GitCheckoutStrategy.ConflictStyleMerge);

        Assert.Equal(ConflictData.ConflictingMergeFile, this.ReadSandboxFile("conflicting.txt"));

        AssertIndex(this.RepoIndex, mergeIndexEntries);
        AssertReuc(this.RepoIndex, mergeReucEntries);
    }

    [Fact]
    public void CheckoutOurs()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "f2e1550a0c9e53d5811175864a29536642ae3821", 0, "automergeable.txt"),
            E(100644, "4eb04c9e79e88f6640d01ff5b25ca2a60764f216", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),

            E(100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", 1, "conflicting.txt"),
            E(100644, "4e886e602529caa9ab11d71f86634bd1b6e0de10", 2, "conflicting.txt"),
            E(100644, "2bd0a343aeef7a2cf0d158478966a6e587ff3863", 3, "conflicting.txt"),

            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        MergeReucEntry[] mergeReucEntries =
        [
            R("automergeable.txt", 100644, 100644, 100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", "058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe"),
            R("removed-in-branch.txt", 100644, 100644, 0, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", "dfe3f22baa1f6fce5447901c3086bae368de6bdd", ""),
            R("removed-in-master.txt", 100644, 0, 100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", "", "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5")
        ];

        this.MergeSimpleBranch(GitMergeFileFavor.Normal, GitCheckoutStrategy.UseOurs);

        AssertIndex(this.RepoIndex, mergeIndexEntries);
        AssertReuc(this.RepoIndex, mergeReucEntries);

        Assert.True(Path.Exists(this.SandboxFilePath("conflicting.txt")));
    }

    [Fact]
    public void FavorOurs()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "f2e1550a0c9e53d5811175864a29536642ae3821", 0, "automergeable.txt"),
            E(100644, "4eb04c9e79e88f6640d01ff5b25ca2a60764f216", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),
            E(100644, "4e886e602529caa9ab11d71f86634bd1b6e0de10", 0, "conflicting.txt"),
            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        MergeReucEntry[] mergeReucEntries =
        [
            R("automergeable.txt", 100644, 100644, 100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", "058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe"),
            R("conflicting.txt", 100644, 100644, 100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", "4e886e602529caa9ab11d71f86634bd1b6e0de10", "2bd0a343aeef7a2cf0d158478966a6e587ff3863"),
            R("removed-in-branch.txt", 100644, 100644, 0, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", "dfe3f22baa1f6fce5447901c3086bae368de6bdd", ""),
            R("removed-in-master.txt", 100644, 0, 100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", "", "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5"),
        ];

        this.MergeSimpleBranch(GitMergeFileFavor.Ours, 0);

        AssertIndex(this.RepoIndex, mergeIndexEntries);
        AssertReuc(this.RepoIndex, mergeReucEntries);
    }

    [Fact]
    public void FavorTheirs()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "f2e1550a0c9e53d5811175864a29536642ae3821", 0, "automergeable.txt"),
            E(100644, "4eb04c9e79e88f6640d01ff5b25ca2a60764f216", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),
            E(100644, "2bd0a343aeef7a2cf0d158478966a6e587ff3863", 0, "conflicting.txt"),
            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        MergeReucEntry[] mergeReucEntries =
        [
            R("automergeable.txt", 100644, 100644, 100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", "058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe"),
            R("conflicting.txt", 100644, 100644, 100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", "4e886e602529caa9ab11d71f86634bd1b6e0de10", "2bd0a343aeef7a2cf0d158478966a6e587ff3863"),
            R("removed-in-branch.txt", 100644, 100644, 0, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", "dfe3f22baa1f6fce5447901c3086bae368de6bdd", ""),
            R("removed-in-master.txt", 100644, 0, 100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", "", "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5"),
        ];

        this.MergeSimpleBranch(GitMergeFileFavor.Theirs, 0);

        AssertIndex(this.RepoIndex, mergeIndexEntries);
        AssertReuc(this.RepoIndex, mergeReucEntries);
    }

    [Fact]
    public void DirectoryFile()
    {
        var mergeOpts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "49130a28ef567af9a6a6104c38773fedfa5f9742", 2, "dir-10"),
            E(100644, "6c06dcd163587c2cc18be44857e0b71116382aeb", 3, "dir-10"),
            E(100644, "43aafd43bea779ec74317dc361f45ae3f532a505", 0, "dir-6"),
            E(100644, "a031a28ae70e33a641ce4b8a8f6317f1ab79dee4", 3, "dir-7"),
            E(100644, "5012fd565b1393bdfda1805d4ec38ce6619e1fd1", 1, "dir-7/file.txt"),
            E(100644, "a5563304ddf6caba25cb50323a2ea6f7dbfcadca", 2, "dir-7/file.txt"),
            E(100644, "e9ad6ec3e38364a3d07feda7c4197d4d845c53b5", 0, "dir-8"),
            E(100644, "3ef4d30382ca33fdeba9fda895a99e0891ba37aa", 2, "dir-9"),
            E(100644, "fc4c636d6515e9e261f9260dbcf3cc6eca97ea08", 1, "dir-9/file.txt"),
            E(100644, "76ab0e2868197ec158ddd6c78d8a0d2fd73d38f9", 3, "dir-9/file.txt"),
            E(100644, "5c2411f8075f48a6b2fdb85ebc0d371747c4df15", 0, "file-1/new"),
            E(100644, "a39a620dae5bc8b4e771cd4d251b7d080401a21e", 1, "file-2"),
            E(100644, "d963979c237d08b6ba39062ee7bf64c7d34a27f8", 2, "file-2"),
            E(100644, "5c341ead2ba6f2af98ce5ec3fe84f6b6d2899c0d", 0, "file-2/new"),
            E(100644, "9efe7723802d4305142eee177e018fee1572c4f4", 0, "file-3/new"),
            E(100644, "bacac9b3493509aa15e1730e1545fc0919d1dae0", 1, "file-4"),
            E(100644, "7663fce0130db092936b137cabd693ec234eb060", 3, "file-4"),
            E(100644, "e49f917b448d1340b31d76e54ba388268fd4c922", 0, "file-4/new"),
            E(100644, "cab2cf23998b40f1af2d9d9a756dc9e285a8df4b", 2, "file-5/new"),
            E(100644, "f5504f36e6f4eb797a56fc5bac6c6c7f32969bf2", 3, "file-5/new"),
        ];

        var repo = this.Repository!;

        repo.References.Create("HEAD", "refs/heads/df_side1", true);
        repo.Reset(repo.Objects.LookupCommit(repo.References.Lookup("HEAD").Peel(GitObjectType.Commit).Oid), GitResetType.Hard);

        var theirHead = this.Repository!.GetAnnotatedCommit(Oid("fc90237dc4891fa6c69827fc465632225e391618"));

        this.Repository!.Merge([theirHead], mergeOpts);

        AssertIndex(this.RepoIndex, mergeIndexEntries);

    }

    [Fact]
    public void Unrelated()
    {
        var mergeOpts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", 0, "automergeable.txt"),
            E(100644, "ab6c44a2e84492ad4b41bb6bac87353e9d02ac8b", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),
            E(100644, "4e886e602529caa9ab11d71f86634bd1b6e0de10", 0, "conflicting.txt"),
            E(100644, "ef58fdd8086c243bdc81f99e379acacfd21d32d6", 0, "new-in-unrelated1.txt"),
            E(100644, "948ba6e701c1edab0c2d394fb7c5538334129793", 0, "new-in-unrelated2.txt"),
            E(100644, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", 0, "removed-in-branch.txt"),
            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        var theirHead = this.Repository!.GetAnnotatedCommit(Oid("d6cf6c7741b3316826af1314042550c97ded1d50"));

        this.Repository!.Merge([theirHead], mergeOpts);

        AssertIndex(this.RepoIndex, mergeIndexEntries);
    }

    [Fact]
    public void UnrelatedWithConflicts()
    {
        var mergeOpts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", 2, "automergeable.txt"),
            E(100644, "d07ec190c306ec690bac349e87d01c4358e49bb2", 3, "automergeable.txt"),
            E(100644, "ab6c44a2e84492ad4b41bb6bac87353e9d02ac8b", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),
            E(100644, "4e886e602529caa9ab11d71f86634bd1b6e0de10", 2, "conflicting.txt"),
            E(100644, "4b253da36a0ae8bfce63aeabd8c5b58429925594", 3, "conflicting.txt"),
            E(100644, "ef58fdd8086c243bdc81f99e379acacfd21d32d6", 0, "new-in-unrelated1.txt"),
            E(100644, "948ba6e701c1edab0c2d394fb7c5538334129793", 0, "new-in-unrelated2.txt"),
            E(100644, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", 0, "removed-in-branch.txt"),
            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        var theirHead = this.Repository!.GetAnnotatedCommit(Oid("55b4e4687e7a0d9ca367016ed930f385d4022e6f"));

        this.Repository!.Merge([theirHead], mergeOpts);

        AssertIndex(this.RepoIndex, mergeIndexEntries);
    }

    [Fact]
    public void Binary()
    {

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "1c51d885170f57a0c4e8c69ff6363d91a5b51f85", 1, "binary"),
            E(100644, "23ed141a6ae1e798b2f721afedbe947c119111ba", 2, "binary"),
            E(100644, "836b8b82b26cab22eaaed8820877c76d6c8bca19", 3, "binary"),
        ];

        var repo = this.Repository!;

        repo.Reset(repo.Objects.LookupCommit(Oid("cc338e4710c9b257106b8d16d82f86458d5beaf1")), GitResetType.Hard);

        var theirHead = repo.GetAnnotatedCommit(Oid("ad01aebfdf2ac13145efafe3f9fcf798882f1730"));

        repo.Merge([theirHead]);

        AssertIndex(this.RepoIndex, mergeIndexEntries);

        this.RepoIndex.AddByPath("binary");
        Assert.True(this.RepoIndex.TryGetByPath("binary", 0, out var binaryEntry));

        Assert.Equal(Oid("23ed141a6ae1e798b2f721afedbe947c119111ba"), binaryEntry.Id);
    }
}
