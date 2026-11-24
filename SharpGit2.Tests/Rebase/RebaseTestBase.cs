using System.Text;

using SharpGit2.Managed.Rebase;

namespace SharpGit2.Managed.Tests.Rebase;

/// <summary>
/// The shared parts of the rebase tests, on a copy of the <c>rebase</c> fixture repository.
/// </summary>
public abstract class RebaseTestBase : SharpGit2RepositoryTestBase
{
    protected RebaseTestBase(string fixture = "rebase")
    {
        this.InitSandbox(this.GetType().Name, null, fixture);
    }

    protected GitRepository Repo => this.Repository!;

    protected static GitObjectID Id(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    /// <summary>Looks up a reference and the annotated commit it refers to.</summary>
    protected GitAnnotatedCommit FromRef(string referenceName) => this.Repo.GetAnnotatedCommit(this.Repo.References.Lookup(referenceName));

    /// <summary>Looks up a commit as an annotated commit.</summary>
    protected GitAnnotatedCommit FromId(string hex) => this.Repo.GetAnnotatedCommit(Id(hex));

    /// <summary>A path in the working directory.</summary>
    protected string WorkdirPath(string name) => Path.Join(this.Repo.WorkingDirectory!, name);

    /// <summary>A path in the rebase state directory.</summary>
    protected string StatePath(string name) => Path.Join(this.Repo.RepositoryPath, "rebase-merge", name);

    /// <summary>Asserts that a file of the rebase state has the expected content.</summary>
    protected void AssertStateFile(string expected, string name) => Assert.Equal(expected, File.ReadAllText(this.StatePath(name)));

    /// <summary>Asserts that the reference points at the commit.</summary>
    protected void AssertRef(string hex, string referenceName) => Assert.Equal(Id(hex), this.Repo.References.Lookup(referenceName).DirectTarget);

    /// <summary>Gets the commit that HEAD is at, peeled.</summary>
    protected GitObjectID HeadId => this.Repo.GetHead()!.Peel(GitObjectType.Commit).ObjectID;

    /// <summary>
    /// The state files of rebasing beef (b146bd7) onto master (efad0b1), which every <c>rebase --merge master</c> of
    /// beef writes.
    /// </summary>
    protected void AssertBeefOntoMasterState(string ontoName = "master")
    {
        this.AssertStateFile("da9c51a23d02d931a486f45ad18cda05cf5d2b94\n", "cmt.1");
        this.AssertStateFile("8d1f13f93c4995760ac07d129246ac1ff64c0be9\n", "cmt.2");
        this.AssertStateFile("3069cc907e6294623e5917ef6de663928c1febfb\n", "cmt.3");
        this.AssertStateFile("588e5d2f04d49707fe4aab865e1deacaf7ef6787\n", "cmt.4");
        this.AssertStateFile("b146bd7608eac53d9bf9e1a6963543588b555c64\n", "cmt.5");
        this.AssertStateFile("5\n", "end");
        this.AssertStateFile("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00\n", "onto");
        this.AssertStateFile($"{ontoName}\n", "onto_name");
        this.AssertStateFile("b146bd7608eac53d9bf9e1a6963543588b555c64\n", "orig-head");
    }

    /// <summary>The committer of the rebased commits.</summary>
    protected static readonly GitSignature Signature = new("Rebaser", "rebaser@rebaser.rb", DateTimeOffset.FromUnixTimeSeconds(1405694510));

    /// <summary>Whether two signatures have the same name, email, time and offset.</summary>
    protected static void AssertSignature(GitSignature expected, GitSignature actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Email, actual.Email);
        Assert.Equal(expected.When.ToUnixTimeSeconds(), actual.When.ToUnixTimeSeconds());
        Assert.Equal(expected.When.Offset, actual.When.Offset);
    }

    /// <summary>The message of a commit whose message was decoded.</summary>
    protected static string MessageOf(GitCommit commit) => commit.Message is string text ? text : throw new InvalidOperationException("The message wasn't decoded.");

    /// <summary>The headers of the commit, each ending with a newline.</summary>
    protected string RawHeader(in GitObjectID id)
    {
        string raw = Encoding.UTF8.GetString(this.Repo.ObjectDatabase.Read(in id)!.ObjectData);

        return raw[..(raw.IndexOf("\n\n", StringComparison.Ordinal) + 1)];
    }

    protected GitCommit LookupCommit(in GitObjectID id) => this.Repo.Objects.LookupCommit(in id);

    /// <summary>Applies and commits every operation, returning the last commit.</summary>
    protected static GitObjectID CommitAll(GitRebase rebase)
    {
        GitObjectID commitId = default;

        while (rebase.Next(out _))
        {
            commitId = rebase.Commit(Signature);
        }

        return commitId;
    }

    protected static void AssertOperations(GitRebase rebase, params string[] ids)
    {
        Assert.Equal(ids.Select(id => new GitRebaseOperation(GitRebaseOperationType.Pick, Id(id), null)), rebase.Operations);
    }
}
