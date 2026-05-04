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

    internal GitAnnotatedCommit GetAnnotatedCommitFromHead()
    {
        throw new NotImplementedException();
    }

    internal static GitAnnotatedCommit GetAnnotatedCommit(GitCommit commit)
    {
        throw new NotImplementedException();
    }
}