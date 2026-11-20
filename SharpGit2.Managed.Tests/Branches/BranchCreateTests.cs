using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.Branches;

/// <summary>
/// Tests creating branches.
/// </summary>
public class BranchCreateTests : SharpGit2RepositoryTestBase
{
    private const string NewBranchName = "new-branch-on-the-block";

    public BranchCreateTests()
    {
        this.CreateSandbox(nameof(BranchCreateTests), null);
    }

    private GitRepository Repo => this.Repository!;

    // Returns the known commit e90810b8df3
    private GitCommit KnownCommit() => (GitCommit)this.Repo.RevParseSingle("e90810b8df3")!.Peel(GitObjectType.Commit);

    [Fact]
    public void CanCreateALocalBranch()
    {
        this.InitSandbox("testrepo.git");
        var target = this.KnownCommit();

        var branch = this.Repo.Branches.Create(NewBranchName, target, false);

        Assert.Equal(target.ObjectID, branch.DirectTarget);
        Assert.Equal("refs/heads/" + NewBranchName, branch.ReferenceName);
        Assert.Equal(NewBranchName, branch.Name);
    }

    [Fact]
    public void CanNotCreateABranchIfItsNameCollidesWithAnExistingOne()
    {
        this.InitSandbox("testrepo.git");
        var target = this.KnownCommit();

        var e = Assert.Throws<GitBranchExistsException>(() => this.Repo.Branches.Create("br2", target, false));
        Assert.IsAssignableFrom<GitExistsException>(e.InnerException);
    }

    [Fact]
    public void CanForceCreateOverAnExistingBranch()
    {
        this.InitSandbox("testrepo.git");
        var target = this.KnownCommit();

        var branch = this.Repo.Branches.Create("br2", target, true);

        Assert.Equal(target.ObjectID, branch.DirectTarget);
        Assert.Equal("refs/heads/br2", branch.ReferenceName);
    }

    [Fact]
    public void CannotForceCreateOverCurrentBranchInNonBareRepo()
    {
        this.InitSandbox("testrepo");
        var target = this.KnownCommit();

        var branch2 = this.Repo.Branches.Lookup("master");
        Assert.Equal("refs/heads/master", branch2.ReferenceName);
        Assert.True(branch2.IsHead);
        var id = branch2.DirectTarget;

        Assert.Throws<GitReferenceException>(() => this.Repo.Branches.Create("master", target, true));

        var branch = this.Repo.Branches.Lookup("master");
        Assert.Equal("refs/heads/master", branch.ReferenceName);
        Assert.Equal(id, branch.DirectTarget);
    }

    [Fact]
    public void CanForceCreateOverCurrentBranchInBareRepo()
    {
        this.InitSandbox("testrepo.git");
        var target = this.KnownCommit();

        var branch2 = this.Repo.Branches.Lookup("master");
        Assert.Equal("refs/heads/master", branch2.ReferenceName);
        Assert.True(branch2.IsHead);

        this.Repo.Branches.Create("master", target, true);

        var branch = this.Repo.Branches.Lookup("master");
        Assert.Equal("refs/heads/master", branch.ReferenceName);
        Assert.Equal(target.ObjectID, branch.DirectTarget);
    }

    [Fact]
    public void CreatingABranchWithAnInvalidNameThrowsInvalidSpec()
    {
        this.InitSandbox("testrepo.git");
        var target = this.KnownCommit();

        Assert.Throws<GitInvalidReferenceNameException>(() => this.Repo.Branches.Create("inv@{id", target, false));
    }

    // Asserts that the branch has the expected name, and that it can be looked up as lookupAs
    private void AssertBranchMatchesName(GitCommit target, string expected, string lookupAs)
    {
        var reference = this.Repo.Branches.Lookup(lookupAs);

        Assert.Equal("refs/heads/" + expected, reference.ReferenceName);
        Assert.Equal(target.ObjectID, reference.DirectTarget);
    }

