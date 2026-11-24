using System.Text;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Tests.Config;

namespace SharpGit2.Managed.Tests.Commit;

/// <summary>
/// Tests creating commits from the staged changes, and amending them, plus the defaults, merge parents and options
/// these share.
/// </summary>
/// <remarks>
/// Part of the search path collection: some tests read the default signature, so the user's own global
/// configuration is faked away.
/// </remarks>
[Collection(SearchPathCollection.Name)]
public class CommitFromStageTests : SharpGit2RepositoryTestBase
{
    private static readonly GitSignature Author = CommitCreateTests.Signature("Edward Thomson", "ethomson@edwardthomson.com", 123456789, 60);
    private static readonly GitSignature Committer = CommitCreateTests.Signature("libgit2 user", "nobody@noreply.libgit2.org", 987654321, 90);

    private readonly FakeSearchPaths searchPaths;
    private readonly string home;

    public CommitFromStageTests()
    {
        this.CreateSandbox(nameof(CommitFromStageTests), null);

        this.home = Path.Combine(this.SandboxPath, "home");
        Directory.CreateDirectory(this.home);
        this.searchPaths = new FakeSearchPaths(this.home);

        this.InitSandbox("testrepo2");
    }

    protected override void Dispose(bool disposing)
    {
        this.searchPaths.Dispose();

        string home = Path.GetFullPath(Path.Combine(this.SandboxPath, "..", "home"));

        base.Dispose(disposing);

        if (Directory.Exists(home))
        {
            Directory.Delete(home, true);
        }
    }

    private GitRepository Repo => this.Repository!;

    private void RewriteFile(GitRepository repo, string path, string content)
    {
        File.WriteAllText(Path.Combine(repo.WorkingDirectory!, path), content);
    }

    /// <summary>
    /// The staged changes shared by the commit tests, for both a new commit and an amended one.
    /// </summary>
    private void StageChanges()
    {
        this.RewriteFile(this.Repo, "newfile.txt", "This is a new file.\n");
        this.RewriteFile(this.Repo, "newfile2.txt", "This is a new file.\n");
        this.RewriteFile(this.Repo, "README", "hello, world.\n");
        this.RewriteFile(this.Repo, "new.txt", "hi there.\n");

        this.Repo.Index.AddByPath("newfile2.txt");
        this.Repo.Index.AddByPath("README");
        this.Repo.Index.Write();
    }

    private GitObjectID HeadTreeId => this.Repo.GetHeadTree().ObjectID;

    private void SetLocal(string name, string value)
    {
        using var local = this.Repo.Config.OpenLevel(GitConfigLevel.Local);

        local.Set(name, value);
    }

    [Fact]
    public void CreateFromStageSimple()
    {
        var options = new GitCommitOptions { Author = Author, Committer = Committer };

        this.StageChanges();

        var commitId = this.Repo.Commits.CreateFromStage("This is the message.", options);

        Assert.Equal("241b5b04e847bc38dd7b4b9f49f21e55da40f3a6", commitId.ToString());
        Assert.Equal("b27210772d0633870b4f486d04ed3eb5ebbef5e7", this.HeadTreeId.ToString());
    }

    [Fact]
    public void CreateFromStageNoChanges()
    {
        var options = new GitCommitOptions { Author = Author, Committer = Committer };

        Assert.Throws<GitUnchangedException>(() => this.Repo.Commits.CreateFromStage("Message goes here.", options));

        options.AllowEmptyCommit = true;

        var commitId = this.Repo.Commits.CreateFromStage("Message goes here.", options);

        Assert.Equal("f776dc4c7fd8164b7127dc8e4f9b44421cb01b56", commitId.ToString());
        Assert.Equal("c4dc1555e4d4fa0e0c9c3fc46734c7c35b3ce90b", this.HeadTreeId.ToString());
    }

