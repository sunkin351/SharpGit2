using SharpGit2.Managed.Index;

namespace SharpGit2.Managed.Tests.Merge.Workdir;

/// <summary>
/// The fixture of the merge/workdir tests: a sandbox of <paramref name="fixture"/>, and its index.
/// </summary>
public abstract class MergeWorkdirTestBase : SharpGit2RepositoryTestBase
{
    protected MergeWorkdirTestBase(string name, string fixture)
    {
        this.InitSandbox(name, null, fixture);
    }

    protected GitIndex RepoIndex => this.Repository!.Index;

    protected static GitObjectID Oid(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    /// <summary>A path in the sandbox: <c>.git/...</c> is in the repository directory, the rest in the workdir.</summary>
    protected string SandboxFilePath(string path) => path.StartsWith(".git/", StringComparison.Ordinal)
        ? Path.Join(this.Repository!.RepositoryPath, path[5..])
        : Path.Join(this.Repository!.WorkingDirectory!, path);

    protected string ReadSandboxFile(string path) => File.ReadAllText(this.SandboxFilePath(path));
}