    [Fact]
    public void CanCreateBranchWithUnicode()
    {
        this.InitSandbox("testrepo.git");

        const string nfc = "Åström";
        const string nfd = "Åström";
        const string emoji = "\U0001F377";
        string[] names = [nfc, nfd, emoji];
        string?[] alt = [nfd, nfc, null];
        string[] expected = [nfc, nfd, emoji];

        bool fsDecomposeUnicode = GitPath.DoesDecomposeUnicode(this.Repo.RepositoryPath!);

        var target = this.KnownCommit();

        // core.precomposeunicode is only honored on Apple platforms
        if (GitPath.PrecomposeUnicodeSupported && this.Repo.Config.GetBoolean("core.precomposeunicode") == true)
        {
            expected[1] = nfc;
        }
        // Test decomposed names, because not all Mac filesystems decompose unicode
        else if (fsDecomposeUnicode)
        {
            expected[0] = nfd;
        }

        for (int i = 0; i < names.Length; i++)
        {
            var branch = this.Repo.Branches.Create(names[i], target, false);
            Assert.Equal(target.ObjectID, branch.DirectTarget);

            Assert.Equal(expected[i], branch.Name);
            this.AssertBranchMatchesName(target, expected[i], names[i]);

            if (fsDecomposeUnicode && alt[i] != null)
            {
                this.AssertBranchMatchesName(target, expected[i], alt[i]!);
            }

            branch.DeleteBranch();
        }
    }

    [Theory]
    [InlineData("level_one/level_two", "level_one")]
    [InlineData("a/b/c/d/e", "a/b/c/d")]
    [InlineData("ss/tt/uu/vv/ww", "ss")]
    [InlineData("xx1/xx2/xx3/xx4", "xx1/xx2/xx3/xx4/xx5/xx6")] // And one test case that is deeper.
    public void NameVsNamespace(string first, string second)
    {
        this.InitSandbox("testrepo.git");
        var target = this.KnownCommit();

        var branch = this.Repo.Branches.Create(first, target, false);
        Assert.Equal(target.ObjectID, branch.DirectTarget);
        Assert.Equal(first, branch.Name);

        branch.DeleteBranch();

        this.Repo.Branches.Create(second, target, false);
    }

    /// <summary>
    /// Creating a branch still fails when part of its namespace is in use.
    /// </summary>
    [Theory]
    [InlineData("level_one/level_two", "level_one/alternate", "level_one")]
    [InlineData("a/b/c/d/e", "a/b/c/d/alternate", "a/b/c/d")]
    [InlineData("ss/tt/uu/vv/ww", "ss/alternate", "ss")]
    public void NameVsNamespaceFail(string first, string firstAlternate, string second)
    {
        this.InitSandbox("testrepo.git");
        var target = this.KnownCommit();

        var branch = this.Repo.Branches.Create(first, target, false);
        Assert.Equal(target.ObjectID, branch.DirectTarget);
        Assert.Equal(first, branch.Name);

        branch.DeleteBranch();

        branch = this.Repo.Branches.Create(firstAlternate, target, false);
        Assert.Equal(target.ObjectID, branch.DirectTarget);
        Assert.Equal(firstAlternate, branch.Name);

        // we do not delete the alternate.
        Assert.ThrowsAny<GitException>(() => this.Repo.Branches.Create(second, target, false));
    }

    [Fact]
    public void ErrorWhenCreateBranchWithInvalidName()
    {
        this.InitSandbox("testrepo.git");
        var target = this.KnownCommit();

        Assert.Throws<GitReferenceException>(() => this.Repo.Branches.Create("HEAD", target, false));
        Assert.Throws<GitReferenceException>(() => this.Repo.Branches.Create("-dash", target, false));
    }

    // Covers the annotated overload, and the check that the commit belongs to this repository

    [Fact]
    public void CanCreateFromAnAnnotatedCommit()
    {
        this.InitSandbox("testrepo.git");
        var target = this.KnownCommit();

        var annotated = this.Repo.GetAnnotatedCommit(in target.ObjectID);
        var branch = this.Repo.Branches.Create(NewBranchName, annotated, false);

        Assert.Equal(target.ObjectID, branch.DirectTarget);
        Assert.Throws<GitBranchExistsException>(() => this.Repo.Branches.Create(NewBranchName, annotated, false));
    }

    [Fact]
    public void CommitFromAnotherRepositoryIsRejected()
    {
        this.InitSandbox("testrepo.git");

        using var other = GitRepository.Open(this.Repo.RepositoryPath!);
        var foreign = (GitCommit)other.RevParseSingle("e90810b8df3")!.Peel(GitObjectType.Commit);

        Assert.Throws<ArgumentException>(() => this.Repo.Branches.Create(NewBranchName, foreign, false));
        Assert.False(this.Repo.Branches.TryLookup(NewBranchName, out _));
    }
}