    [Fact]
    public void CreateFromStageNewRepo()
    {
        var options = new GitCommitOptions { Author = Author, Committer = Committer };

        using var newRepo = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "..", "newrepo"), false);

        this.RewriteFile(newRepo, "hello.txt", "hello, world.\n");
        this.RewriteFile(newRepo, "hi.txt", "hi there.\n");
        this.RewriteFile(newRepo, "foo.txt", "bar.\n");

        newRepo.Index.AddByPath("hello.txt");
        newRepo.Index.AddByPath("foo.txt");
        newRepo.Index.Write();

        var commitId = newRepo.Commits.CreateFromStage("Initial commit.", options);

        var commit = (GitCommit)newRepo.GetHead()!.Peel(GitObjectType.Commit);

        Assert.Equal(commitId, commit.ObjectID);
        Assert.Equal("b2fa96a4f191c76eb172437281c66aa29609dcaa", commit.TreeId.ToString());
        Assert.Empty(commit.Parents);
    }

    [Fact]
    public void CreateFromStageInAnEmptyNewRepoIsUnchanged()
    {
        // An unborn HEAD compares as an empty tree, so an empty index has nothing to commit
        using var newRepo = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "..", "emptyrepo"), false);

        Assert.Throws<GitUnchangedException>(() => newRepo.Commits.CreateFromStage("Initial commit.", new GitCommitOptions { Author = Author, Committer = Committer }));
    }

    [Fact]
    public void CreateFromTree()
    {
        var options = new GitCommitOptions { Author = Author, Committer = Committer };

        this.StageChanges();

        var treeId = this.Repo.Index.WriteTree();
        Assert.Equal("b27210772d0633870b4f486d04ed3eb5ebbef5e7", treeId.ToString());

        var commitId = this.Repo.Commits.CreateFromTree(this.Repo.Objects.LookupTree(in treeId), "This is the message.", options);

        Assert.Equal("241b5b04e847bc38dd7b4b9f49f21e55da40f3a6", commitId.ToString());
        Assert.Equal("b27210772d0633870b4f486d04ed3eb5ebbef5e7", this.HeadTreeId.ToString());
    }

    [Fact]
    public void CreateFromTreeNoChanges()
    {
        var options = new GitCommitOptions { Author = Author, Committer = Committer };

        Assert.Throws<GitUnchangedException>(() => this.Repo.Commits.CreateFromTree(this.Repo.GetHeadTree(), "msg", options));
    }

    [Fact]
    public void CreateUsesTheDefaultSignature()
    {
        this.StageChanges();

        // Nothing configured
        Assert.Throws<GitConfigNotFoundException>(() => this.Repo.Commits.CreateFromStage("msg"));

        this.SetLocal("user.name", "Default User");
        this.SetLocal("user.email", "default@example.com");

        // The given author is kept, the committer is the default one
        var commitId = this.Repo.Commits.CreateFromStage("msg", new GitCommitOptions { Author = Author });
        var commit = this.Repo.Objects.LookupCommit(in commitId);

        Assert.Equal(Author, commit.Author);
        Assert.Equal("Default User", commit.Committer.Name);
        Assert.Equal("default@example.com", commit.Committer.Email);
    }

    [Fact]
    public void CreateIncludesMergeHeads()
    {
        var head = this.Repo.GetHead()!.DirectTarget;
        var other = this.Repo.Commits.Create(Author, Committer, "other\n", this.Repo.GetHeadTree(), this.Repo.Objects.LookupCommit(in head));

        File.WriteAllText(Path.Combine(this.Repo.RepositoryPath!, "MERGE_HEAD"), other + "\n");

        var options = new GitCommitOptions { Author = Author, Committer = Committer, AllowEmptyCommit = true };
        var commitId = this.Repo.Commits.CreateFromStage("merge\n", options);

        Assert.Equal([head, other], this.Repo.Objects.LookupCommit(in commitId).Parents);
        Assert.Equal(commitId, this.Repo.GetHead()!.DirectTarget);
    }

    [Fact]
    public void CreatePassesTheOptionsThrough()
    {
        this.StageChanges();

        var options = new GitCommitOptions
        {
            Author = Author,
            Committer = Committer,
            MessageEncoding = Encoding.Latin1,
            ExtraHeaders = [new("extra", "value")],
            Signer = (_, _, builder) =>
            {
                builder.AddHeader("gpgsig", "signature\n");
                return true;
            },
        };

        var commitId = this.Repo.Commits.CreateFromStage("Café\n", options);
        var raw = this.Repo.ObjectDatabase.Read(in commitId)!.ObjectData.ToArray();

        Assert.True(raw.AsSpan().EndsWith(Encoding.Latin1.GetBytes("\nencoding iso-8859-1\nextra value\ngpgsig signature\n\nCafé\n")));
    }

    [Fact]
    public void AmendFromStageSimple()
    {
        var options = new GitCommitOptions { Committer = Committer };

        this.StageChanges();

        var commitId = this.Repo.Commits.AmendFromStage(null, options);

        Assert.Equal("63ec0b083fd14c22a68fd2b1794f26e4b396b6b3", commitId.ToString());
        Assert.Equal("b27210772d0633870b4f486d04ed3eb5ebbef5e7", this.HeadTreeId.ToString());
    }

    [Fact]
    public void AmendFromStageNewMessage()
    {
        var options = new GitCommitOptions { Committer = Committer };

        var commitId = this.Repo.Commits.AmendFromStage("New message goes here.", options);

        Assert.Equal("8b0e1cacc8380023705192466aaef8a15ddae7b3", commitId.ToString());
        Assert.Equal("c4dc1555e4d4fa0e0c9c3fc46734c7c35b3ce90b", this.HeadTreeId.ToString());
    }

    [Fact]
    public void AmendFromStageNoChanges()
    {
        var options = new GitCommitOptions { Committer = Committer };

        var commitId = this.Repo.Commits.AmendFromStage(null, options);

        Assert.Equal("da86907c6d505a92c5683bece08f23d68ac785bd", commitId.ToString());
        Assert.Equal("c4dc1555e4d4fa0e0c9c3fc46734c7c35b3ce90b", this.HeadTreeId.ToString());
    }

    [Fact]
    public void AmendFromTree()
    {
        var options = new GitCommitOptions { Committer = Committer };

        this.StageChanges();

        var treeId = this.Repo.Index.WriteTree();
        Assert.Equal("b27210772d0633870b4f486d04ed3eb5ebbef5e7", treeId.ToString());

        var commitId = this.Repo.Commits.AmendFromTree(this.Repo.Objects.LookupTree(in treeId), null, options);

        Assert.Equal("63ec0b083fd14c22a68fd2b1794f26e4b396b6b3", commitId.ToString());
        Assert.Equal("b27210772d0633870b4f486d04ed3eb5ebbef5e7", this.HeadTreeId.ToString());
    }

    [Fact]
    public void AmendKeepsTheHeadParentsAndAuthor()
    {
        var head = (GitCommit)this.Repo.GetHead()!.Peel(GitObjectType.Commit);

        var commitId = this.Repo.Commits.AmendFromStage(null, new GitCommitOptions { Committer = Committer });
        var commit = this.Repo.Objects.LookupCommit(in commitId);

        Assert.Equal(head.Parents, commit.Parents);
        Assert.Equal(head.Author, commit.Author);
        Assert.Equal(Committer, commit.Committer);
        Assert.Equal(commitId, this.Repo.GetHead()!.DirectTarget);
    }

    [Fact]
    public void AmendUsesTheDefaultCommitter()
    {
        Assert.Throws<GitConfigNotFoundException>(() => this.Repo.Commits.AmendFromStage());

        this.SetLocal("user.name", "Default User");
        this.SetLocal("user.email", "default@example.com");

        var commitId = this.Repo.Commits.AmendFromStage();

        Assert.Equal("Default User", this.Repo.Objects.LookupCommit(in commitId).Committer.Name);
    }

    [Fact]
    public void AmendOnAnUnbornHeadThrows()
    {
        using var newRepo = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "..", "unbornrepo"), false);

        Assert.Throws<GitReferenceException>(() => newRepo.Commits.AmendFromStage("msg", new GitCommitOptions { Committer = Committer }));
    }

    [Fact]
    public void TreeFromAnotherRepositoryIsRejected()
    {
        using var other = GitRepository.Open(this.Repo.RepositoryPath!);
        var otherTree = other.GetHeadTree();
        var options = new GitCommitOptions { Author = Author, Committer = Committer, AllowEmptyCommit = true };

        Assert.Throws<ArgumentException>(() => this.Repo.Commits.CreateFromTree(otherTree, "msg", options));
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.AmendFromTree(otherTree, "msg", options));
    }
}
