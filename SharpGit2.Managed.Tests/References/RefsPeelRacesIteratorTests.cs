using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.References;

/// <summary>
/// Peeling references. The fixtures are opened in place. An invalid spec throws a <see cref="GitException"/>.
/// </summary>
public sealed class RefsPeelTests : IDisposable
{
    private readonly GitRepository repo = GitRepository.Open(SharpGit2BasicTests.Fixture("testrepo.git"));
    private readonly GitRepository peelRepo = GitRepository.Open(SharpGit2BasicTests.Fixture("peeled.git"));

    public void Dispose()
    {
        this.repo.Dispose();
        this.peelRepo.Dispose();
    }

    private static void AssertPeel(GitRepository repo, string name, GitObjectType requested, string expectedSha, GitObjectType expectedType)
    {
        var peeled = repo.References.Lookup(name).Peel(requested);

        Assert.Equal(expectedSha, peeled.ObjectID.ToString());
        Assert.True(peeled.IsObjectType(expectedType));
    }

    [Fact]
    public void CanPeelATag()
    {
        AssertPeel(this.repo, "refs/tags/test", GitObjectType.Tag, "b25fa35b38051e4ae45d4222e795f9df2e43f1d1", GitObjectType.Tag);
        AssertPeel(this.repo, "refs/tags/test", GitObjectType.Commit, "e90810b8df3e80c413d903f631643c716887138d", GitObjectType.Commit);
        AssertPeel(this.repo, "refs/tags/test", GitObjectType.Tree, "53fc32d17276939fc79ed05badaef2db09990016", GitObjectType.Tree);
        AssertPeel(this.repo, "refs/tags/point_to_blob", GitObjectType.Blob, "1385f264afb75a56a5bec74243be9b367ba4ca08", GitObjectType.Blob);
    }

    [Fact]
    public void CanPeelABranch()
    {
        AssertPeel(this.repo, "refs/heads/master", GitObjectType.Commit, "a65fedf39aefe402d3bb6e24df4d4f5fe4547750", GitObjectType.Commit);
        AssertPeel(this.repo, "refs/heads/master", GitObjectType.Tree, "944c0f6e4dfa41595e6eb3ceecdb14f50fe18162", GitObjectType.Tree);
    }

    [Fact]
    public void CanPeelASymbolicReference()
    {
        AssertPeel(this.repo, "HEAD", GitObjectType.Commit, "a65fedf39aefe402d3bb6e24df4d4f5fe4547750", GitObjectType.Commit);
        AssertPeel(this.repo, "HEAD", GitObjectType.Tree, "944c0f6e4dfa41595e6eb3ceecdb14f50fe18162", GitObjectType.Tree);
    }

    [Fact]
    public void CannotPeelIntoANonExistingTarget()
    {
        var reference = this.repo.References.Lookup("refs/tags/point_to_blob");

        Assert.ThrowsAny<GitException>(() => reference.Peel(GitObjectType.Tag));
    }

    [Fact]
    public void CanPeelIntoAnyNonTagObject()
    {
        AssertPeel(this.repo, "refs/heads/master", GitObjectType.Any, "a65fedf39aefe402d3bb6e24df4d4f5fe4547750", GitObjectType.Commit);
        AssertPeel(this.repo, "refs/tags/point_to_blob", GitObjectType.Any, "1385f264afb75a56a5bec74243be9b367ba4ca08", GitObjectType.Blob);
        AssertPeel(this.repo, "refs/tags/test", GitObjectType.Any, "e90810b8df3e80c413d903f631643c716887138d", GitObjectType.Commit);
    }

    [Fact]
    public void CanPeelFullyPeeledPackedRefs()
    {
        AssertPeel(this.peelRepo, "refs/tags/tag-inside-tags", GitObjectType.Any, "0df1a5865c8abfc09f1f2182e6a31be550e99f07", GitObjectType.Commit);
        AssertPeel(this.peelRepo, "refs/foo/tag-outside-tags", GitObjectType.Any, "0df1a5865c8abfc09f1f2182e6a31be550e99f07", GitObjectType.Commit);
    }

