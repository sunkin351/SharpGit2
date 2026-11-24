using SharpGit2.Managed.Config;
using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Tests.Config;

namespace SharpGit2.Managed.Tests.Network.Clone;

/// <summary>
/// Cloning empty repositories, with and without an unborn remote HEAD.
/// </summary>
/// <remarks>
/// Part of the search path collection: the global configuration is faked, so init.defaultBranch is known.
/// </remarks>
[Collection(SearchPathCollection.Name)]
public class CloneEmptyTests : SharpGit2RepositoryTestBase
{
    private readonly string root;
    private readonly FakeSearchPaths searchPaths;
    private GitRepository? cloned;

    public CloneEmptyTests()
    {
        this.CreateSandbox(nameof(CloneEmptyTests), null);
        this.root = this.SandboxPath;

        string home = Path.Combine(this.root, "home");
        Directory.CreateDirectory(home);
        this.searchPaths = new FakeSearchPaths(home);

        this.InitSandbox("empty_bare.git");
        RemovePlaceholders(this.Repository.RepositoryPath!, "dummy-marker.txt");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.cloned?.Dispose();
        }

        this.searchPaths.Dispose();

        base.Dispose(disposing);

        if (Directory.Exists(this.root))
        {
            Directory.Delete(this.root, true);
        }
    }

    /// <summary>
    /// Removes the placeholder file <paramref name="fileName"/> from <paramref name="directory"/>.
    /// </summary>
    private static void RemovePlaceholders(string directory, string fileName)
    {
        foreach (string file in Directory.EnumerateFiles(directory, fileName, SearchOption.AllDirectories))
        {
            File.Delete(file);
        }
    }

    private string Empty => Path.Combine(this.root, "empty");

    [Fact]
    public async Task CanCloneAnEmptyLocalRepoBarely()
    {
        const string LocalName = "refs/heads/master";
        const string ExpectedTrackedBranchName = "refs/remotes/origin/master";

        this.cloned = await GitRepository.CloneAsync(this.Repository!.RepositoryPath!, this.Empty, new GitCloneOptions { Bare = true });

        // Although the HEAD is unborn...
        Assert.False(this.cloned.References.TryLookup(LocalName, out _));

        // The name of the remote-tracking reference can still be retrieved.
        Assert.Equal(ExpectedTrackedBranchName, this.cloned.BranchUpstreamName(LocalName));

        // ...and the name of the remote...
        Assert.Equal("origin", this.cloned.BranchRemoteName(ExpectedTrackedBranchName));

        // The name can still be retrieved even when the remote HEAD is unborn.
        Assert.False(this.cloned.References.TryLookup(ExpectedTrackedBranchName, out _));
    }

    [Fact]
    public async Task RespectsInitialBranchConfig()
    {
        // Points the global configuration at an empty file in the sandbox.
        string global = Path.Combine(this.root, "home", ".gitconfig");
        File.WriteAllText(global, "");
        GitConfig.OpenOnDisk(global).Set("init.defaultbranch", "my_default_branch");

        this.cloned = await GitRepository.CloneAsync(this.Repository!.RepositoryPath!, this.Empty, new GitCloneOptions { Bare = true });

        Assert.Equal("refs/remotes/origin/my_default_branch", this.cloned.BranchUpstreamName("refs/heads/my_default_branch"));
    }

    [Fact]
    public async Task CanCloneAnEmptyLocalRepo()
    {
        this.cloned = await GitRepository.CloneAsync(this.Repository!.RepositoryPath!, this.Empty);
    }

    [Fact]
    public async Task CanCloneAnEmptyStandardRepo()
    {
        string standard = Path.Combine(this.root, "empty_standard_repo");
        FileSystemCopy(Fixture("empty_standard_repo"), standard);
        Directory.Move(Path.Combine(standard, ".gitted"), Path.Combine(standard, ".git"));
        RemovePlaceholders(Path.Combine(standard, ".git"), "dummy-marker.txt");

        this.cloned = await GitRepository.CloneAsync(standard, this.Empty);
    }
}
