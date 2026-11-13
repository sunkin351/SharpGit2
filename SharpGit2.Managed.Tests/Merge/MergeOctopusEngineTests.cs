using System.Text;

using SharpGit2.Managed.Index;
using SharpGit2.Managed.Merge;

using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Merge;

/// <summary>
/// The octopus merge engine on its own, with the octopus merge scenarios. HEAD is <c>t</c>.
/// </summary>
public class MergeOctopusEngineTests : SharpGit2RepositoryTestBase
{
    public MergeOctopusEngineTests()
    {
        this.InitSandbox(nameof(MergeOctopusEngineTests), null, "merge-octopus");
    }

    private GitIndex Octopus(GitMergeOptions? options, params string[] theirIds)
    {
        var repo = this.Repository!;
        var ours = repo.GetAnnotatedCommitFromHead();
        var theirs = theirIds.Select(id => repo.GetAnnotatedCommit(GitObjectID.Parse(id, GitObjectIDType.SHA1))).ToArray();

        return GitMerge.MergeAnnotatedCommitsOctopus(repo, ours, theirs, options);
    }

    [Fact]
    public void Simple()
    {
        var index = this.Octopus(
            null,
            "ab409242f7ade0f4823a51fa0a87a553cafd1c14", // branch1
            "1ae815cbcbf1cc17bb338bf584de73bd9241ee84", // branch1-b
            "53a65eaa4ff1167f183e2dd91b6cde4d9d3200ce", // branch2
            "e6678029e2f92db6539e161cf43d467aff87157f"); // branch3

        AssertIndex(
            index,
            E(100644, "2c6e75856f24a210d21973441874bb1512fc5edd", 0, "1.txt"),
            E(100644, "374cd34a4752890de19d6c8a39510dbbe69406a5", 0, "added-in-branch1.txt"),
            E(100644, "527a828f16ab91bc9004269d2e3e3f30cbc8a854", 0, "added-in-branch2.txt"),
            E(100644, "dc61ca12000e7be2c4ea40398e783086428d053e", 0, "added-in-branch3.txt"),
            E(100644, "1f7391f92b6a3792204e07e99f71f643cc35e7e1", 0, "master.txt"),
            E(100644, "4b4d41231929d23b3f1de89c00b339831ebaa2b4", 0, "t.txt"),
            E(100644, "f15c1d17d1ebef8adbdb7379cc3dcf7f48fa9cb5", 0, "t1.txt"));
    }

    [Fact]
    public void Complex()
    {
        var index = this.Octopus(
            null,
            "5136b71930b78146dfbe5f4c080c54e05b1f884a", // 1
            "e2161c7b0ef124afe04c553fbd6f8e8156b947f5", // 1a
            "6d7a0948633012aa9038274538f76c968497b2ea", // 1b
            "1b7ad0f7343ff9ce03703cc40cf775b0e9cc57fe", // 2
            "a49a6a4c527b223a1bdc1ae45e1260e1d041bf12", // 2a
            "75f1c450c1196e953e1dbfab827765a19623c856", // 3
            "026a849d3c17944b00bd2de4840591df30852769", // t1
            "96e602252e180110495f303b6164a7d1158de595"); // t2

        AssertIndex(
            index,
            E(100644, "e7c1228a15149b7459531590842ff5e610e1a5c5", 0, "1.txt"),
            E(100644, "5ba15720d00755ff42ae0b7a3628c08326958ca7", 0, "1a.txt"),
            E(100644, "2481a2cc662ce05a7f0e52bd283403654a24d61c", 0, "1b.txt"),
            E(100644, "b2b120f3b488e6f80674f6b5c89aaec152485c66", 0, "2.txt"),
            E(100644, "09f4002ed8b3d379ac0f9322f9679c1006172bc3", 0, "2a.txt"),
            E(100644, "88a56d9ad6353e551de6d5025348e413b1c5d13f", 0, "3.txt"),
            E(100644, "1f7391f92b6a3792204e07e99f71f643cc35e7e1", 0, "master.txt"),
            E(100644, "4b4d41231929d23b3f1de89c00b339831ebaa2b4", 0, "t.txt"),
            E(100644, "ccfe29d825cb6476a3b1bf27d68a3edd4fd86c0b", 0, "t1.txt"),
            E(100644, "5fe609a987f5e38b5145ca136d5a0768629da47c", 0, "t2.txt"));
    }

    [Fact]
    public void FastForwardAndSkip()
    {
        var index = this.Octopus(
            null,
            "6c9e78d45edf0797f6b5af9a3e3241230c8ce65a", // ff
            "3e25ef4341e1ba0013f2fa65a9bf7298923180c5"); // skippable

        AssertIndex(
            index,
            E(100644, "2c6e75856f24a210d21973441874bb1512fc5edd", 0, "1.txt"),
            E(100644, "3852122c84437abfb91b03df90677d3f1e3dbcd6", 0, "ff.txt"),
            E(100644, "1f7391f92b6a3792204e07e99f71f643cc35e7e1", 0, "master.txt"),
            E(100644, "4b4d41231929d23b3f1de89c00b339831ebaa2b4", 0, "t.txt"),
            E(100644, "f15c1d17d1ebef8adbdb7379cc3dcf7f48fa9cb5", 0, "t1.txt"));
    }

