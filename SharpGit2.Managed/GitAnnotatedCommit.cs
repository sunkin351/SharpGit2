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
    internal GitObjectID[] Parents = [];

    // How this commit was looked up
    internal string Description = null!;
    internal string? RemoteUrl;

    internal readonly char[] IdString = new char[GitObjectID.MaxHexSize];

    /// <summary>
    /// The id of the commit.
    /// </summary>
    public GitObjectID Id => this.Commit!.Oid;

    /// <summary>
    /// The name of the reference the commit was looked up from, or null when it wasn't looked up from one.
    /// </summary>
    public string? ReferenceName { get; internal set; }

    /// <summary>
    /// A real annotated commit described by its id.
    /// </summary>
    internal static GitAnnotatedCommit FromCommit(GitCommit commit)
    {
        return Init(commit, null);
    }

    /// <summary>
    /// A real annotated commit, described by <paramref name="description"/>
    /// (or the commit id).
    /// </summary>
    internal static GitAnnotatedCommit Init(GitCommit commit, string? description)
    {
        ArgumentNullException.ThrowIfNull(commit);

        var annotated = new GitAnnotatedCommit
        {
            Type = GitAnnotatedCommitType.Real,
            Commit = commit
        };

        string id = commit.Oid.ToString();
        id.CopyTo(annotated.IdString);

        annotated.Description = description ?? id;

        return annotated;
    }

    /// <summary>
    /// A virtual commit: the merge of <paramref name="parents"/> held in <paramref name="index"/>, which acts as
    /// a merge base.
    /// </summary>
    internal static GitAnnotatedCommit CreateVirtual(GitIndex index, GitObjectID[] parents)
    {
        return new GitAnnotatedCommit
        {
            Type = GitAnnotatedCommitType.Virtual,
            Index = index,
            Parents = parents
        };
    }

    /// <summary>
    /// An annotated commit made from a commit id.
    /// </summary>
    internal static GitAnnotatedCommit InitFromId(GitRepository repository, in GitObjectID id, string? description)
    {
        var commit = repository.Objects.LookupCommit(in id);

        return Init(commit, description);
    }
}
