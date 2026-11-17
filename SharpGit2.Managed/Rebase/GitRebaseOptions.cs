using JetBrains.Annotations;

using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Merge;

namespace SharpGit2.Managed.Rebase;

/// <summary>
/// How a rebase is done. The options are copied when the rebase is started or
/// opened, so changing them afterwards doesn't affect it.
/// </summary>
[PublicAPI]
public sealed class GitRebaseOptions
{
    /// <summary>
    /// Whether the rebase is quiet. It is only recorded in the rebase state, for git compatibility.
    /// </summary>
    public bool Quiet { get; set; }

    /// <summary>
    /// Whether the rebase is done in memory: no working directory, index or rebase state is
    /// touched, HEAD isn't moved, and the rebased commits are only returned. The repository may be bare.
    /// </summary>
    public bool InMemory { get; set; }

    /// <summary>
    /// The notes reference whose notes are copied to the rebased commits when the rebase is finished;
    /// <see langword="null"/> for <c>notes.rewriteRef</c> (when <c>notes.rewrite.rebase</c> isn't false). Notes aren't
    /// copied when neither is set.
    /// </summary>
    public string? RewriteNotesRef { get; set; }

    /// <summary>
    /// How each commit is merged; <see langword="null"/> for the defaults.
    /// </summary>
    public GitMergeOptions? MergeOptions { get; set; }

    /// <summary>
    /// How the files are checked out: when the rebase starts, for each commit, and
    /// when it's aborted; <see langword="null"/> for the defaults (a safe checkout).
    /// </summary>
    public GitCheckoutOptions? CheckoutOptions { get; set; }

    /// <summary>
    /// Creates each rebased commit in place of the usual commit creation, for example to sign it.
    /// Returning <see langword="null"/> has the commit written normally, without <see cref="Signer"/>.
    /// </summary>
    public GitCommitCreateCallback? CommitCreate { get; set; }

    /// <summary>
    /// Signs each rebased commit. Only used when <see cref="CommitCreate"/> isn't set.
    /// </summary>
    public GitCommitSigner? Signer { get; set; }

    /// <summary>
    /// A copy whose nested options are copies too, so that the rebase doesn't see later changes.
    /// </summary>
    internal GitRebaseOptions Clone()
    {
        var clone = (GitRebaseOptions)this.MemberwiseClone();

        clone.MergeOptions = this.MergeOptions?.Clone();
        clone.CheckoutOptions = this.CheckoutOptions?.Clone();

        return clone;
    }
}

/// <summary>
/// The kind of a rebase operation. Only <see cref="Pick"/> operations are made.
/// </summary>
[PublicAPI]
public enum GitRebaseOperationType
{
    /// <summary>The commit is applied (cherry-picked), and committed.</summary>
    Pick = 0,

    /// <summary>The commit is applied, and committed with a new message.</summary>
    Reword = 1,

    /// <summary>The commit is applied, and the rebase stops so that the user can change it.</summary>
    Edit = 2,

    /// <summary>The commit is applied and melded into the previous one.</summary>
    Squash = 3,

    /// <summary>The commit is applied and melded into the previous one, dropping its message.</summary>
    Fixup = 4,

    /// <summary>No commit is applied; <see cref="GitRebaseOperation.Exec"/> is run.</summary>
    Exec = 5,
}

/// <summary>
/// A step of a rebase.
/// </summary>
/// <param name="Type">What the step does.</param>
/// <param name="Id">The commit the step applies (all zeros for <see cref="GitRebaseOperationType.Exec"/>).</param>
/// <param name="Exec">The command to run, for <see cref="GitRebaseOperationType.Exec"/>.</param>
[PublicAPI]
public readonly record struct GitRebaseOperation(GitRebaseOperationType Type, GitObjectID Id, string? Exec);
