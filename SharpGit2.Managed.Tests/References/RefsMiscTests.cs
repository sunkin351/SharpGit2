using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed.Tests.References;

/// <summary>
/// Reference operations that must fail gracefully rather than crash.
/// </summary>
public class RefsCrashesTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public void DoubleFree()
    {
        this.InitSandbox(nameof(RefsCrashesTests), null, "testrepo.git");
        var references = this.Repository!.References;
        const string name = "refs/heads/xxx";

        var reference = references.Create(name, "refs/heads/master", false);
        Assert.NotNull(references.Lookup(name));

        reference.Delete();

        // The reference is gone from disk, so reloading it fails
        Assert.ThrowsAny<GitException>(() => references.Lookup(name));
    }

    [Fact]
    public void EmptyPackedRefs()
    {
        this.InitSandbox(nameof(RefsCrashesTests), null, "empty_bare.git");

        // a zero-length packed-refs file
        File.WriteAllBytes(Path.Combine(this.Repository!.RepositoryPath!, "packed-refs"), []);

        // Fails gracefully with GitReferenceNotFoundException
        Assert.Throws<GitReferenceNotFoundException>(() => this.Repository.References.Lookup("refs/heads/xxx"));
    }
}

/// <summary>
/// Copies of references. References are immutable, so there's no duplicate operation: two lookups of the same
/// reference stand in for a reference and its copy.
/// </summary>
public class RefsDupTests : SharpGit2RepositoryTestBase
{
    public RefsDupTests()
    {
        this.InitSandbox(nameof(RefsDupTests), null, "testrepo.git");
    }

    [Theory]
    [InlineData("refs/heads/master")]
    [InlineData("HEAD")]
    public void Duplicate(string name)
    {
        var a = this.Repository!.References.Lookup(name);
        var b = this.Repository.References.Lookup(name);

        Assert.Equal(0, a.CompareTo(b));
        Assert.Same(this.Repository, b.Repository);
    }
}

/// <summary>
/// Reference name validity (<see cref="GitReference.IsReferenceNameValid(string)"/>).
/// </summary>
public class RefsIsValidNameTests
{
    [Theory]
    [InlineData("refs/tags/0.17.0^{}")]
    [InlineData("TWO/LEVELS")]
    [InlineData("ONE.LEVEL")]
    [InlineData("HEAD/")]
    [InlineData("NO_TRAILING_UNDERSCORE_")]
    [InlineData("_NO_LEADING_UNDERSCORE")]
    [InlineData("HEAD/aa")]
    [InlineData("lower_case")]
    [InlineData("/stupid/name/master")]
    [InlineData("/")]
    [InlineData("//")]
    [InlineData("")]
    [InlineData("refs/heads/\u007f")]
    [InlineData("refs/heads/sub.lock/webmatrix")]
    [InlineData("refs//heads/master")] // an empty segment is only dropped when normalizing
    [InlineData("refs/heads/sub.LOCK/webmatrix")] // deliberate: ".lock" is matched without case (Windows file systems)
    public void CanDetectInvalidFormats(string name)
    {
        Assert.False(GitReference.IsReferenceNameValid(name));
    }

    [Theory]
    [InlineData("refs/tags/0.17.0")]
    [InlineData("refs/LEVELS")]
    [InlineData("HEAD")]
    [InlineData("ONE_LEVEL")]
    [InlineData("refs/stash")]
    [InlineData("refs/remotes/origin/bim_with_3d@11296")]
    [InlineData("refs/master{yesterday")]
    [InlineData("refs/master}yesterday")]
    [InlineData("refs/master{yesterday}")]
    public void WontChokeOnValidFormats(string name)
    {
        Assert.True(GitReference.IsReferenceNameValid(name));
    }
}

/// <summary>
/// Listing all references.
/// </summary>
public class RefsListAllTests : SharpGit2RepositoryTestBase
{
    private static void EnsureNoRefNameStartsWithAForwardSlash(string path)
    {
        using var repo = GitRepository.Open(path);
        var names = repo.References.EnumerateReferenceNames().ToList();

        Assert.NotEmpty(names);
        Assert.All(names, name => Assert.False(name.StartsWith('/'), name));
    }

    [Fact]
    public void FromRepositoryOpenedThroughWorkdirPath()
    {
        this.InitSandbox(nameof(RefsListAllTests), null, "status");

        EnsureNoRefNameStartsWithAForwardSlash(this.SandboxPath);
    }

    [Fact]
    public void FromRepositoryOpenedThroughGitdirPath()
    {
        EnsureNoRefNameStartsWithAForwardSlash(Fixture("testrepo.git"));
    }

    [Fact]
    public void FromRepositoryWithNoTrailingNewline()
    {
        using var repo = GitRepository.Open(Fixture("bad_tag.git"));

        Assert.NotEmpty(repo.References.EnumerateReferenceNames());
    }
}

