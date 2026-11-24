using System.Text;

using JetBrains.Annotations;

using SharpGit2.Managed.Index;

namespace SharpGit2.Managed.Rebase;

/// <summary>
/// A rebase in progress: started by <see cref="GitRepository.InitRebase"/> or opened by
/// <see cref="GitRepository.OpenRebase"/>.
/// </summary>
/// <remarks>
/// Only merge-style rebases are supported: the state is kept in <c>.git/rebase-merge</c>, so the interactive and
/// patch-application rebases of git can't be opened.
/// </remarks>
[PublicAPI]
public sealed class GitRebase
{
    internal GitRebase(GitRepository repository, GitRebaseOptions options)
    {
        this.Repository = repository;
        this.Options = options;
    }

    internal readonly GitRebaseOptions Options;

    // The kind of rebase.
    internal GitRebases.RebaseType Type;

    internal string? StatePath;

    internal bool HeadDetached;
    internal bool Quiet;
    internal bool Started;

    internal readonly List<GitRebaseOperation> OperationList = [];
    internal int Current;

    // Used by in-memory rebase
    internal GitIndex? Index;
    internal GitCommit? LastCommit;

    // Only used by a merge-style rebase that is not in memory.
    internal GitObjectID OrigHeadId;
    internal string? OrigHeadName;

    internal GitObjectID OntoIdField;
    internal string? OntoNameField;

    /// <summary>
    /// The repository being rebased.
    /// </summary>
    public GitRepository Repository { get; }

    /// <summary>
    /// Whether the rebase is done in memory (see <see cref="GitRebaseOptions.InMemory"/>).
    /// </summary>
    public bool IsInMemory { get; internal set; }

    /// <summary>
    /// The name of the branch being rebased, like <c>refs/heads/topic</c>;
    /// <see langword="null"/> when HEAD was detached, or for an in-memory rebase.
    /// </summary>
    public string? OriginalHeadName => this.OrigHeadName;

    /// <summary>
    /// The commit being rebased, the original tip of the branch; all zeros for an in-memory rebase.
    /// </summary>
    public GitObjectID OriginalHeadId => this.OrigHeadId;

    /// <summary>
    /// The name of what the commits are rebased onto: the branch name without <c>refs/heads/</c>, another reference
    /// name, or the commit id; <see langword="null"/> for an in-memory rebase.
    /// </summary>
    public string? OntoName => this.OntoNameField;

    /// <summary>
    /// The commit the commits are rebased onto; all zeros for an in-memory rebase.
    /// </summary>
    public GitObjectID OntoId => this.OntoIdField;

    /// <summary>
    /// The steps of the rebase.
    /// </summary>
    public IReadOnlyList<GitRebaseOperation> Operations => this.OperationList;

    /// <summary>
    /// The position of the step being applied in <see cref="Operations"/>; <see langword="null"/> before the
    /// first step.
    /// </summary>
    public int? CurrentOperation => this.Started ? this.Current : null;

    /// <summary>
    /// Applies the next operation: merges the changes of its commit into HEAD, and
    /// checks out the result, conflicts included. Commit it with <see cref="Commit"/>, after resolving any conflicts.
    /// </summary>
    /// <param name="operation">The operation that was applied.</param>
    /// <returns>
    /// <see langword="false"/> when every operation was applied; then <see cref="Finish"/> the rebase.
    /// </returns>
    /// <exception cref="GitRebaseException">The commit is a merge commit.</exception>
    /// <exception cref="GitMergeConflictException">
    /// The merge has conflicts, and <see cref="Merge.GitMergeOptions.Flags"/> has
    /// <see cref="Merge.GitMergeFlags.FailOnConflict"/>.
    /// </exception>
    /// <exception cref="GitCheckoutConflictException">
    /// Changes in the index or the working directory would be overwritten.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// The checkout's <see cref="Checkout.GitCheckoutOptions.Notify"/> canceled it.
    /// </exception>
    public bool Next(out GitRebaseOperation operation) => GitRebases.Next(this, out operation);

    /// <summary>
    /// Commits the operation applied by <see cref="Next"/>, from the index, with
    /// HEAD as its parent, and moves HEAD to it.
    /// </summary>
    /// <param name="committer">The committer of the new commit.</param>
    /// <param name="author">The author of the new commit; <see langword="null"/> for the original commit's.</param>
    /// <param name="message">
    /// The message of the new commit; <see langword="null"/> for the original commit's (its raw bytes, in its encoding).
    /// </param>
    /// <param name="messageEncoding">
    /// The encoding to write <paramref name="message"/> with; <see langword="null"/> for UTF-8.
    /// </param>
    /// <returns>The ID of the new commit.</returns>
    /// <exception cref="InvalidOperationException"><see cref="Next"/> wasn't called yet.</exception>
    /// <exception cref="GitUnmergedException">
    /// The index has conflicts, or the working directory has changes that aren't staged (untracked files are allowed).
    /// </exception>
    /// <exception cref="GitAppliedException">
    /// The commit changes nothing: its changes are already in HEAD. Skip it by calling <see cref="Next"/>.
    /// </exception>
    public GitObjectID Commit(GitSignature committer, GitSignature? author = null, string? message = null, Encoding? messageEncoding = null)
    {
        return GitRebases.Commit(this, author, committer, message, messageEncoding);
    }

    /// <summary>
    /// Finishes the rebase: the original branch is moved to HEAD and checked out
    /// (HEAD stays detached when the rebase started from a detached HEAD), the notes are copied to the rebased commits
    /// (see <see cref="GitRebaseOptions.RewriteNotesRef"/>), and the rebase state is removed. Does nothing for an
    /// in-memory rebase.
    /// </summary>
    /// <param name="signature">
    /// The committer of the copied notes; <see langword="null"/> for the default signature (see
    /// <see cref="GitRepository.GetDefaultSignature"/>), or "unknown" when there is none.
    /// </param>
    /// <exception cref="GitReferenceException">The original branch was moved since the rebase started.</exception>
    /// <exception cref="GitRebaseException">The <c>rewritten</c> state file is broken.</exception>
    /// <exception cref="GitNoteExistsException">A rebased commit already has a note to copy.</exception>
    public void Finish(GitSignature? signature) => GitRebases.Finish(this, signature);

    /// <summary>
    /// The index of an in-memory rebase: the result of the operation applied
    /// by <see cref="Next"/>, conflicts included. Resolve the conflicts in it before calling <see cref="Commit"/>. It
    /// is the same object for the whole rebase, refilled by each <see cref="Next"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The rebase isn't in memory, or <see cref="Next"/> wasn't called yet.
    /// </exception>
    public GitIndex InMemoryIndex => GitRebases.GetInMemoryIndex(this);

    /// <summary>
    /// Aborts the rebase: HEAD goes back to the original branch (or commit), the
    /// index and working directory are reset to it (hard), and the rebase state is removed. Does nothing for an
    /// in-memory rebase.
    /// </summary>
    /// <exception cref="OperationCanceledException">
    /// The checkout's <see cref="Checkout.GitCheckoutOptions.Notify"/> canceled the reset.
    /// </exception>
    public void Abort() => GitRebases.Abort(this);
}