    [Fact]
    public void CanPeelFullyPeeledTagToTag()
    {
        AssertPeel(this.peelRepo, "refs/tags/tag-inside-tags", GitObjectType.Tag, "c2596aa0151888587ec5c0187f261e63412d9e11", GitObjectType.Tag);
        AssertPeel(this.peelRepo, "refs/foo/tag-outside-tags", GitObjectType.Tag, "c2596aa0151888587ec5c0187f261e63412d9e11", GitObjectType.Tag);
    }
}

/// <summary>
/// Races between reading and updating references. A reference that changed since it was read throws
/// <see cref="GitReferenceModifiedException"/>. Where no old value is passed (so nothing is checked), this uses a
/// forced create.
/// </summary>
public class RefsRacesTests : SharpGit2RepositoryTestBase
{
    private const string CommitId = "099fabac3a9ea935598528c27f866e34089c2eff";
    private const string RefName = "refs/heads/master";
    private const string OtherRefName = "refs/heads/foo";
    private const string OtherCommitId = "a65fedf39aefe402d3bb6e24df4d4f5fe4547750";

    private static readonly GitObjectID Id = GitObjectID.Parse(CommitId, GitObjectIDType.SHA1);
    private static readonly GitObjectID OtherId = GitObjectID.Parse(OtherCommitId, GitObjectIDType.SHA1);

    public RefsRacesTests()
    {
        this.InitSandbox(nameof(RefsRacesTests), null, "testrepo");
    }

    private GitRepository.ReferenceCollection References => this.Repository!.References;

    [Fact]
    public void CreateMatchingZeroOld()
    {
        var zero = new GitObjectID(GitObjectIDType.SHA1);

        Assert.ThrowsAny<GitReferenceException>(() => this.References.CreateMatching(RefName, in Id, true, in zero));

        this.References.CreateMatching(OtherRefName, in Id, true, in zero);

        Assert.ThrowsAny<GitReferenceException>(() => this.References.CreateMatching(OtherRefName, in Id, true, in zero));
    }

    [Fact]
    public void CreateMatching()
    {
        Assert.Throws<GitReferenceModifiedException>(() => this.References.CreateMatching(RefName, in OtherId, true, in OtherId));

        var reference = this.References.Lookup(RefName);
        this.References.CreateMatching(RefName, in OtherId, true, in Id);

        Assert.Throws<GitReferenceModifiedException>(() => reference.SetTarget(in OtherId));
    }

    [Fact]
    public void SymbolicCreateMatching()
    {
        Assert.Throws<GitReferenceModifiedException>(() => this.References.CreateMatching("HEAD", OtherRefName, true, OtherRefName));

        var reference = this.References.Lookup("HEAD");
        this.References.Create("HEAD", OtherRefName, true, RefName);

        Assert.Throws<GitReferenceModifiedException>(() => reference.SetTarget(OtherRefName));
    }

    [Fact]
    public void Delete()
    {
        // a value that matches can be deleted
        this.References.Lookup(RefName).Delete();

        // a symbolic value that doesn't match can't
        var reference = this.References.Lookup("refs/symref");
        this.References.Create("refs/symref", OtherRefName, true, RefName);
        Assert.Throws<GitReferenceModifiedException>(() => reference.Delete());

        this.References.Create(RefName, in Id, true);

        // an oid value that doesn't match can't either
        reference = this.References.Lookup(RefName);
        this.References.CreateMatching(RefName, in OtherId, true, in Id);
        Assert.Throws<GitReferenceModifiedException>(() => reference.Delete());
    }

    [Fact]
    public void SwitchOidToSymbolic()
    {
        // removing a direct ref while it's symbolic fails
        var reference = this.References.Lookup(RefName);
        this.References.Create(RefName, OtherRefName, true);
        Assert.Throws<GitReferenceModifiedException>(() => reference.Delete());

        this.References.Create(RefName, in Id, true);

        // updating a direct ref while it's symbolic fails
        reference = this.References.Lookup(RefName);
        this.References.Create(RefName, OtherRefName, true);
        Assert.Throws<GitReferenceModifiedException>(() => reference.SetTarget(in OtherId));
    }

    [Fact]
    public void SwitchSymbolicToOid()
    {
        // removing a symbolic ref while it's direct fails
        var reference = this.References.Lookup("refs/symref");
        this.References.Create("refs/symref", in Id, true);
        Assert.Throws<GitReferenceModifiedException>(() => reference.Delete());

        this.References.Create("refs/symref", RefName, true);

        // updating a symbolic ref while it's direct fails
        reference = this.References.Lookup("refs/symref");
        this.References.Create("refs/symref", in Id, true);
        Assert.Throws<GitReferenceModifiedException>(() => reference.SetTarget(OtherRefName));
    }
}

