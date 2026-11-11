using SharpGit2.Managed.Index;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed;

internal enum GitAnnotatedCommitType
{
    Real = 1,
    Virtual = 2
}

/// <summary>
/// A commit plus a record of how it was looked up.
/// </summary>
/// <remarks>
/// An annotated commit remembers how the commit was resolved, so the user's intent survives later operations
/// such as merge and rebase. For example, for "merge HEAD" it stores the HEAD commit along with the fact that
/// it came from the HEAD reference.
/// </remarks>
public sealed class GitAnnotatedCommit
{
    internal GitAnnotatedCommitType Type;

    // real commit
    internal GitCommit? Commit;
    internal GitTree? Tree;

    // virtual commit
    internal GitIndex? Index;
    internal GitObjectID[] Parents;

    // How this commit was looked up
    internal string Description, ReferenceName, RemoteUrl;

    internal readonly char[] IdString = new char[GitObjectID.MaxHexSize];

    internal static GitAnnotatedCommit GetFromCommit(GitCommit commit)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// A real annotated commit, described by <paramref name="description"/>
    /// (or the commit id).
    /// </summary>
    internal static GitAnnotatedCommit Init(GitCommit commit, string? description)
    {
        var annotated = new GitAnnotatedCommit
        {
            Type = GitAnnotatedCommitType.Real,
            Commit = commit,
            Parents = [],
            ReferenceName = null!,
            RemoteUrl = null!
        };

        string id = commit.ObjectID.ToString();
        id.CopyTo(annotated.IdString);

        annotated.Description = description ?? id;

        return annotated;
    }
}