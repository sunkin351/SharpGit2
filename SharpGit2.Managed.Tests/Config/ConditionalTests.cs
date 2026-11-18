namespace SharpGit2.Managed.Tests.Config;

/// <summary>
/// Tests conditional includes in the configuration.
/// </summary>
[Collection(SearchPathCollection.Name)]
public class ConditionalTests : ConfigTestBase
{
    private const string RepositoryName = "empty_standard_repo";

    public ConditionalTests()
    {
        this.InitRepo(RepositoryName);
    }

    private string GitDirectory => Path.Combine(this.SandboxPath, ".git");

    /// <summary>
    /// The directory containing the repository.
    /// </summary>
    private string SandboxParent => Path.GetDirectoryName(this.SandboxPath)!;

    private string SandboxPathWith(string suffix)
    {
        // Exactly one separator between both parts
        return this.SandboxParent.TrimEnd('/') + "/" + suffix.TrimStart('/');
    }

    private void Reopen()
    {
        this.Repository!.Dispose();
        this.Repository = GitRepository.Open(this.SandboxPath);
    }

    private void AssertConditionIncludes(string keyword, string path, bool expected)
    {
        string key = $"includeIf.{keyword}:{path}.path";

        this.Repository!.Config.Set(key, "other");

        File.WriteAllText(Path.Combine(this.GitDirectory, "other"), "[foo]\nbar=baz\n");

        this.Reopen();

        var cfg = this.Repository!.Config;

        if (expected)
        {
            Assert.Equal("baz", cfg.GetString("foo.bar"));
        }
        else
        {
            Assert.Null(cfg.GetString("foo.bar"));
        }

        Assert.True(cfg.DeleteEntry(key));
    }

    // Sets HEAD through the reference database, since with reftable HEAD is not a file
    private void SetHead(string name)
    {
        this.Repository!.References.Create("HEAD", name, true);
    }

    [Fact]
    public void GitDir()
    {
        this.AssertConditionIncludes("gitdir", "/", true);
        this.AssertConditionIncludes("gitdir", "empty_stand", false);
        this.AssertConditionIncludes("gitdir", "empty_stand/", false);
        this.AssertConditionIncludes("gitdir", "empty_stand/.git", false);
        this.AssertConditionIncludes("gitdir", "empty_stand/.git/", false);
        this.AssertConditionIncludes("gitdir", "empty_stand*/", true);
        this.AssertConditionIncludes("gitdir", "empty_stand*/.git", true);
        this.AssertConditionIncludes("gitdir", "empty_stand*/.git/", false);
        this.AssertConditionIncludes("gitdir", "empty_standard_repo", false);
        this.AssertConditionIncludes("gitdir", "empty_standard_repo/", true);
        this.AssertConditionIncludes("gitdir", "empty_standard_repo/.git", true);
        this.AssertConditionIncludes("gitdir", "empty_standard_repo/.git/", false);
        this.AssertConditionIncludes("gitdir", "./", false);
        this.AssertConditionIncludes("gitdir", "/nonexistent", false);
        this.AssertConditionIncludes("gitdir", "/empty_standard_repo", false);
        this.AssertConditionIncludes("gitdir", "~/empty_standard_repo", false);
    }

    [Fact]
    public void GitDirAbsolute()
    {
        this.AssertConditionIncludes("gitdir", this.SandboxPathWith("/"), true);
        this.AssertConditionIncludes("gitdir", this.SandboxPathWith("/*"), false);
        this.AssertConditionIncludes("gitdir", this.SandboxPathWith("/**"), true);
        this.AssertConditionIncludes("gitdir", this.SandboxPathWith("empty_standard_repo"), false);
        this.AssertConditionIncludes("gitdir", this.SandboxPathWith("empty_standard_repo/"), true);
        this.AssertConditionIncludes("gitdir", this.SandboxPathWith("Empty_Standard_Repo"), false);
        this.AssertConditionIncludes("gitdir", this.SandboxPathWith("Empty_Standard_Repo/"), false);
    }

    [Fact]
    public void GitDirIgnoreCase()
    {
        this.AssertConditionIncludes("gitdir/i", this.SandboxPathWith("empty_standard_repo/"), true);
        this.AssertConditionIncludes("gitdir/i", this.SandboxPathWith("EMPTY_STANDARD_REPO/"), true);
    }

    [Fact]
    public void InvalidConditionalFails()
    {
        this.AssertConditionIncludes("foobar", ".git", false);
    }

    [Fact]
    public void OnBranch()
    {
        this.AssertConditionIncludes("onbranch", "master", true);
        this.AssertConditionIncludes("onbranch", "m*", true);
        this.AssertConditionIncludes("onbranch", "*", true);
        this.AssertConditionIncludes("onbranch", "master/", false);
        this.AssertConditionIncludes("onbranch", "foo", false);

        this.SetHead("refs/heads/foo");

        this.AssertConditionIncludes("onbranch", "master", false);
        this.AssertConditionIncludes("onbranch", "foo", true);
        this.AssertConditionIncludes("onbranch", "f*o", true);

        this.SetHead("refs/heads/dir/ref");

        this.AssertConditionIncludes("onbranch", "dir/ref", true);
        this.AssertConditionIncludes("onbranch", "dir/", true);
        this.AssertConditionIncludes("onbranch", "dir/*", true);
        this.AssertConditionIncludes("onbranch", "dir/**", true);
        this.AssertConditionIncludes("onbranch", "**", true);
        this.AssertConditionIncludes("onbranch", "dir", false);
        this.AssertConditionIncludes("onbranch", "dir*", false);

        this.SetHead("refs/heads/dir/subdir/ref");

        this.AssertConditionIncludes("onbranch", "dir/subdir/", true);
        this.AssertConditionIncludes("onbranch", "dir/subdir/*", true);
        this.AssertConditionIncludes("onbranch", "dir/subdir/ref", true);
        this.AssertConditionIncludes("onbranch", "dir/", true);
        this.AssertConditionIncludes("onbranch", "dir/**", true);
        this.AssertConditionIncludes("onbranch", "**", true);
        this.AssertConditionIncludes("onbranch", "dir", false);
        this.AssertConditionIncludes("onbranch", "dir*", false);
        this.AssertConditionIncludes("onbranch", "dir/*", false);
    }

    [Fact]
    public void Empty()
    {
        this.Repository!.Config.Set("includeIf.path", "other");

        File.WriteAllText(Path.Combine(this.GitDirectory, "other"), "[foo]\nbar=baz\n");

        this.Reopen();

        Assert.Null(this.Repository!.Config.GetString("foo.bar"));
    }

    [Fact]
    public void UnconditionalIncludeFromRepositoryConfigIsRelativeToTheGitDirectory()
    {
        this.Repository!.Config.Set("include.path", "other");

        File.WriteAllText(Path.Combine(this.GitDirectory, "other"), "[foo]\nbar=baz\n");

        this.Reopen();

        Assert.Equal("baz", this.Repository!.Config.GetString("foo.bar"));
    }

    [Fact]
    public void OnBranchOnDetachedHeadDoesNotMatch()
    {
        // The fixture has no objects, so write past the object check
        this.Repository!.ReferenceDatabase.Write(
            GitReference.Create("HEAD", GitObjectID.Parse("a65fedf39aefe402d3bb6e24df4d4f5fe4547750"), null),
            true,
            new GitSignature("Some One", "some@one.example"),
            null);

        this.AssertConditionIncludes("onbranch", "*", false);
    }
}
