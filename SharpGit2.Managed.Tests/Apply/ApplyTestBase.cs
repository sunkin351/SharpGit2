using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;

namespace SharpGit2.Managed.Tests.Apply;

/// <summary>
/// The setup of the apply tests on the "merge-recursive" sandbox: optionally a hard reset to commit 539bd011, and the
/// file helpers.
/// </summary>
public abstract class ApplyTestBase : SharpGit2RepositoryTestBase
{
    protected const string CommitA = "539bd011c4822c560c1d17cab095006b7a10f707";
    protected const string CommitB = "7c7bf85e978f1d18c0566f702d2cb7766b9c8d4f";

    protected ApplyTestBase(string suiteName, bool resetHard)
    {
        this.InitSandbox(suiteName, null, ApplyHelpers.TestRepoPath);

        if (resetHard)
        {
            this.ResetHardToCommitA();
        }
    }

    protected GitRepository Repo => this.Repository!;

    protected GitCommit Commit(string hex) => this.Repo.Objects.LookupCommit(GitObjectID.Parse(hex, GitObjectIDType.SHA1));

    protected void ResetHardToCommitA()
    {
        Assert.True(this.Repo.Reset(this.Commit(CommitA), GitResetType.Hard));
    }

    /// <summary>The tree-to-tree diff between commits 539bd011 and 7c7bf85e.</summary>
    protected GitDiff TreeToTreeDiff()
    {
        return GitDiff.TreeToTree(this.Repo, this.Commit(CommitA).GetTree(), this.Commit(CommitB).GetTree());
    }

    protected string WorkdirPath(string path) => Path.Combine(this.SandboxPath, path);

    /// <summary>Writes the content to a file in the working directory, replacing it.</summary>
    protected void RewriteFile(string path, string content) => File.WriteAllText(this.WorkdirPath(path), content);

    /// <summary>Appends content to a file in the working directory.</summary>
    protected void AppendToFile(string path, string content) => File.AppendAllText(this.WorkdirPath(path), content);

    /// <summary>Deletes a file in the working directory.</summary>
    protected void RemoveFile(string path) => File.Delete(this.WorkdirPath(path));

    /// <summary>Adds a bare index entry (mode 100644, id and path).</summary>
    protected void AddIndexEntry(string path, string id)
    {
        this.Repo.Index.Add(new GitIndexEntry
        {
            Path = path,
            Mode = Convert.ToUInt32("100644", 8),
            Id = GitObjectID.Parse(id, GitObjectIDType.SHA1)
        });
    }
}
