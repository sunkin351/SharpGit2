using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;

namespace SharpGit2.Managed.Tests.Win32;

/// <summary>
/// A repository whose index holds names Windows reserves ("aux", "CON", "Lpt1") and no working directory files.
/// The tests run on every platform; the checkout test is Windows only.
/// </summary>
public sealed class Win32ForbiddenTests : SharpGit2RepositoryTestBase
{
    private readonly GitRepository repo;

    public Win32ForbiddenTests()
    {
        this.InitSandbox(nameof(Win32ForbiddenTests), null, "win32-forbidden");
        this.repo = this.Repository;
    }

    [Fact]
    public void CanOpenIndex()
    {
        var index = this.repo.Index;
        Assert.Equal(7, index.EntryCount);

        // Writing the unmodified index must still succeed
        index.Write();
    }

    [Fact]
    public void CanAddForbiddenFilenameWithEntry()
    {
        var index = this.repo.Index;

        index.Add(new GitIndexEntry
        {
            Path = "aux",
            Mode = (uint)GitFileMode.Blob,
            Id = GitObjectID.Parse("da623abd956bb2fd8052c708c7ed43f05d192d37", GitObjectIDType.SHA1)
        });
    }

    [Fact]
    public void CannotAddDotGitEvenWithEntry()
    {
        var index = this.repo.Index;

        Assert.ThrowsAny<GitException>(() => index.Add(new GitIndexEntry
        {
            Path = "foo/.git",
            Mode = (uint)GitFileMode.Blob,
            Id = GitObjectID.Parse("da623abd956bb2fd8052c708c7ed43f05d192d37", GitObjectIDType.SHA1)
        }));
    }

    [Fact]
    public void CannotAddForbiddenFilenameFromFileSystem()
    {
        var index = this.repo.Index;

        // The file "aux." can be created with low-level calls, but it must not be added to the index on Windows, where
        // the name is reserved (elsewhere it's an ordinary name). Windows strips the trailing dot, so the file is created
        // there with the extended-length path prefix.
        string path = Path.Combine(this.repo.WorkingDirectory!, "aux.");
        File.WriteAllText(OperatingSystem.IsWindows() ? @"\\?\" + Path.GetFullPath(path) : path, "foo\n");

        if (OperatingSystem.IsWindows())
        {
            Assert.ThrowsAny<GitException>(() => index.AddByPath("aux."));
        }
        else
        {
            index.AddByPath("aux.");
        }

        File.Delete(OperatingSystem.IsWindows() ? @"\\?\" + Path.GetFullPath(path) : path);
    }

    [Fact]
    public void CanDiffTreeToIndex()
    {
        var tree = this.repo.GetHeadTree();
        var diff = GitDiff.TreeToIndex(this.repo, tree, null);

        Assert.Equal(0, diff.Count);
    }

    [Fact]
    public void CanDiffTreeToTree()
    {
        var tree = this.repo.GetHeadTree();
        var diff = GitDiff.TreeToTree(this.repo, tree, tree);

        Assert.Equal(0, diff.Count);
    }

    [Fact]
    public void CanDiffIndexToWorkDir()
    {
        var index = this.repo.Index;
        var diff = GitDiff.IndexToWorkDir(this.repo, index);

        foreach (var delta in diff)
        {
            Assert.Equal(GitDeltaType.Deleted, delta.Status);
        }
    }

    [FactOnWin32]
    public void CheckingOutForbiddenIndexFails()
    {
        var index = this.repo.Index;

        Assert.ThrowsAny<GitException>(() => this.repo.CheckoutIndex(index, new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force }));

        var diff = GitDiff.IndexToWorkDir(this.repo, index);

        Assert.True(diff.Count > 0);

        foreach (var delta in diff)
        {
            Assert.Equal(GitDeltaType.Deleted, delta.Status);
        }
    }

    [Fact]
    public void CanQuerySubmodules()
    {
        foreach (var _ in this.repo.Submodules)
        {
        }
    }

    [Fact]
    public void CanBlameFile()
    {
        this.repo.BlameFile("aux");
    }
}
