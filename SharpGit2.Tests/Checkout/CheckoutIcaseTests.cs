using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Config;
using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.Checkout;

/// <summary>
/// Tests checkout with case-insensitive names. The tests only run when <c>core.ignorecase</c> is true.
/// </summary>
public class CheckoutIcaseTests : CheckoutTestBase
{
    private readonly GitObject obj;
    private readonly GitCheckoutOptions checkoutOpts = new();

    public CheckoutIcaseTests()
    {
        this.InitSandbox(nameof(CheckoutIcaseTests), null, "testrepo");

        this.obj = this.LookupReference("refs/heads/dir");
    }

    private void SkipUnlessIgnoreCase()
    {
        bool icase = this.Repo.Config.GetBoolean("core.ignorecase") == true;

        Assert.SkipUnless(icase, "The file system is case-sensitive");
    }

    // Returns the name on disk of a file, found case-insensitively
    private string? GetFileName(string path)
    {
        string directory = Path.GetDirectoryName(this.P(path))!;
        string name = Path.GetFileName(path);

        foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
        {
            if (string.Equals(Path.GetFileName(entry), name, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }

        return null;
    }

    // Asserts the name on disk of the file
    private void AssertNameIs(string expected)
    {
        string? actual = this.GetFileName(expected);

        Assert.NotNull(actual);
        Assert.EndsWith("/" + Path.GetFileName(expected), actual.Replace('\\', '/'), StringComparison.Ordinal);
    }

    // Creates a symlink, or a plain file holding the target where symlinks are not available
    private void SymlinkOrFake(string target, string path)
    {
        if (this.Repo.ConfigMapLookup(GitConfigMapItem.Symlinks) != 0)
        {
            File.CreateSymbolicLink(this.P(path), target);
        }
        else
        {
            FileSystemHelpers.CreateFakeSymlink(target, this.P(path));
        }
    }

    [Fact]
    public void RefusesToOverwriteFilesForFiles()
    {
        this.SkipUnlessIgnoreCase();

        this.checkoutOpts.Strategy = GitCheckoutStrategy.RecreateMissing;

        this.MakeFile("testrepo/BRANCH_FILE.txt", "neue file\n");

        Assert.ThrowsAny<GitException>(() => this.Repo.CheckoutTree(this.obj, this.checkoutOpts));
        this.AssertNameIs("testrepo/BRANCH_FILE.txt");
    }

    [Fact]
    public void OverwritesFilesForFilesWhenForced()
    {
        this.SkipUnlessIgnoreCase();

        this.checkoutOpts.Strategy = GitCheckoutStrategy.Force;

        this.MakeFile("testrepo/NEW.txt", "neue file\n");

        this.Repo.CheckoutTree(this.obj, this.checkoutOpts);
        this.AssertNameIs("testrepo/new.txt");
    }

    [Fact]
    public void RefusesToOverwriteLinksForFiles()
    {
        this.SkipUnlessIgnoreCase();

        this.checkoutOpts.Strategy = GitCheckoutStrategy.RecreateMissing;

        this.SymlinkOrFake("../tmp", "testrepo/BRANCH_FILE.txt");

        Assert.ThrowsAny<GitException>(() => this.Repo.CheckoutTree(this.obj, this.checkoutOpts));

        Assert.False(this.Exists("tmp"));
        this.AssertNameIs("testrepo/BRANCH_FILE.txt");
    }

    [Fact]
    public void OverwritesLinksForFilesWhenForced()
    {
        this.SkipUnlessIgnoreCase();

        this.checkoutOpts.Strategy = GitCheckoutStrategy.Force;

        this.SymlinkOrFake("../tmp", "testrepo/NEW.txt");

        this.Repo.CheckoutTree(this.obj, this.checkoutOpts);

        Assert.False(this.Exists("tmp"));
        this.AssertNameIs("testrepo/new.txt");
    }

    [Fact]
    public void OverwritesEmptyFoldersForFiles()
    {
        this.SkipUnlessIgnoreCase();

        this.checkoutOpts.Strategy = GitCheckoutStrategy.RecreateMissing;

        Directory.CreateDirectory(this.P("testrepo/NEW.txt"));

        this.Repo.CheckoutTree(this.obj, this.checkoutOpts);

        this.AssertNameIs("testrepo/new.txt");
        Assert.False(this.IsDirectory("testrepo/new.txt"));
    }

    [Fact]
    public void RefusesToOverwritePopulatedFoldersForFiles()
    {
        this.SkipUnlessIgnoreCase();

        this.checkoutOpts.Strategy = GitCheckoutStrategy.RecreateMissing;

        Directory.CreateDirectory(this.P("testrepo/BRANCH_FILE.txt"));
        this.MakeFile("testrepo/BRANCH_FILE.txt/foobar", "neue file\n");

        Assert.ThrowsAny<GitException>(() => this.Repo.CheckoutTree(this.obj, this.checkoutOpts));

        this.AssertNameIs("testrepo/BRANCH_FILE.txt");
        Assert.True(this.IsDirectory("testrepo/BRANCH_FILE.txt"));
    }

    [Fact]
    public void OverwritesFoldersForFilesWhenForced()
    {
        this.SkipUnlessIgnoreCase();

        this.checkoutOpts.Strategy = GitCheckoutStrategy.Force;

        Directory.CreateDirectory(this.P("testrepo/NEW.txt"));
        this.MakeFile("testrepo/NEW.txt/foobar", "neue file\n");

        this.Repo.CheckoutTree(this.obj, this.checkoutOpts);

        this.AssertNameIs("testrepo/new.txt");
        Assert.False(this.IsDirectory("testrepo/new.txt"));
    }

    [Fact]
    public void RefusesToOverwriteFilesForFolders()
    {
        this.SkipUnlessIgnoreCase();

        this.checkoutOpts.Strategy = GitCheckoutStrategy.RecreateMissing;

        this.MakeFile("testrepo/A", "neue file\n");

        Assert.ThrowsAny<GitException>(() => this.Repo.CheckoutTree(this.obj, this.checkoutOpts));
        this.AssertNameIs("testrepo/A");
        Assert.False(this.IsDirectory("testrepo/A"));
    }

    [Fact]
    public void OverwritesFilesForFoldersWhenForced()
    {
        this.SkipUnlessIgnoreCase();

        this.checkoutOpts.Strategy = GitCheckoutStrategy.Force;

        this.MakeFile("testrepo/A", "neue file\n");

        this.Repo.CheckoutTree(this.obj, this.checkoutOpts);
        this.AssertNameIs("testrepo/a");
        Assert.True(this.IsDirectory("testrepo/a"));
    }

    [Fact]
    public void RefusesToOverwriteLinksForFolders()
    {
        this.SkipUnlessIgnoreCase();

        this.checkoutOpts.Strategy = GitCheckoutStrategy.RecreateMissing;

        this.SymlinkOrFake("..", "testrepo/A");

        Assert.ThrowsAny<GitException>(() => this.Repo.CheckoutTree(this.obj, this.checkoutOpts));

        Assert.False(this.Exists("b.txt"));
        this.AssertNameIs("testrepo/A");
    }

    [Fact]
    public void OverwritesLinksForFoldersWhenForced()
    {
        this.SkipUnlessIgnoreCase();

        this.checkoutOpts.Strategy = GitCheckoutStrategy.Force;

        this.SymlinkOrFake("..", "testrepo/A");

        this.Repo.CheckoutTree(this.obj, this.checkoutOpts);

        Assert.False(this.Exists("b.txt"));
        this.AssertNameIs("testrepo/a");
    }

    [Fact]
    public void IgnoresUnstagedCasechange()
    {
        this.SkipUnlessIgnoreCase();

        var orig = this.Repo.GetHead()!.Peel(GitObjectType.Commit);
        this.Repo.Reset(orig, GitResetType.Hard);

        File.Move(this.P("testrepo/branch_file.txt"), this.P("testrepo/Branch_File.txt"));

        var br2 = this.LookupReference("refs/heads/br2");

        this.Repo.CheckoutTree(br2, new GitCheckoutOptions());
    }

    [Fact]
    public void ConflictsWithCasechangedSubtrees()
    {
        this.SkipUnlessIgnoreCase();

        var orig = this.Repo.GetHead()!.Peel(GitObjectType.Commit);
        this.Repo.Reset(orig, GitResetType.Hard);

        Directory.CreateDirectory(this.P("testrepo/AB/C"));
        this.MakeFile("testrepo/AB/C/3.txt", "Foobar!\n");

        var subtrees = this.LookupReference("refs/heads/subtrees");

        Assert.ThrowsAny<GitException>(() => this.Repo.CheckoutTree(subtrees, new GitCheckoutOptions()));
    }
}
