using SharpGit2.Managed.Checkout;

namespace SharpGit2.Managed.Tests.Checkout;

/// <summary>
/// Tests checking out HEAD. The test for an unborn HEAD is in <see cref="CheckoutOptionsTests"/>.
/// </summary>
public class CheckoutHeadTests : CheckoutTestBase
{
    public CheckoutHeadTests()
    {
        this.InitSandbox(nameof(CheckoutHeadTests), null, "testrepo");
    }

    [Fact]
    public void WithIndexOnlyTree()
    {
        // First put everything into a known state
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };
        this.Repo.CheckoutHead(options);

        // Now stage some new files, including a new directory
        var index = this.Repo.Index;

        Directory.CreateDirectory(this.P("testrepo/newdir"));
        this.MakeFile("testrepo/newdir/newfile.txt", "new file\n");

        index.AddByPath("newdir/newfile.txt");
        index.Write();

        Assert.True(this.IsFile("testrepo/newdir/newfile.txt"));
        Assert.True(index.TryGetByPath("newdir/newfile.txt", 0, out _));

        // So the new file is staged; see if it can be removed
        options.Strategy = GitCheckoutStrategy.Force | GitCheckoutStrategy.RemoveUntracked;
        this.Repo.CheckoutHead(options);

        Assert.False(this.IsFile("testrepo/newdir/newfile.txt"));
        Assert.False(this.Repo.Index.TryGetByPath("newdir/newfile.txt", 0, out _));
    }

    [Fact]
    public void DoNotRemoveUntrackedFile()
    {
        Directory.CreateDirectory(this.P("testrepo/tracked"));
        this.MakeFile("testrepo/tracked/tracked", "tracked\n");
        this.MakeFile("testrepo/tracked/untracked", "untracked\n");

        var index = this.Repo.Index;
        index.AddByPath("tracked/tracked");
        index.Write();

        this.Repo.CheckoutHead(new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force });

        Assert.False(this.IsFile("testrepo/tracked/tracked"));
        Assert.True(this.IsFile("testrepo/tracked/untracked"));
    }

    [Fact]
    public void DoNotRemoveUntrackedFileInSubdir()
    {
        Directory.CreateDirectory(this.P("testrepo/tracked/subdir"));
        this.MakeFile("testrepo/tracked/tracked", "tracked\n");
        this.MakeFile("testrepo/tracked/subdir/tracked", "tracked\n");
        this.MakeFile("testrepo/tracked/subdir/untracked", "untracked\n");

        var index = this.Repo.Index;
        index.AddByPath("tracked/tracked");
        index.AddByPath("tracked/subdir/tracked");
        index.Write();

        this.Repo.CheckoutHead(new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force });

        Assert.False(this.IsFile("testrepo/tracked/tracked"));
        Assert.False(this.IsFile("testrepo/tracked/subdir/tracked"));
        Assert.True(this.IsFile("testrepo/tracked/subdir/untracked"));
    }

    [Fact]
    public void DoRemoveUntrackedPaths()
    {
        Directory.CreateDirectory(this.P("testrepo/tracked/subdir"));
        this.MakeFile("testrepo/tracked/tracked", "tracked\n");
        this.MakeFile("testrepo/tracked/untracked", "untracked\n");

        var index = this.Repo.Index;
        index.AddByPath("tracked/tracked");
        index.Write();

        var options = new GitCheckoutOptions
        {
            Strategy = GitCheckoutStrategy.Force | GitCheckoutStrategy.RemoveUntracked,
            Paths = ["tracked/untracked"]
        };

        this.Repo.CheckoutHead(options);

        Assert.True(this.IsFile("testrepo/tracked/tracked"));
        Assert.False(this.IsFile("testrepo/tracked/untracked"));
    }

    [Fact]
    public void DoRemoveTrackedSubdir()
    {
        Directory.CreateDirectory(this.P("testrepo/subdir/tracked"));
        this.MakeFile("testrepo/subdir/tracked-file", "tracked\n");
        this.MakeFile("testrepo/subdir/untracked-file", "untracked\n");
        this.MakeFile("testrepo/subdir/tracked/tracked1", "tracked\n");
        this.MakeFile("testrepo/subdir/tracked/tracked2", "tracked\n");

        var index = this.Repo.Index;
        index.AddByPath("subdir/tracked-file");
        index.AddByPath("subdir/tracked/tracked1");
        index.AddByPath("subdir/tracked/tracked2");
        index.Write();

        this.Repo.CheckoutHead(new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force });

        Assert.False(this.IsDirectory("testrepo/subdir/tracked"));
        Assert.False(this.IsFile("testrepo/subdir/tracked-file"));
        Assert.True(this.IsFile("testrepo/subdir/untracked-file"));
    }

    private bool IsExecutable(string path)
    {
        return (File.GetUnixFileMode(this.P(path)) & UnixFileMode.UserExecute) != 0;
    }

    [FactOnUnix]
    public void TypechangeWorkdir()
    {
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };

        this.Repo.Reset(this.RevParse("HEAD"), GitResetType.Hard);

        File.SetUnixFileMode(this.P("testrepo/new.txt"), (UnixFileMode)0x1ED); // 0755
        this.Repo.CheckoutHead(options);

        Assert.False(this.IsExecutable("testrepo/new.txt"));
    }

    [FactOnUnix]
    public void TypechangeIndexAndWorkdir()
    {
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };

        this.Repo.Reset(this.RevParse("HEAD"), GitResetType.Hard);

        File.SetUnixFileMode(this.P("testrepo/new.txt"), (UnixFileMode)0x1ED); // 0755

        var index = this.Repo.Index;
        index.AddByPath("new.txt");
        index.Write();

        this.Repo.CheckoutHead(options);

        Assert.False(this.IsExecutable("testrepo/new.txt"));
    }

    [FactOnUnix]
    public void WorkdirFilemodeIsSimplified()
    {
        this.Repo.Reset(this.RevParse("a38d028f71eaa590febb7d716b1ca32350cf70da"), GitResetType.Hard);

        File.SetUnixFileMode(this.P("testrepo/branch_file.txt"), (UnixFileMode)0x1B6); // 0666

        // Checkout should not fail with a conflict. The mode on disk differs from the base (0666 vs 0644), but git ignores
        // the mode and treats both as non-executable.
        var branch = this.RevParse("099fabac3a9ea935598528c27f866e34089c2eff");

        this.Repo.CheckoutTree(branch);
    }

    [FactOnUnix]
    public void ObeysFilemodeTrue()
    {
        // In this commit, README is executable
        this.Repo.Reset(this.RevParse("f9ed4af42472941da45a3c"), GitResetType.Hard);

        this.Repo.Config.Set("core.filemode", true);
        File.SetUnixFileMode(this.P("testrepo/README"), (UnixFileMode)0x1A4); // 0644

        // Checkout fails with a conflict: the mode is updated in the target, but the content changed in this branch
        var branch = this.RevParse("099fabac3a9ea935598528c27f866e34089c2eff");

        Assert.Throws<GitCheckoutConflictException>(() => this.Repo.CheckoutTree(branch));
    }

    [FactOnUnix]
    public void ObeysFilemodeFalse()
    {
        // In this commit, README is executable
        this.Repo.Reset(this.RevParse("f9ed4af42472941da45a3c"), GitResetType.Hard);

        this.Repo.Config.Set("core.filemode", false);
        File.SetUnixFileMode(this.P("testrepo/README"), (UnixFileMode)0x1A4); // 0644

        // Checkout succeeds: the content is updated in the target, and only the mode changed in this branch
        var branch = this.RevParse("099fabac3a9ea935598528c27f866e34089c2eff");

        this.Repo.CheckoutTree(branch);
    }
}