/// <summary>
/// Iterating references. The iterator and the foreach variants are
/// <see cref="GitRepository.ReferenceCollection.EnumerateReferences()"/> and
/// <see cref="GitRepository.ReferenceCollection.EnumerateReferenceNames()"/>; an enumerable has nothing to cancel, so
/// there are no cancellation tests.
/// </summary>
public class RefsIteratorTests : SharpGit2RepositoryTestBase
{
    private static readonly string[] RefNames =
    [
        "refs/blobs/annotated_tag_to_blob",
        "refs/heads/br2",
        "refs/heads/cannot-fetch",
        "refs/heads/chomped",
        "refs/heads/haacked",
        "refs/heads/master",
        "refs/heads/not-good",
        "refs/heads/packed",
        "refs/heads/packed-test",
        "refs/heads/subtrees",
        "refs/heads/test",
        "refs/heads/track-local",
        "refs/heads/trailing",
        "refs/heads/with-empty-log",
        "refs/notes/fanout",
        "refs/remotes/test/master",
        "refs/tags/annotated_tag_to_blob",
        "refs/tags/e90810b",
        "refs/tags/hard_tag",
        "refs/tags/point_to_blob",
        "refs/tags/taggerless",
        "refs/tags/test",
        "refs/tags/wrapped_tag",
    ];

    private static readonly string[] RefNamesWithSymlink =
    [
        .. RefNames.Where(n => string.CompareOrdinal(n, "refs/heads/link") < 0),
        "refs/heads/link/a",
        "refs/heads/link/b",
        "refs/heads/link/c",
        "refs/heads/link/d",
        .. RefNames.Where(n => string.CompareOrdinal(n, "refs/heads/link") > 0),
    ];

    private void InitTestRepo() => this.InitSandbox(nameof(RefsIteratorTests), null, "testrepo.git");

    private static string[] Sorted(IEnumerable<string> names) => [.. names.Order(StringComparer.Ordinal)];

    [Fact]
    public void List()
    {
        this.InitTestRepo();

        Assert.Equal(RefNames, Sorted(this.Repository!.References.EnumerateReferences().Select(r => r.ReferenceName)));
    }

    [Fact(Skip = "A repository without a git directory (git_repository_wrap_odb) can't open its reference database; in-memory repositories are planned (F7)")]
    public void Empty()
    {
        using var empty = GitRepository.WrapObjectDatabase(new GitObjectDatabase(GitObjectIDType.SHA1));

        Assert.Empty(empty.References.EnumerateReferences());
    }

    [FactOnUnix]
    public void ForeachThroughSymlink()
    {
        this.InitTestRepo();

        if (!RepositoryHasRefFormat(this.Repository!, "files"))
        {
            Assert.Skip("Only the files backend reads references from folders");
        }

        string outside = Path.Combine(Path.GetDirectoryName(this.SandboxPath)!, "refs");
        Directory.CreateDirectory(outside);

        foreach (string name in (string[])["a", "b", "c", "d"])
        {
            File.WriteAllText(Path.Combine(outside, name), "1234567890123456789012345678901234567890");
        }

        File.CreateSymbolicLink(Path.Combine(this.SandboxPath, "refs/heads/link"), "../../../refs");

        Assert.Equal(RefNamesWithSymlink, Sorted(this.Repository!.References.EnumerateReferences().Select(r => r.ReferenceName)));
    }

    [Fact]
    public void ForeachName()
    {
        this.InitTestRepo();

        Assert.Equal(RefNames, Sorted(this.Repository!.References.EnumerateReferenceNames()));
    }

    [Fact]
    public void ConcurrentDelete()
    {
        this.InitSandbox(nameof(RefsIteratorTests), null, "testrepo");
        var references = this.Repository!.References;

        int fullCount = references.EnumerateReferenceNames().Count();

        int concurrentCount = 0;

        foreach (string name in references.EnumerateReferenceNames())
        {
            references.Remove(name);
            concurrentCount++;
        }

        Assert.Equal(fullCount, concurrentCount);
    }
}