/// <summary>
/// Looking up references.
/// </summary>
public class RefsLookupTests : SharpGit2RepositoryTestBase
{
    public RefsLookupTests()
    {
        this.InitSandbox(nameof(RefsLookupTests), null, "testrepo.git");
    }

    private GitRepository Repo => this.Repository!;

    [Fact]
    public void WithResolve()
    {
        var a = this.Repo.References.Lookup("HEAD").Resolve();

        var b = this.Repo.References.LookupResolved("HEAD", 5);
        Assert.NotNull(b);
        Assert.Equal(0, a.CompareTo(b));

        b = this.Repo.References.LookupResolved("HEAD_TRACKER", 5);
        Assert.NotNull(b);
        Assert.Equal(0, a.CompareTo(b));
    }

    [Fact]
    public void InvalidName()
    {
        Assert.ThrowsAny<GitException>(() => this.Repo.References.NameToId("/refs/tags/point_to_blob"));
    }

    [Fact]
    public void Oid()
    {
        Assert.Equal("1385f264afb75a56a5bec74243be9b367ba4ca08", this.Repo.References.NameToId("refs/tags/point_to_blob").ToString());
    }

    [Fact]
    public void Namespace()
    {
        // First a missing reference, then an invalid name
        Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.References.Lookup("refs/heads"));
        Assert.Throws<GitInvalidReferenceNameException>(() => this.Repo.References.Lookup("refs/heads/"));
    }

    [Fact]
    public void DwimNotFound()
    {
        var exception = Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.References.LookupByDWIM("idontexist"));
        Assert.Equal("no reference found for shorthand 'idontexist'", exception.Message);

        Assert.False(this.Repo.References.TryLookupByDwim("idontexist", out _));
    }
}

/// <summary>
/// References in a namespace (<see cref="GitRepository.SetNamespace"/>).
/// </summary>
public class RefsNamespacesTests : SharpGit2RepositoryTestBase
{
    public RefsNamespacesTests()
    {
        this.InitSandbox(nameof(RefsNamespacesTests), null, "testrepo");
    }

    [Fact]
    public void GetAndSet()
    {
        Assert.Null(this.Repository!.Namespace);

        this.Repository.SetNamespace("namespace");
        Assert.Equal("namespace", this.Repository.Namespace);

        this.Repository.SetNamespace(null);
        Assert.Null(this.Repository.Namespace);
    }

    [Fact]
    public void NamespaceDoesNotShowNormalRefs()
    {
        this.Repository!.SetNamespace("namespace");

        if (RepositoryHasRefFormat(this.Repository, "reftable"))
        {
            Assert.Throws<GitReferenceException>(() => this.Repository.References.EnumerateReferenceNames().ToList());
        }
        else
        {
            Assert.Empty(this.Repository.References.EnumerateReferenceNames());
        }
    }
}

/// <summary>
/// Pseudorefs.
/// </summary>
public class RefsPseudoRefTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public async Task LookupFetchHeadAfterFetch()
    {
        this.InitSandbox(nameof(RefsPseudoRefTests), null, "testrepo.git");

        using var dst = GitRepository.InitRepository(Path.Combine(Path.GetDirectoryName(this.SandboxPath)!, "dst.git"), true);

        using (var remote = GitRemote.CreateAnonymous(dst, new Uri(this.SandboxPath).AbsoluteUri))
        {
            await remote.FetchAsync();
        }

        var reference = dst.References.Lookup("FETCH_HEAD");

        Assert.Equal(GitReferenceType.Direct, reference.ReferenceType);
        Assert.NotNull(reference.Database);
        Assert.IsType<GitCommit>(reference.Peel(GitObjectType.Commit));
    }
}

/// <summary>
/// Shorthand names of references (<c>GitReference.GetShorthand</c>).
/// </summary>
public class RefsShorthandTests : SharpGit2RepositoryTestBase
{
    [Theory]
    [InlineData("refs/heads/master", "master")]
    [InlineData("refs/tags/test", "test")]
    [InlineData("refs/remotes/test/master", "test/master")]
    [InlineData("refs/notes/fanout", "notes/fanout")]
    public void Shorthand(string name, string expected)
    {
        this.InitSandbox(nameof(RefsShorthandTests), null, "testrepo.git");

        var reference = this.Repository!.References.Lookup(name);

        Assert.Equal(expected, GitReference.GetShorthand(reference.ReferenceName));
    }
}

/// <summary>
/// Updating references.
/// </summary>
public class RefsUpdateTests : SharpGit2RepositoryTestBase
{
    // Updating the target of a symbolic reference to an invalid name throws GitInvalidReferenceNameException
    [Fact]
    public void UpdatingTheTargetOfASymrefWithAnInvalidName()
    {
        this.InitSandbox(nameof(RefsUpdateTests), null, "testrepo.git");

        Assert.Equal(GitReferenceType.Symbolic, this.Repository!.References.Lookup("HEAD").ReferenceType);

        Assert.Throws<GitInvalidReferenceNameException>(() => this.Repository.References.Create("HEAD", "refs/heads/inv@{id", true));
    }
}
