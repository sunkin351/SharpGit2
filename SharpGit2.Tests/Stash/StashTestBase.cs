using SharpGit2.Managed.ReferenceDB;
using SharpGit2.Managed.Status;
using SharpGit2.Managed.Tests.Config;

namespace SharpGit2.Managed.Tests.Stash;

/// <summary>
/// The shared parts of the stash tests: the setup the stash suites share. The repositories are made in the sandbox.
/// </summary>
/// <remarks>
/// Part of the search path collection, so the user's own global configuration (<c>init.defaultBranch</c>, excludes, ...)
/// is faked away.
/// </remarks>
[Collection(SearchPathCollection.Name)]
public abstract class StashTestBase : SharpGit2RepositoryTestBase
{
    /// <summary>The commit time used in these tests: Wed Dec 14 08:29:03 2011 +0100.</summary>
    protected static readonly GitSignature Signature = new(
        "nulltoken",
        "emeric.fermas@gmail.com",
        DateTimeOffset.FromUnixTimeSeconds(1323847743).ToOffset(TimeSpan.FromMinutes(60)));

    private readonly FakeSearchPaths searchPaths;

    protected StashTestBase()
    {
        this.CreateSandbox(this.GetType().Name, null);

        string home = this.P("home");
        Directory.CreateDirectory(home);
        this.searchPaths = new FakeSearchPaths(home);
    }

    protected override void Dispose(bool disposing)
    {
        this.searchPaths.Dispose();

        base.Dispose(disposing);
    }

    protected GitRepository Repo => this.Repository!;

    protected string P(string path) => Path.Combine(this.SandboxPath, path);

    /// <summary>
    /// Initializes a repository in the sandbox; the refs use the format of the test run.
    /// </summary>
    protected GitRepository Init(string name, bool bare = false) => GitRepository.InitRepository(this.P(name),
        new GitRepositoryInitOptions
        {
            Flags = GitRepositoryInitFlags.MakePath | (bare ? GitRepositoryInitFlags.Bare : 0),
            ReferenceDatabaseType = RefFormat == "reftable" ? GitReferenceDatabaseType.Reftable : GitReferenceDatabaseType.Files,
        });

    /// <summary>Writes a file (creating or replacing it), relative to the sandbox.</summary>
    protected void MakeFile(string path, string content) => File.WriteAllText(this.P(path), content);

    /// <summary>
    /// Commits the index on HEAD, with HEAD (if any) as the parent.
    /// </summary>
    protected static GitObjectID CommitFromIndex(GitRepository repo, GitSignature signature, string message)
    {
        var tree = repo.Objects.LookupTree(repo.Index.WriteTree(repo));
        var head = repo.GetHead();

        var options = new GitCommitCreateOptions { UpdateReference = Constants.GitHeadFile };

        return head == null
            ? repo.Commits.Create(signature, signature, message, tree, options)
            : repo.Commits.Create(signature, signature, message, tree, options, repo.Objects.LookupCommit(head.DirectTarget));
    }

    /// <summary>
    /// The repository named "stash" gets a commit, staged changes and unstaged changes.
    /// </summary>
    protected void SetupStash(GitRepository repo)
    {
        var index = repo.Index;

        this.MakeFile("stash/what", "hello\n");        // ce013625030ba8dba906f756967f9e9ca394464a
        this.MakeFile("stash/how", "small\n");         // ac790413e2d7a26c3767e78c57bb28716686eebc
        this.MakeFile("stash/who", "world\n");         // cc628ccd10742baea8241c5924df992b5c019f71
        this.MakeFile("stash/when", "now\n");          // b6ed15e81e2593d7bb6265eb4a991d29dc3e628b
        this.MakeFile("stash/just.ignore", "me\n");    // 78925fb1236b98b37a35e9723033e627f97aa88b

        this.MakeFile("stash/.gitignore", "*.ignore\n");

        index.AddByPath("what");
        index.AddByPath("how");
        index.AddByPath("who");
        index.AddByPath(".gitignore");

        CommitFromIndex(repo, Signature, "Initial commit");

        this.MakeFile("stash/what", "goodbye\n");                    // dd7e1c6f0fefe118f0b63d9f10908c460aa317a6
        this.MakeFile("stash/how", "not so small and\n");            // e6d64adb2c7f3eb8feb493b556cc8070dca379a3
        this.MakeFile("stash/who", "funky world\n");                 // a0400d4954659306a976567af43125a0b1aa8595
        this.MakeFile("stash/why", "would anybody use stash?\n");    // 88c2533e21f098b89c91a431d8075cbdbe422a51
        this.MakeFile("stash/where", "????\n");                      // e08f7fbb9a42a0c5367cf8b349f1f08c3d56bd72

        index.AddByPath("what");
        index.AddByPath("how");
        index.AddByPath("why");
        index.AddByPath("where");
        index.Write();

        this.MakeFile("stash/what", "see you later\n");    // bc99dc98b3eba0e9157e94769cd4d49cb49de449
        this.MakeFile("stash/where", "....\n");            // e3d6434ec12eb76af8dfa843a64ba6ab91014a0b
    }

    /// <summary>
    /// Checks the status of a path. A path that isn't found is <see cref="GitStatusFlags.NotFound"/>.
    /// </summary>
    protected static void AssertStatus(GitRepository repo, string path, GitStatusFlags expected)
    {
        Assert.Equal(expected, repo.GetFileStatus(path));
    }
}
