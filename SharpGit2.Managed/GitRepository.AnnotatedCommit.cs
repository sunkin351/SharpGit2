namespace SharpGit2.Managed;

public partial class GitRepository
{
    /// <summary>
    /// The commit <paramref name="reference"/> peels to, remembering the reference it came from.
    /// </summary>
    public GitAnnotatedCommit GetAnnotatedCommit(GitReference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);

        var peeled = reference.Peel(GitObjectType.Commit);

        var annotated = GitAnnotatedCommit.InitFromId(this, peeled.Oid, reference.ReferenceName);
        annotated.ReferenceName = reference.ReferenceName;

        return annotated;
    }

    /// <summary>
    /// The commit <paramref name="id"/>, as fetched from <paramref name="branchName"/> of the remote at
    /// <paramref name="remoteUrl"/> (an entry of FETCH_HEAD).
    /// </summary>
    public GitAnnotatedCommit GetAnnotatedCommitFromFetchHead(string branchName, string remoteUrl, in GitObjectID id)
    {
        ArgumentNullException.ThrowIfNull(branchName);
        ArgumentNullException.ThrowIfNull(remoteUrl);

        var annotated = GitAnnotatedCommit.InitFromId(this, in id, branchName);
        annotated.ReferenceName = branchName;
        annotated.RemoteUrl = remoteUrl;

        return annotated;
    }

    /// <summary>
    /// The commit <paramref name="id"/>. Prefer
    /// <see cref="GetAnnotatedCommit(GitReference)"/> when the commit comes from a reference, so that operations
    /// like merge can record it.
    /// </summary>
    public GitAnnotatedCommit GetAnnotatedCommit(in GitObjectID id)
    {
        return GitAnnotatedCommit.InitFromId(this, in id, null);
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

    /// <summary>
    /// The commit HEAD points to, with "HEAD" as its reference.
    /// </summary>
    internal GitAnnotatedCommit GetAnnotatedCommitFromHead()
    {
        var head = this.References.Lookup(Constants.GitHeadFile);

        return this.GetAnnotatedCommit(head);
    }
}
