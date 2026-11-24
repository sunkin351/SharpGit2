namespace SharpGit2.Managed.Tests.RevWalk;

/// <summary>
/// Merge base tests. The fixtures are opened in place and nothing is written to them.
/// </summary>
public sealed class MergeBaseTests : IDisposable
{
    private readonly GitRepository repo = GitRepository.Open(SharpGit2BasicTests.Fixture("testrepo.git"));
    private readonly GitRepository repo2 = GitRepository.Open(SharpGit2BasicTests.Fixture("twowaymerge.git"));

    public void Dispose()
    {
        this.repo.Dispose();
        this.repo2.Dispose();
    }

    private static GitObjectID Oid(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    private static void AssertAheadBehind(GitRepository repository, GitObjectID one, GitObjectID two, int expectedAhead, int expectedBehind)
    {
        repository.GetAheadBehind(in one, in two, out int ahead, out int behind);

        Assert.Equal(expectedAhead, ahead);
        Assert.Equal(expectedBehind, behind);
    }

    [Fact]
    public void Single1()
    {
        var one = Oid("c47800c7266a2be04c571c04d5a6614691ea99bd");
        var two = Oid("9fd738e8f7967c078dceed8190330fc8648ee56a");

        Assert.True(this.repo.TryFindMergeBase(in one, in two, out var result));
        Assert.Equal(Oid("5b5b025afb0b4c913b4c338a42934a3863bf3644"), result);

        AssertAheadBehind(this.repo, one, two, 1, 2);
        AssertAheadBehind(this.repo, two, one, 2, 1);
    }

    [Fact]
    public void Single2()
    {
        var one = Oid("763d71aadf09a7951596c9746c024e7eece7c7af");
        var two = Oid("a65fedf39aefe402d3bb6e24df4d4f5fe4547750");

        Assert.True(this.repo.TryFindMergeBase(in one, in two, out var result));
        Assert.Equal(Oid("c47800c7266a2be04c571c04d5a6614691ea99bd"), result);

        AssertAheadBehind(this.repo, one, two, 1, 4);
        AssertAheadBehind(this.repo, two, one, 4, 1);
    }

    [Fact]
    public void MergedBranch()
    {
        var one = Oid("a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        var two = Oid("9fd738e8f7967c078dceed8190330fc8648ee56a");
        var expected = Oid("9fd738e8f7967c078dceed8190330fc8648ee56a");

        Assert.True(this.repo.TryFindMergeBase(in one, in two, out var result));
        Assert.Equal(expected, result);

        Assert.True(this.repo.TryFindMergeBase(in two, in one, out result));
        Assert.Equal(expected, result);

        AssertAheadBehind(this.repo, one, two, 3, 0);
        AssertAheadBehind(this.repo, two, one, 0, 3);
    }

    [Fact]
    public void TwoWayMerge()
    {
        var one = Oid("9b219343610c88a1187c996d0dc58330b55cee28");
        var two = Oid("a953a018c5b10b20c86e69fef55ebc8ad4c5a417");

        AssertAheadBehind(this.repo2, one, two, 8, 2);
        AssertAheadBehind(this.repo2, two, one, 2, 8);
    }

    // Two commits without a common ancestor have no merge base

    [Fact]
    public void NoCommonAncestorReturnsNotFound()
    {
        var one = Oid("763d71aadf09a7951596c9746c024e7eece7c7af");
        var two = Oid("e90810b8df3e80c413d903f631643c716887138d");

        Assert.False(this.repo.TryFindMergeBase(in one, in two, out var result));
        Assert.Equal(default, result);

        AssertAheadBehind(this.repo, one, two, 4, 2);
    }

    [Fact]
    public void PreferYoungestMergeBase()
    {
        var one = Oid("a4a7dce85cf63874e984719f4fdd239f5145052f");
        var two = Oid("be3563ae3f795b2b4353bcce3a527ad0a4f7f644");

        Assert.True(this.repo.TryFindMergeBase(in one, in two, out var result));
        Assert.Equal(Oid("c47800c7266a2be04c571c04d5a6614691ea99bd"), result);
    }

    [Fact]
    public void MultipleMergeBases()
    {
        var one = Oid("a4a7dce85cf63874e984719f4fdd239f5145052f");
        var two = Oid("be3563ae3f795b2b4353bcce3a527ad0a4f7f644");

        var result = this.repo.FindMergeBases(in one, in two);

        Assert.Equal(
            [Oid("c47800c7266a2be04c571c04d5a6614691ea99bd"), Oid("9fd738e8f7967c078dceed8190330fc8648ee56a")],
            result);
    }

    [Fact]
    public void MultipleMergeBasesManyCommits()
    {
        GitObjectID[] input = [Oid("a4a7dce85cf63874e984719f4fdd239f5145052f"), Oid("be3563ae3f795b2b4353bcce3a527ad0a4f7f644")];

        var result = this.repo.FindMergeBases(input);

        Assert.Equal(
            [Oid("c47800c7266a2be04c571c04d5a6614691ea99bd"), Oid("9fd738e8f7967c078dceed8190330fc8648ee56a")],
            result);
    }

    [Fact]
    public void NoOffByOneMissing()
    {
        var one = Oid("1a443023183e3f2bfbef8ac923cd81c1018a18fd");
        var two = Oid("9f13f7d0a9402c681f91dc590cf7b5470e6a77d2");

        Assert.True(this.repo.TryFindMergeBase(in one, in two, out _));
    }

    private GitObjectID[] LookupPrefixes(string[] partialOids)
    {
        var oids = new GitObjectID[partialOids.Length];

        for (int i = 0; i < partialOids.Length; ++i)
        {
            Assert.True(GitObjectID.TryParsePrefix(partialOids[i], out var oid, out ushort length, GitObjectIDType.SHA1));
            oids[i] = this.repo.Objects.LookupCommitPrefix(in oid, length).Oid;
        }

        return oids;
    }

    private void AssertMergeBaseMany(string? expectedSha, params string[] partialOids)
    {
        var oids = this.LookupPrefixes(partialOids);

        if (expectedSha == null)
        {
            Assert.False(this.repo.TryFindMergeBase(oids, out _));
        }
        else
        {
            Assert.True(this.repo.TryFindMergeBase(oids, out var oid));
            Assert.Equal(Oid(expectedSha), oid);
        }
    }

    // Many commits without a common ancestor have no merge base

    [Fact]
    public void ManyNoCommonAncestorReturnsNotFound()
    {
        this.AssertMergeBaseMany(null, "41bc8c", "e90810", "a65fed");
        this.AssertMergeBaseMany(null, "e90810", "41bc8c", "a65fed");
        this.AssertMergeBaseMany(null, "e90810", "a65fed", "41bc8c");
        this.AssertMergeBaseMany(null, "a65fed", "e90810", "41bc8c");
        this.AssertMergeBaseMany(null, "a65fed", "41bc8c", "e90810");

        this.AssertMergeBaseMany(null, "e90810", "763d71", "a65fed");
    }

    [Fact]
    public void ManyMergeBranch()
    {
        this.AssertMergeBaseMany("c47800c7266a2be04c571c04d5a6614691ea99bd", "a65fed", "763d71", "849607");

        this.AssertMergeBaseMany("c47800c7266a2be04c571c04d5a6614691ea99bd", "763d71", "e90810", "a65fed");
        this.AssertMergeBaseMany("c47800c7266a2be04c571c04d5a6614691ea99bd", "763d71", "a65fed", "e90810");

        this.AssertMergeBaseMany("c47800c7266a2be04c571c04d5a6614691ea99bd", "a65fed", "763d71", "849607");
        this.AssertMergeBaseMany("c47800c7266a2be04c571c04d5a6614691ea99bd", "a65fed", "849607", "763d71");
        this.AssertMergeBaseMany("8496071c1b46c854b31185ea97743be6a8774479", "849607", "a65fed", "763d71");

        this.AssertMergeBaseMany("5b5b025afb0b4c913b4c338a42934a3863bf3644", "5b5b02", "763d71", "a4a7dc", "a65fed", "41bc8c");
    }

    private void AssertMergeBaseOctopus(string? expectedSha, params string[] partialOids)
    {
        var oids = this.LookupPrefixes(partialOids);

        if (expectedSha == null)
        {
            Assert.False(this.repo.TryFindOctopusMergeBase(oids, out _));
        }
        else
        {
            Assert.True(this.repo.TryFindOctopusMergeBase(oids, out var oid));
            Assert.Equal(Oid(expectedSha), oid);
        }
    }

    // An octopus merge without a common ancestor has no merge base

    [Fact]
    public void OctopusNoCommonAncestorReturnsNotFound()
    {
        this.AssertMergeBaseOctopus(null, "41bc8c", "e90810", "a65fed");
        this.AssertMergeBaseOctopus(null, "e90810", "41bc8c", "a65fed");
        this.AssertMergeBaseOctopus(null, "e90810", "a65fed", "41bc8c");
        this.AssertMergeBaseOctopus(null, "a65fed", "e90810", "41bc8c");
        this.AssertMergeBaseOctopus(null, "a65fed", "41bc8c", "e90810");

        this.AssertMergeBaseOctopus(null, "e90810", "763d71", "a65fed");

        this.AssertMergeBaseOctopus(null, "763d71", "e90810", "a65fed");
        this.AssertMergeBaseOctopus(null, "763d71", "a65fed", "e90810");

        this.AssertMergeBaseOctopus(null, "5b5b02", "763d71", "a4a7dc", "a65fed", "41bc8c");
    }

    [Fact]
    public void OctopusMergeBranch()
    {
        this.AssertMergeBaseOctopus("8496071c1b46c854b31185ea97743be6a8774479", "a65fed", "763d71", "849607");

        this.AssertMergeBaseOctopus("8496071c1b46c854b31185ea97743be6a8774479", "a65fed", "763d71", "849607");
        this.AssertMergeBaseOctopus("8496071c1b46c854b31185ea97743be6a8774479", "a65fed", "849607", "763d71");
        this.AssertMergeBaseOctopus("8496071c1b46c854b31185ea97743be6a8774479", "849607", "a65fed", "763d71");
    }

    [Fact]
    public void RemoveRedundant()
    {
        using var redundant = GitRepository.Open(SharpGit2BasicTests.Fixture("redundant.git"));

        var one = Oid("d89137c93ba1ee749214ff4ce52ae9137bc833f9");
        var two = Oid("91f4b95df4a59504a9813ba66912562931d990e3");

        var result = redundant.FindMergeBases(in one, in two);

        Assert.Equal([Oid("6cb1f2352d974e1c5a776093017e8772416ac97a")], result);
    }

    // Managed extras

    [Fact]
    public void FewerThanTwoCommitsThrow()
    {
        GitObjectID[] one = [Oid("a65fedf39aefe402d3bb6e24df4d4f5fe4547750")];

        Assert.Throws<ArgumentException>(() => this.repo.TryFindMergeBase(one, out _));
        Assert.Throws<ArgumentException>(() => this.repo.FindMergeBases(one));
        Assert.Throws<ArgumentException>(() => this.repo.TryFindOctopusMergeBase(one, out _));
    }

    [Fact]
    public void FindMergeBasesWithoutCommonAncestorIsEmpty()
    {
        var one = Oid("763d71aadf09a7951596c9746c024e7eece7c7af");
        var two = Oid("e90810b8df3e80c413d903f631643c716887138d");

        Assert.Empty(this.repo.FindMergeBases(in one, in two));
        Assert.Empty(this.repo.FindMergeBases([one, two]));
    }

    [Fact]
    public void RepeatedCommitIsItsOwnMergeBase()
    {
        var one = Oid("a65fedf39aefe402d3bb6e24df4d4f5fe4547750");

        Assert.True(this.repo.TryFindMergeBase(in one, in one, out var result));
        Assert.Equal(one, result);

        AssertAheadBehind(this.repo, one, one, 0, 0);
    }
}
