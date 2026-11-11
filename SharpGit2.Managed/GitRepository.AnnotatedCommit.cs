namespace SharpGit2.Managed;

public partial class GitRepository
{
    public GitAnnotatedCommit GetAnnotatedCommit(GitReference reference)
    {
        throw new NotImplementedException();
    }

    public GitAnnotatedCommit GetAnnotatedCommit(string branchName, string remoteUrl, in GitObjectID id)
    {
        throw new NotImplementedException();
    }

    public GitAnnotatedCommit GetAnnotatedCommit(in GitObjectID id)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// The commit <paramref name="revSpec"/> resolves to, described by the revspec.
    /// </summary>
    public GitAnnotatedCommit GetAnnotatedCommitFromRevSpec(string revSpec)
    {
        ArgumentNullException.ThrowIfNull(revSpec);

        var obj = this.RevParseSingle(revSpec) ?? throw new GitInvalidRevSpecException($"invalid revspec '{revSpec}'");
        var commit = (GitCommit)obj.Peel(GitObjectType.Commit);

        return GitAnnotatedCommit.Init(commit, revSpec);
    }

    internal GitAnnotatedCommit GetAnnotatedCommitFromHead()
    {
        throw new NotImplementedException();
    }

    internal static GitAnnotatedCommit GetAnnotatedCommit(GitCommit commit)
    {
        throw new NotImplementedException();
    }
}