using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Checkout;

/// <summary>
/// Tests the checkout options, and the checks made before anything is checked out: the argument checks of the tree,
/// HEAD and index checkouts.
/// </summary>
public class CheckoutOptionsTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public void DefaultsMatchNative()
    {
        // The default options are all zeros. A zero file open mode means create, truncate, and write only
        var options = new GitCheckoutOptions();

        Assert.Equal(GitCheckoutStrategy.Safe, options.Strategy);
        Assert.False(options.DisableFilters);
        Assert.Equal((UnixFileMode)0, options.DirectoryMode);
        Assert.Equal((UnixFileMode)0, options.FileMode);
        Assert.Equal(FileMode.Create, options.FileOpenMode);
        Assert.Equal(GitCheckoutNotifyFlags.None, options.NotifyFlags);
        Assert.Null(options.Notify);
        Assert.Null(options.Progress);
        Assert.Null(options.Paths);
        Assert.Null(options.Baseline);
        Assert.Null(options.TargetDirectory);
        Assert.Null(options.AncestorLabel);
        Assert.Null(options.OurLabel);
        Assert.Null(options.TheirLabel);
    }

    [Fact]
    public void FlagValuesMatchNative()
    {
        // Strategy flags and their values
        Assert.Equal(0u, (uint)GitCheckoutStrategy.Safe);
        Assert.Equal(1u << 1, (uint)GitCheckoutStrategy.Force);
        Assert.Equal(1u << 2, (uint)GitCheckoutStrategy.RecreateMissing);
        Assert.Equal(1u << 4, (uint)GitCheckoutStrategy.AllowConflicts);
        Assert.Equal(1u << 5, (uint)GitCheckoutStrategy.RemoveUntracked);
        Assert.Equal(1u << 6, (uint)GitCheckoutStrategy.RemoveIgnored);
        Assert.Equal(1u << 7, (uint)GitCheckoutStrategy.UpdateOnly);
        Assert.Equal(1u << 8, (uint)GitCheckoutStrategy.DontUpdateIndex);
        Assert.Equal(1u << 9, (uint)GitCheckoutStrategy.NoRefresh);
        Assert.Equal(1u << 10, (uint)GitCheckoutStrategy.SkipUnmerged);
        Assert.Equal(1u << 11, (uint)GitCheckoutStrategy.UseOurs);
        Assert.Equal(1u << 12, (uint)GitCheckoutStrategy.UseTheirs);
        Assert.Equal(1u << 13, (uint)GitCheckoutStrategy.DisablePathspecMatch);
        Assert.Equal(1u << 16, (uint)GitCheckoutStrategy.UpdateSubmodules);
        Assert.Equal(1u << 17, (uint)GitCheckoutStrategy.UpdateSubmodulesIfChanged);
        Assert.Equal(1u << 18, (uint)GitCheckoutStrategy.SkipLockedDirectories);
        Assert.Equal(1u << 19, (uint)GitCheckoutStrategy.DontOverwriteIgnored);
        Assert.Equal(1u << 20, (uint)GitCheckoutStrategy.ConflictStyleMerge);
        Assert.Equal(1u << 21, (uint)GitCheckoutStrategy.ConflictStyleDiff3);
        Assert.Equal(1u << 22, (uint)GitCheckoutStrategy.DontRemoveExisting);
        Assert.Equal(1u << 23, (uint)GitCheckoutStrategy.DontWriteIndex);
        Assert.Equal(1u << 24, (uint)GitCheckoutStrategy.DryRun);
        Assert.Equal(1u << 25, (uint)GitCheckoutStrategy.ConflictStyleZDiff3);
        Assert.Equal(1u << 30, (uint)GitCheckoutStrategy.None);

        Assert.Equal(0u, (uint)GitCheckoutNotifyFlags.None);
        Assert.Equal(1u << 0, (uint)GitCheckoutNotifyFlags.Conflict);
        Assert.Equal(1u << 1, (uint)GitCheckoutNotifyFlags.Dirty);
        Assert.Equal(1u << 2, (uint)GitCheckoutNotifyFlags.Updated);
        Assert.Equal(1u << 3, (uint)GitCheckoutNotifyFlags.Untracked);
        Assert.Equal(1u << 4, (uint)GitCheckoutNotifyFlags.Ignored);
        Assert.Equal(0x0FFFFu, (uint)GitCheckoutNotifyFlags.All);
    }

    [Fact]
    public void BaselineTakesATreeOrAnIndex()
    {
        this.InitSandbox(nameof(CheckoutOptionsTests), null, "testrepo");

        var tree = (GitTree)this.Repository.RevParseSingle("HEAD^{tree}")!;
        var index = new GitIndex(GitObjectIDType.SHA1);

        var options = new GitCheckoutOptions { Baseline = tree };
        Assert.Same(tree, options.Baseline?.Value);

        options.Baseline = index;
        Assert.Same(index, options.Baseline?.Value);
    }

    [Fact]
    public void CannotCheckoutANonTreeish()
    {
        this.InitSandbox(nameof(CheckoutOptionsTests), null, "testrepo");

        var blob = this.Repository.RevParseSingle("a71586c1dfe8a71c6cbf6c129f404c5642ff31bd")!;

        var e = Assert.Throws<GitException>(() => this.Repository.CheckoutTree(blob));
        Assert.Equal("provided object cannot be peeled to a tree", e.Message);
    }

    [Fact]
    public void UnbornHeadThrowsUnbornBranch()
    {
        // Checkout with an unborn HEAD: HEAD points at a branch that does not exist
        this.InitSandbox(nameof(CheckoutOptionsTests), null, "testrepo");

        this.Repository.References.Create("HEAD", "refs/heads/hide/and/seek", true);

        Assert.Throws<GitUnbornBranchException>(() => this.Repository.CheckoutHead());
        Assert.Throws<GitUnbornBranchException>(() => this.Repository.CheckoutTree(null));
    }

    [Fact]
    public void CannotCheckoutABareRepository()
    {
        this.InitSandbox(nameof(CheckoutOptionsTests), null, "testrepo.git");

        Assert.Throws<GitBareRepositoryException>(() => this.Repository.CheckoutIndex());
        Assert.Throws<GitBareRepositoryException>(() => this.Repository.CheckoutHead());
    }

    [Fact]
    public void ObjectFromAnotherRepositoryIsRejected()
    {
        // Checkout tree checks that the treeish belongs to this repository
        this.InitSandbox(nameof(CheckoutOptionsTests), null, "testrepo");

        using var other = GitRepository.Open(this.Repository.RepositoryPath!);
        var tree = other.RevParseSingle("HEAD^{tree}")!;

        var e = Assert.Throws<GitException>(() => this.Repository.CheckoutTree(tree));
        Assert.Equal("object to checkout does not match repository", e.Message);
    }

    [Fact]
    public void IndexFromAnotherRepositoryIsRejected()
    {
        // Checkout index checks that the index belongs to this repository
        this.InitSandbox(nameof(CheckoutOptionsTests), null, "testrepo");

        using var other = GitRepository.Open(this.Repository.RepositoryPath!);

        var e = Assert.Throws<GitException>(() => this.Repository.CheckoutIndex(other.Index));
        Assert.Equal("index to checkout does not match repository", e.Message);
    }

    [Fact]
    public void ConflictsInTheIndexStopASafeCheckout()
    {
        // Checkout refuses unresolved conflicts unless forced
        this.InitSandbox(nameof(CheckoutOptionsTests), null, "testrepo");

        var index = this.Repository.Index;
        var id = ((GitTree)this.Repository.RevParseSingle("HEAD^{tree}")!).GetEntryByPath("README").ObjectId;

        index.AddConflict(Entry("README", 1, id), Entry("README", 2, id), Entry("README", 3, id));
        index.Write();

        var e = Assert.Throws<GitCheckoutConflictException>(() => this.Repository.CheckoutHead());
        Assert.Equal("unresolved conflicts exist in the index", e.Message);

        // NoRefresh skips the check, and the checkout removes the conflicts
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.NoRefresh };
        Assert.True(this.Repository.CheckoutHead(options));
        Assert.False(this.Repository.Index.HasConflicts());
    }

    [Fact]
    public void UnknownConflictStyleIsAnError()
    {
        // The merge.conflictstyle config is read unless a style is given
        this.InitSandbox(nameof(CheckoutOptionsTests), null, "testrepo");

        this.Repository.Config.Set("merge.conflictstyle", "bogus");

        var e = Assert.Throws<GitException>(() => this.Repository.CheckoutHead());
        Assert.Equal("unknown style 'bogus' given for 'merge.conflictstyle'", e.Message);

        // A style in the options skips the setting
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.ConflictStyleDiff3 };
        Assert.True(this.Repository.CheckoutHead(options));
    }

    private static GitIndexEntry Entry(string path, int stage, GitObjectID id)
    {
        var entry = new GitIndexEntry { Path = path, Mode = 0x81A4, Id = id };
        entry.Stage = stage;
        return entry;
    }
}