    [Fact]
    public void FastForwardSkipAndMerge()
    {
        var index = this.Octopus(
            null,
            "6c9e78d45edf0797f6b5af9a3e3241230c8ce65a", // ff
            "3e25ef4341e1ba0013f2fa65a9bf7298923180c5", // skippable
            "5136b71930b78146dfbe5f4c080c54e05b1f884a"); // 1

        AssertIndex(
            index,
            E(100644, "e7c1228a15149b7459531590842ff5e610e1a5c5", 0, "1.txt"),
            E(100644, "67e43930989305efbe75ac598126259707078305", 0, "1b.txt"),
            E(100644, "3852122c84437abfb91b03df90677d3f1e3dbcd6", 0, "ff.txt"),
            E(100644, "1f7391f92b6a3792204e07e99f71f643cc35e7e1", 0, "master.txt"),
            E(100644, "4b4d41231929d23b3f1de89c00b339831ebaa2b4", 0, "t.txt"),
            E(100644, "f15c1d17d1ebef8adbdb7379cc3dcf7f48fa9cb5", 0, "t1.txt"));
    }

    [Fact]
    public void ConflictsFailToMerge()
    {
        Assert.Throws<GitMergeConflictException>(() => this.Octopus(
            null,
            "39e46a1032fdba5ab3876942af0b1959029c6b68", // f1
            "56c73e2c30b2a5580821456409b8624ae4442495", // f2
            "d5340b76365ef4f593a09428fcd155299b5c4523")); // f3
    }

    // Managed extras

    [Fact]
    public void AllHeadsUpToDateIsOurTree()
    {
        var repo = this.Repository!;

        var index = this.Octopus(
            null,
            repo.References.Lookup("refs/heads/unskippable").Peel(GitObjectType.Commit).Oid.ToString(),
            "3e25ef4341e1ba0013f2fa65a9bf7298923180c5"); // skippable

        var head = repo.Objects.LookupCommit(repo.References.Lookup("HEAD").Peel(GitObjectType.Commit).Oid);

        Assert.Equal(head.GetTree().Oid, index.WriteTree(repo));
        Assert.Equal(0, index.ReucEntryCount);
    }

    [Fact]
    public void ConflictsInTheLastMergeAreKept()
    {
        var index = this.Octopus(
            null,
            "39e46a1032fdba5ab3876942af0b1959029c6b68", // f1
            "56c73e2c30b2a5580821456409b8624ae4442495"); // f2

        Assert.True(index.HasConflicts());
    }

    [Fact]
    public void FailOnConflictFailsTheLastMerge()
    {
        var options = new GitMergeOptions { Flags = GitMergeFlags.FindRenames | GitMergeFlags.FailOnConflict };

        Assert.Throws<GitMergeConflictException>(() => this.Octopus(
            options,
            "39e46a1032fdba5ab3876942af0b1959029c6b68", // f1
            "56c73e2c30b2a5580821456409b8624ae4442495")); // f2
    }
}

/// <summary>
/// Octopus merges of histories built in merge-resolve (criss-cross merges, fast-forward chains).
/// </summary>
public class MergeOctopusEngineBuiltHistoryTests : SharpGit2RepositoryTestBase
{
    private long time = 1700000000;

    public MergeOctopusEngineBuiltHistoryTests()
    {
        this.InitSandbox(nameof(MergeOctopusEngineBuiltHistoryTests), null, "merge-resolve");
    }

    private GitObjectID Commit(Dictionary<string, string> files, params GitObjectID[] parents)
    {
        var repo = this.Repository!;
        var index = new GitIndex(GitObjectIDType.SHA1);

        foreach (var (path, content) in files)
        {
            index.Add(new GitIndexEntry
            {
                Id = repo.ObjectDatabase.Write(Encoding.UTF8.GetBytes(content), GitObjectType.Blob),
                Mode = (uint)GitFileMode.Blob,
                Path = path
            });
        }

        var tree = index.WriteTree(repo);
        var signature = new GitSignature("a", "a@a", DateTimeOffset.FromUnixTimeSeconds(this.time += 60));

        return repo.CreateCommitInternal(null, signature, signature, "commit", null, in tree, parents, true);
    }

    private static Dictionary<string, string> Files(params string[] paths) => paths.ToDictionary(p => p, p => p + "\n");

