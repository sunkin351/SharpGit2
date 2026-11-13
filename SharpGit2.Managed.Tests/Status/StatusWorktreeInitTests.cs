using SharpGit2.Managed.Index;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Status;

namespace SharpGit2.Managed.Tests.Status;

/// <summary>
/// Worktree initialization status tests. The repositories are made in the sandbox.
/// </summary>
public class StatusWorktreeInitTests : StatusTestBase
{
    public StatusWorktreeInitTests()
    {
        this.CreateSandbox(nameof(StatusWorktreeInitTests), null);
    }

    private GitRepository Init(string name) => GitRepository.InitRepository(this.P(name), false);

    [Fact]
    public void CannotRetrieveTheStatusOfABareRepository()
    {
        using var repo = GitRepository.Open(Fixture("testrepo.git"));

        Assert.Throws<GitBareRepositoryException>(() => repo.GetFileStatus("dummy"));
    }

    [Fact]
    public void FirstCommitInProgress()
    {
        using var repo = this.Init("getting_started");
        this.MakeFile("getting_started/testfile.txt", "content\n");

        Assert.Equal((1, GitStatusFlags.WorkTreeNew), Single(repo));

        repo.Index.AddByPath("testfile.txt");
        repo.Index.Write();

        Assert.Equal((1, GitStatusFlags.IndexNew), Single(repo));
    }

    [Fact]
    public void StatusFileWithoutIndexOrWorkdir()
    {
        string wd = this.P("wd");
        Directory.CreateDirectory(wd);

        using var repo = GitRepository.Open(Fixture("testrepo.git"));
        repo.SetWorkingDirectory(wd, false);

        var index = GitIndex.Open(this.P("empty-index"));
        Assert.Equal(0, index.EntryCount);
        repo.SetIndex(index);

        Assert.Equal(GitStatusFlags.IndexDeleted, repo.GetFileStatus("branch_file.txt"));
    }

    // Fills the index with the HEAD entries
    private static void FillIndexWithHeadEntries(GitRepository repo, GitIndex index)
    {
        var id = repo.References.NameToId("HEAD");
        var commit = (GitCommit)repo.Objects.Lookup(in id);

        index.ReadTree(commit.GetTree());
        index.Write();
    }

    [Fact]
    public void StatusFileWithCleanIndexAndEmptyWorkdir()
    {
        string wd = this.P("wd");
        Directory.CreateDirectory(wd);

        using var repo = GitRepository.Open(Fixture("testrepo.git"));
        repo.SetWorkingDirectory(wd, false);

        var index = GitIndex.Open(this.P("my-index"));
        FillIndexWithHeadEntries(repo, index);

        repo.SetIndex(index);

        Assert.Equal(GitStatusFlags.WorkTreeDeleted, repo.GetFileStatus("branch_file.txt"));
    }

    [Fact]
    public void BracketInFilename()
    {
        const string FileWithBracket = "LICENSE[1].md";
        const string FileWithoutBracket = "LICENSE1.md";

        using var repo = this.Init("with_bracket");
        this.MakeFile("with_bracket/" + FileWithBracket, "I have a bracket in my name\n");

        // The file is new to the working directory
        Assert.Equal((1, GitStatusFlags.WorkTreeNew), Single(repo));
        Assert.Equal(GitStatusFlags.WorkTreeNew, repo.GetFileStatus(FileWithBracket));

        // Ignore the file
        this.MakeFile("with_bracket/.gitignore", "*.md\n.gitignore\n");

        Assert.Equal((2, GitStatusFlags.Ignored), Single(repo));
        Assert.Equal(GitStatusFlags.Ignored, repo.GetFileStatus(FileWithBracket));

        // Don't ignore the file
        this.MakeFile("with_bracket/.gitignore", ".gitignore\n");

        Assert.Equal((2, GitStatusFlags.WorkTreeNew), Single(repo));
        Assert.Equal(GitStatusFlags.WorkTreeNew, repo.GetFileStatus(FileWithBracket));

        // Add the file to the index
        repo.Index.AddByPath(FileWithBracket);
        repo.Index.Write();

        Assert.Equal((2, GitStatusFlags.IndexNew), Single(repo));
        Assert.Equal(GitStatusFlags.IndexNew, repo.GetFileStatus(FileWithBracket));

        // Create a file without bracket
        this.MakeFile("with_bracket/" + FileWithoutBracket, "I have no bracket in my name!\n");

        Assert.Equal(GitStatusFlags.WorkTreeNew, repo.GetFileStatus(FileWithoutBracket));
        Assert.Equal(GitStatusFlags.NotFound, repo.GetFileStatus("LICENSE\\[1\\].md"));
        Assert.Equal(GitStatusFlags.IndexNew, repo.GetFileStatus(FileWithBracket));
    }

