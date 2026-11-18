using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

using JetBrains.Annotations;

using SharpGit2.Managed.ReferenceDB;

namespace SharpGit2.Managed;

/// <summary>
/// A branch: a reference under <c>refs/heads/</c> (<see cref="GitLocalBranch"/>) or <c>refs/remotes/</c>
/// (<see cref="GitRemoteBranch"/>). Every reference object with such a name is one of these, whichever API returned
/// it, so <c>reference is GitLocalBranch branch</c> works on any <see cref="GitReference"/>.
/// </summary>
/// <remarks>
/// The branch operations exist only on the kind of branch they apply to.
/// </remarks>
[PublicAPI]
public abstract class GitBranch : GitReference
{
    private protected GitBranch(string referenceName, GitObjectID target, GitObjectID? peel, GitReferenceDatabase? database)
        : base(referenceName, target, peel, database)
    {
    }

    private protected GitBranch(string referenceName, string symbolicTarget, GitReferenceDatabase? database)
        : base(referenceName, symbolicTarget, database)
    {
    }

    /// <summary>
    /// The branch name: the reference name without <c>refs/heads/</c> (<c>main</c>) or <c>refs/remotes/</c>
    /// (<c>origin/main</c>).
    /// </summary>
    public string Name => Utilities.GetPooledString(this.NameSpan);

    /// <inheritdoc cref="Name"/>
    public abstract ReadOnlySpan<char> NameSpan { get; }

    /// <summary>
    /// Deletes the branch. For a local branch this refuses to delete the branch HEAD points to (or that a linked
    /// worktree has checked out) and removes its <c>branch.&lt;name&gt;</c> configuration.
    /// </summary>
    /// <remarks>
    /// <see cref="GitReference.Delete"/> stays the plain reference deletion, without those checks or the
    /// configuration cleanup.
    /// </remarks>
    public abstract void DeleteBranch();

    /// <summary>
    /// Determines whether a name can be used for a new local branch: a valid reference name under
    /// <c>refs/heads/</c> that doesn't start with a dash and isn't <c>HEAD</c>.
    /// </summary>
    public static bool IsValidBranchName(string? branchName)
    {
        return BranchNameIsValid(branchName);
    }
}

/// <summary>
/// A local branch: a reference under <c>refs/heads/</c>.
/// </summary>
[PublicAPI]
public sealed partial class GitLocalBranch : GitBranch
{
    internal GitLocalBranch(string referenceName, GitObjectID target, GitObjectID? peel, GitReferenceDatabase? database)
        : base(referenceName, target, peel, database)
    {
        Debug.Assert(ReferenceNameIsBranch(referenceName));
    }

    internal GitLocalBranch(string referenceName, string symbolicTarget, GitReferenceDatabase? database)
        : base(referenceName, symbolicTarget, database)
    {
        Debug.Assert(ReferenceNameIsBranch(referenceName));
    }

    /// <inheritdoc/>
    public override ReadOnlySpan<char> NameSpan => this.ReferenceName.AsSpan(Constants.RefsHeadsDir.Length);

    /// <summary>
    /// Whether HEAD points to this branch. <see langword="false"/> when HEAD is missing or unborn.
    /// </summary>
    public bool IsHead => this.BranchIsHead();

    /// <summary>
    /// Whether this branch is checked out in the repository or in any of its linked worktrees (bare ones excluded).
    /// </summary>
    public bool IsCheckedOut => this.BranchIsCheckedOut();

    /// <summary>
    /// Looks up the reference this branch tracks, from its <c>branch.&lt;name&gt;.remote</c> and
    /// <c>branch.&lt;name&gt;.merge</c> configuration.
    /// </summary>
    /// <param name="upstream">
    /// The upstream reference. Usually a <see cref="GitRemoteBranch"/>, or a <see cref="GitLocalBranch"/> when the
    /// remote is <c>.</c>; a fetch refspec mapping elsewhere can make it a plain <see cref="GitReference"/>.
    /// </param>
    /// <returns>
    /// <see langword="false"/> when no upstream is configured, or the reference it names doesn't exist.
    /// </returns>
    public bool TryGetUpstream([NotNullWhen(true)] out GitReference? upstream) => this.BranchTryGetUpstream(out upstream);

    /// <summary>
    /// Makes this branch track <paramref name="branchName"/>: a local branch name, else a remote-tracking branch name
    /// such as <c>origin/main</c>.
    /// </summary>
    /// <exception cref="GitBranchNotFoundException">There is no such local or remote-tracking branch.</exception>
    public void SetUpstream(string branchName) => this.BranchSetUpstream(branchName);

    /// <summary>
    /// Removes this branch's upstream configuration.
    /// </summary>
    public void UnsetUpstream() => this.BranchSetUpstream(null);

    /// <summary>
    /// Renames the branch, moving its <c>branch.&lt;name&gt;</c> configuration along, and updates the HEAD of every
    /// worktree that has it checked out.
    /// </summary>
    /// <exception cref="GitBranchExistsException">
    /// A branch named <paramref name="newName"/> exists and <paramref name="force"/> is <see langword="false"/>.
    /// </exception>
    public GitLocalBranch Move(string newName, bool force) => this.BranchMove(newName, force);

    /// <inheritdoc/>
    public override void DeleteBranch() => this.BranchDelete();
}

/// <summary>
/// A remote-tracking branch: a reference under <c>refs/remotes/</c>.
/// </summary>
[PublicAPI]
public sealed class GitRemoteBranch : GitBranch
{
    internal GitRemoteBranch(string referenceName, GitObjectID target, GitObjectID? peel, GitReferenceDatabase? database)
        : base(referenceName, target, peel, database)
    {
        Debug.Assert(ReferenceNameIsRemote(referenceName));
    }

    internal GitRemoteBranch(string referenceName, string symbolicTarget, GitReferenceDatabase? database)
        : base(referenceName, symbolicTarget, database)
    {
        Debug.Assert(ReferenceNameIsRemote(referenceName));
    }

    /// <inheritdoc/>
    public override ReadOnlySpan<char> NameSpan => this.ReferenceName.AsSpan(Constants.RefsRemotesDir.Length);

    /// <summary>
    /// Finds the remote whose fetch refspecs map to this branch.
    /// </summary>
    /// <returns><see langword="null"/> when no remote matches.</returns>
    /// <exception cref="GitReferenceException">More than one remote matches.</exception>
    public string? GetRemoteName() => this.Repository.BranchRemoteName(this.ReferenceName);

    /// <summary>
    /// Deletes the remote-tracking branch. A remote-tracking branch is never HEAD and has no configuration, so this is
    /// the plain reference deletion.
    /// </summary>
    public override void DeleteBranch() => this.Delete();
}
