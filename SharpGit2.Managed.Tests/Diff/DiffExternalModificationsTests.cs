using SharpGit2.Managed.Diff;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// A patch can't be made from a diff whose work tree file changed size (or went away) after the diff was made.
/// </summary>
public sealed class DiffExternalModificationsTests : SharpGit2RepositoryTestBase
{
    private readonly string readme;

    public DiffExternalModificationsTests()
    {
        this.CreateSandbox(nameof(DiffExternalModificationsTests), null);
        this.InitSandbox("testrepo2");

        this.readme = Path.Combine(this.Repository.WorkingDirectory!, "README");
    }

    private GitRepository Repo => this.Repository!;

    [Fact]
    public void FileBecomesSmaller()
    {
        // Modify the file with a large string
        File.WriteAllText(this.readme, new string('\n', 500000));

        // Get a diff
        var diff = GitDiff.IndexToWorkDir(this.Repo, this.Repo.Index);
        Assert.Equal(1, diff.Count);
        Assert.Equal(500000, diff[0].NewFile.Size);

        // Modify the file after getting the diff. The new content is shorter, so the size changes
        File.WriteAllText(this.readme, "hello");

        // Attempt to get a patch
        Assert.ThrowsAny<GitException>(() => diff.GetPatch(0));
    }

    [Fact]
    public void FileBecomesEmpty()
    {
        // Modify the file
        File.WriteAllText(this.readme, "hello");

        // Get a diff
        var diff = GitDiff.IndexToWorkDir(this.Repo, this.Repo.Index);
        Assert.Equal(1, diff.Count);
        Assert.Equal(5, diff[0].NewFile.Size);

        // Empty the file after getting the diff
        File.WriteAllText(this.readme, "");

        // Attempt to get a patch
        Assert.ThrowsAny<GitException>(() => diff.GetPatch(0));
    }

    [Fact]
    public void FileDeleted()
    {
        // Get a diff
        var diff = GitDiff.IndexToWorkDir(this.Repo, this.Repo.Index);
        Assert.Equal(0, diff.Count);

        // Delete the file
        File.Delete(this.readme);

        // Attempt to get a patch (there is no delta 0)
        Assert.ThrowsAny<Exception>(() => diff.GetPatch(0));
    }

    [Fact]
    public void EmptyFileBecomesNonEmpty()
    {
        // Empty out the file
        File.WriteAllText(this.readme, "");

        // Get a diff
        var diff = GitDiff.IndexToWorkDir(this.Repo, this.Repo.Index);
        Assert.Equal(1, diff.Count);
        Assert.Equal(0, diff[0].NewFile.Size);

        // Modify the file after getting the diff
        File.WriteAllText(this.readme, "hello");
        Assert.ThrowsAny<GitException>(() => diff.GetPatch(0));
    }
}