    [Fact]
    public void SpaceInFilename()
    {
        const string FileWithSpace = "LICENSE - copy.md";

        using var repo = this.Init("with_space");
        this.MakeFile("with_space/" + FileWithSpace, "I have a space in my name\n");

        // The file is new to the working directory
        Assert.Equal((1, GitStatusFlags.WorkTreeNew), Single(repo));
        Assert.Equal(GitStatusFlags.WorkTreeNew, repo.GetFileStatus(FileWithSpace));

        // Ignore the file
        this.MakeFile("with_space/.gitignore", "*.md\n.gitignore\n");

        Assert.Equal((2, GitStatusFlags.Ignored), Single(repo));
        Assert.Equal(GitStatusFlags.Ignored, repo.GetFileStatus(FileWithSpace));

        // Don't ignore the file
        this.MakeFile("with_space/.gitignore", ".gitignore\n");

        Assert.Equal((2, GitStatusFlags.WorkTreeNew), Single(repo));
        Assert.Equal(GitStatusFlags.WorkTreeNew, repo.GetFileStatus(FileWithSpace));

        // Add the file to the index
        repo.Index.AddByPath(FileWithSpace);
        repo.Index.Write();

        Assert.Equal((2, GitStatusFlags.IndexNew), Single(repo));
        Assert.Equal(GitStatusFlags.IndexNew, repo.GetFileStatus(FileWithSpace));
    }

    [Fact]
    public void DisablePathspecMatch()
    {
        using var repo = this.Init("pathspec");
        this.MakeFile("pathspec/LICENSE[1].md", "screaming bracket\n");
        this.MakeFile("pathspec/LICENSE1.md", "no bracket\n");

        var options = new GitStatusOptions
        {
            Flags = GitStatusOptionFlags.IncludeUntracked | GitStatusOptionFlags.DisablePathSpecMatch,
            Pathspec = ["LICENSE[1].md"]
        };

        Assert.Equal("LICENSE[1].md", Assert.Single(repo.GetStatus(options)).Path);

        // A pathspec matching files in the working directory must not match, because pathspecs are disabled
        options.Pathspec = ["LICENSE[1-2].md"];

        Assert.Empty(repo.GetStatus(options));
    }

    [Fact]
    public void NewStagedFileMustHandleCrlf()
    {
        using var repo = this.Init("getting_started");

        // Ensure that the repository has core.autocrlf=true
        repo.Config.Set("core.autocrlf", true);

        this.MakeFile("getting_started/testfile.txt", "content\r\n"); // Content with CRLF

        repo.Index.AddByPath("testfile.txt");
        repo.Index.Write();

        Assert.Equal(GitStatusFlags.IndexNew, repo.GetFileStatus("testfile.txt"));
    }
}

/// <summary>
/// Status of a single path. Also covers the object id of a file's contents.
/// </summary>
public class StatusSingleTests : StatusTestBase
{
    public StatusSingleTests()
    {
        this.CreateSandbox(nameof(StatusSingleTests), null);
    }

    [Theory]
    [InlineData("new_file", "new_file\n", "d4fa8600b4f37d7516bef4816ae2c64dbf029e3a")]
    [InlineData("new_empty_file", "", "e69de29bb2d1d6434b8b29ae775ad8c2e48c5391")]
    public void HashSingleFile(string fileName, string contents, string hash)
    {
        this.MakeFile(fileName, contents);

        var expected = GitObjectID.Parse(hash, GitObjectIDType.SHA1);

        Assert.Equal(expected, GitObjectDatabase.Hash(this.P(fileName), GitObjectType.Blob, GitObjectIDType.SHA1));
    }
}
