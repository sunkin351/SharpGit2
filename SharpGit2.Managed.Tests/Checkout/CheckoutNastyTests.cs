using SharpGit2.Managed.Checkout;

namespace SharpGit2.Managed.Tests.Checkout;

/// <summary>
/// Tests checkout of trees with paths that must not be written.
/// </summary>
public class CheckoutNastyTests : CheckoutTestBase
{
    private const string RepoName = "nasty";

    public CheckoutNastyTests()
    {
        this.InitSandbox(nameof(CheckoutNastyTests), null, RepoName);
    }

    // Checkout of a tree with a path that is allowed
    private void CheckoutPasses(string refName, string fileName)
    {
        var commit = this.LookupReference(refName);

        var options = new GitCheckoutOptions
        {
            Strategy = GitCheckoutStrategy.Force | GitCheckoutStrategy.DontUpdateIndex
        };

        this.Repo.CheckoutTree(commit, options);
        Assert.False(this.Exists(Path.Combine(RepoName, fileName)));
    }

    // Checkout of a tree with a path that must be refused
    private void CheckoutFails(string refName, string fileName)
    {
        var commit = this.LookupReference(refName);

        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };

        Assert.ThrowsAny<GitException>(() => this.Repo.CheckoutTree(commit, options));
        Assert.False(this.Exists(Path.Combine(RepoName, fileName)));
    }

    /// <summary>A tree entry named ".git" holding a blob (".git/foobar").</summary>
    [Fact]
    public void DotgitTree() => this.CheckoutFails("refs/heads/dotgit_tree", ".git/foobar");

    /// <summary>A tree entry named ".GIT" holding a blob (".GIT/foobar").</summary>
    [Fact]
    public void DotcapitalgitTree() => this.CheckoutFails("refs/heads/dotcapitalgit_tree", ".GIT/foobar");

    /// <summary>A tree entry named "." holding a blob ("./foobar").</summary>
    [Fact]
    public void DotTree() => this.CheckoutFails("refs/heads/dot_tree", "foobar");

    /// <summary>A tree named "." holding a tree named ".git", holding a blob ("./.git/foobar").</summary>
    [Fact]
    public void DotDotgitTree() => this.CheckoutFails("refs/heads/dot_dotgit_tree", ".git/foobar");

    /// <summary>A tree "foo" holding "..", holding ".git", with a blob inside ("foo/../.git/foobar").</summary>
    [Fact]
    public void DotdotDotgitTree() => this.CheckoutFails("refs/heads/dotdot_dotgit_tree", ".git/foobar");

    /// <summary>A tree "foo" holding "..", with a blob inside ("foo/../foobar").</summary>
    [Fact]
    public void DotdotTree() => this.CheckoutFails("refs/heads/dotdot_tree", "foobar");

    /// <summary>A tree with a blob at the path ".git/foobar".</summary>
    [Fact]
    public void DotgitPath() => this.CheckoutFails("refs/heads/dotgit_path", ".git/foobar");

    /// <summary>A tree with a blob at the path ".GIT/foobar".</summary>
    [Fact]
    public void DotcapitalgitPath() => this.CheckoutFails("refs/heads/dotcapitalgit_path", ".GIT/foobar");

    /// <summary>A tree with a blob at the path "./.git/foobar".</summary>
    [Fact]
    public void DotDotgitPath() => this.CheckoutFails("refs/heads/dot_dotgit_path", ".git/foobar");

    /// <summary>A tree with a blob at the path "./.GIT/foobar".</summary>
    [Fact]
    public void DotDotcapitalgitPath() => this.CheckoutFails("refs/heads/dot_dotcapitalgit_path", ".GIT/foobar");

    /// <summary>A tree with a blob at the path "foo/../.git/foobar".</summary>
    [Fact]
    public void DotdotDotgitPath() => this.CheckoutFails("refs/heads/dotdot_dotgit_path", ".git/foobar");

    /// <summary>A tree with a blob at the path "foo/../.GIT/foobar".</summary>
    [Fact]
    public void DotdotDotcapitalgitPath() => this.CheckoutFails("refs/heads/dotdot_dotcapitalgit_path", ".GIT/foobar");

    /// <summary>A tree with a blob with the rogue name "foo/.".</summary>
    [Fact]
    public void DotPath() => this.CheckoutFails("refs/heads/dot_path", "./foobar");

    /// <summary>A tree with a blob with the rogue name "foo/.".</summary>
    [Fact]
    public void DotPathTwo() => this.CheckoutFails("refs/heads/dot_path_two", "foo/.");

    /// <summary>A tree with a blob at the path "foo/../foobar".</summary>
    [Fact]
    public void DotdotPath() => this.CheckoutFails("refs/heads/dotdot_path", "foobar");

    /// <summary>A tree with an entry with a backslash ".git\foobar".</summary>
    [FactOnWin32]
    public void DotgitBackslashPath() => this.CheckoutFails("refs/heads/dotgit_backslash_path", ".git/foobar");

    /// <summary>A tree with an entry with a backslash ".GIT\foobar".</summary>
    [FactOnWin32]
    public void DotcapitalgitBackslashPath() => this.CheckoutFails("refs/heads/dotcapitalgit_backslash_path", ".GIT/foobar");

    /// <summary>A tree with an entry with a backslash ".\.GIT\foobar".</summary>
    [FactOnWin32]
    public void DotBackslashDotcapitalgitPath() => this.CheckoutFails("refs/heads/dot_backslash_dotcapitalgit_path", ".GIT/foobar");

    /// <summary>A tree with an entry ".git.", because Win32 APIs drop the trailing dot.</summary>
    [FactOnWin32]
    public void DotGitDot() => this.CheckoutFails("refs/heads/dot_git_dot", ".git/foobar");

    /// <summary>A tree with an entry "git~1", the short name that Windows typically gives ".git".</summary>
    [Fact]
    public void GitTilde1()
    {
        this.CheckoutFails("refs/heads/git_tilde1", ".git/foobar");
        this.CheckoutFails("refs/heads/git_tilde1", "git~1/foobar");
    }

    [Fact(Skip = "Windows only, on a file system with 8.3 names")]
    public void GitCustomShortname()
    {
    }

    /// <summary>
    /// A tree with an entry "git~3", which is allowed: it is neither the typical short name ("GIT~1") nor the actual
    /// short name ("GIT~2") of ".git".
    /// </summary>
    [FactOnWin32]
    public void OnlyLooksLikeAGitShortname()
    {
        File.Move(this.P("nasty/.git"), this.P("nasty/_temp"));
        File.WriteAllText(this.P("nasty/git~1"), "");
        Directory.Move(this.P("nasty/_temp"), this.P("nasty/.git"));

        var commit = this.LookupReference("refs/heads/git_tilde3");

        this.Repo.CheckoutTree(commit, new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force });
        Assert.True(this.Exists("nasty/git~3/foobar"));
    }

    /// <summary>A tree with an entry "git:", because Win32 APIs reject that as looking like a drive letter.</summary>
    [FactOnWin32]
    public void DotGitColon() => this.CheckoutFails("refs/heads/dot_git_colon", ".git/foobar");

    /// <summary>A tree with an entry "git:foo", because Win32 APIs turn that into ".git".</summary>
    [FactOnWin32]
    public void DotGitColonStuff() => this.CheckoutFails("refs/heads/dot_git_colon_stuff", ".git/foobar");

    /// <summary>
    /// A tree with an entry ".git::$INDEX_ALLOCATION", which NTFS treats as a synonym of ".git", even when mounted
    /// through SMB on macOS.
    /// </summary>
    [Fact]
    public void DotgitAlternateDataStream()
    {
        this.CheckoutFails("refs/heads/dotgit_alternate_data_stream", ".git/dummy-file");
        this.CheckoutFails("refs/heads/dotgit_alternate_data_stream", ".git::$INDEX_ALLOCATION/dummy-file");
    }

    private void CheckoutFailsHfsIgnorable()
    {
        for (int i = 1; i <= 16; i++)
        {
            this.CheckoutFails($"refs/heads/dotgit_hfs_ignorable_{i}", ".git/foobar");
        }
    }

    /// <summary>
    /// Trees with a tree ".git" followed by characters that HFS file systems "ignore", so ".git&lt;U+200C&gt;"
    /// is ".git".
    /// </summary>
    [Fact]
    public void DotGitHfsIgnorable()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        this.CheckoutFailsHfsIgnorable();
    }

    [Fact]
    public void HonorsCoreProtecthfs()
    {
        this.Repo.Config.Set("core.protectHFS", true);

        this.CheckoutFailsHfsIgnorable();
    }

    [Fact]
    public void HonorsCoreProtectntfs()
    {
        this.Repo.Config.Set("core.protectNTFS", true);

        this.CheckoutFails("refs/heads/dotgit_backslash_path", ".git/foobar");
        this.CheckoutFails("refs/heads/dotcapitalgit_backslash_path", ".GIT/foobar");
        this.CheckoutFails("refs/heads/dot_git_dot", ".git/foobar");
        this.CheckoutFails("refs/heads/git_tilde1", ".git/foobar");
    }

    [Fact]
    public void Symlink1() => this.CheckoutPasses("refs/heads/symlink1", ".git/foobar");

    [Fact]
    public void Symlink2() => this.CheckoutPasses("refs/heads/symlink2", ".git/foobar");

    [Fact]
    public void Symlink3() => this.CheckoutPasses("refs/heads/symlink3", ".git/foobar");

    [Fact]
    public void GitmodulesSymlink()
    {
        this.Repo.Config.Set("core.protectHFS", true);
        this.CheckoutFails("refs/heads/gitmodules-symlink", ".gitmodules");
        this.Repo.Config.Set("core.protectHFS", false);

        this.Repo.Config.Set("core.protectNTFS", true);
        this.CheckoutFails("refs/heads/gitmodules-symlink", ".gitmodules");
        this.Repo.Config.Set("core.protectNTFS", false);

        this.CheckoutFails("refs/heads/gitmodules-symlink", ".gitmodules");
    }
}