    /// <summary>
    /// Their head deleted <c>new1</c>, which one merge base added and ours left alone. Merging from the first merge
    /// base, depending on which one that is, brings the file back.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeletedFileFromOneMergeBaseStaysDeleted(bool newBaseFirst)
    {
        var repo = this.Repository!;

        // The order of the merge bases follows their commit times, so make each one the newer in turn
        var b = this.Commit(Files("f"));
        GitObjectID x, y;

        if (newBaseFirst)
        {
            y = this.Commit(Files("f", "new1"), b);
            x = this.Commit(Files("f", "g"), b);
        }
        else
        {
            x = this.Commit(Files("f", "g"), b);
            y = this.Commit(Files("f", "new1"), b);
        }

        // Criss-cross: both merges have x and y as parents, so x and y are both merge bases of their descendants
        var m1 = this.Commit(Files("f", "g", "new1"), x, y);
        var m2 = this.Commit(Files("f", "g", "new1"), y, x);

        var ours = this.Commit(Files("f", "g", "new1", "o"), m1);
        var deleted = this.Commit(Files("f", "g"), m2);
        var other = this.Commit(Files("f", "g", "new1", "o", "z"), ours);

        Assert.Equal(2, repo.FindMergeBases(ours, deleted).Length);

        var index = GitMerge.MergeAnnotatedCommitsOctopus(
            repo,
            GitAnnotatedCommit.FromCommit(repo.Objects.LookupCommit(in ours)),
            [repo.GetAnnotatedCommit(in deleted), repo.GetAnnotatedCommit(in other)],
            null);

        Assert.False(index.HasConflicts());
        Assert.Equal(["f", "g", "o", "z"], Enumerable.Range(0, index.EntryCount).Select(i => index[i].Path));
    }

    private GitIndex Octopus(in GitObjectID ours, params GitObjectID[] theirs)
    {
        var repo = this.Repository!;

        return GitMerge.MergeAnnotatedCommitsOctopus(
            repo,
            GitAnnotatedCommit.FromCommit(repo.Objects.LookupCommit(in ours)),
            theirs.Select(id => repo.GetAnnotatedCommit(in id)).ToArray(),
            null);
    }

    /// <summary>
    /// Each head descends from the one before it, so git fast-forwards through all of them. Merging each head after
    /// the first would record the deleted file in the resolve-undo data.
    /// </summary>
    [Fact]
    public void ChainOfHeadsFastForwards()
    {
        var ours = this.Commit(Files("f", "d"));
        var first = this.Commit(Files("f", "d", "a"), ours);
        var second = this.Commit(Files("f", "a"), first);

        var index = this.Octopus(in ours, first, second);

        Assert.Equal(this.Repository!.Objects.LookupCommit(in second).GetTree().Oid, index.WriteTree(this.Repository));
        Assert.Equal(0, index.ReucEntryCount);
    }

    /// <summary>
    /// A merged head doesn't stop the fast-forwarding, and isn't fast-forwarded to.
    /// </summary>
    [Fact]
    public void MergedHeadBeforeAFastForward()
    {
        var parent = this.Commit(Files("f", "d"));
        var ours = this.Commit(Files("f", "d", "o"), parent);
        var next = this.Commit(Files("f", "o"), ours);

        var index = this.Octopus(in ours, parent, next);

        Assert.Equal(this.Repository!.Objects.LookupCommit(in next).GetTree().Oid, index.WriteTree(this.Repository));
        Assert.Equal(0, index.ReucEntryCount);
    }

    /// <summary>
    /// After a real merge, a head that descends from ours is merged, not fast-forwarded to (which would lose the merge).
    /// </summary>
    [Fact]
    public void NoFastForwardAfterAMerge()
    {
        var ours = this.Commit(Files("f"));
        var side = this.Commit(Files("f", "s"), ours);
        var next = this.Commit(Files("f", "n"), ours);
        var later = this.Commit(Files("f", "n", "l"), next);

        // side is a fast-forward too, then next isn't (side doesn't contain it), so later must be merged
        var index = this.Octopus(in ours, side, next, later);

        Assert.Equal(["f", "l", "n", "s"], Enumerable.Range(0, index.EntryCount).Select(i => index[i].Path));
    }
}

/// <summary>
/// Octopus merges of unrelated histories, in merge-resolve.
/// </summary>
public class MergeOctopusEngineUnrelatedTests : SharpGit2RepositoryTestBase
{
    public MergeOctopusEngineUnrelatedTests()
    {
        this.InitSandbox(nameof(MergeOctopusEngineUnrelatedTests), null, "merge-resolve");
    }

    [Fact]
    public void NoMergeBaseThrows()
    {
        var repo = this.Repository!;
        var ours = repo.GetAnnotatedCommitFromHead();
        var theirs = new[] { "unrelated", "branch" }
            .Select(name => repo.GetAnnotatedCommit(repo.References.Lookup("refs/heads/" + name)))
            .ToArray();

        var ex = Assert.Throws<GitMergeException>(() => GitMerge.MergeAnnotatedCommitsOctopus(repo, ours, theirs, null));

        Assert.Equal("no merge bases in octopus merge", ex.Message);
    }
}
