using SharpGit2.Managed.Rebase;

namespace SharpGit2.Managed;

// Rebase.
public sealed partial class GitRepository
{
    /// <summary>
    /// Starts rebasing the commits of <paramref name="branch"/> that aren't in <paramref name="upstream"/> onto
    /// <paramref name="onto"/>, like <c>git rebase --merge --onto onto upstream branch</c>. Merge commits are left out.
    /// </summary>
    /// <remarks>
    /// Unless the rebase is in memory, the rebase state is written to <c>.git/rebase-merge</c>, ORIG_HEAD is set to
    /// <paramref name="branch"/>, <paramref name="onto"/> is checked out and HEAD is detached at it. Apply the commits
    /// with <see cref="GitRebase"/>.
    /// </remarks>
    /// <param name="branch">The commits to rebase; <see langword="null"/> for HEAD.</param>
    /// <param name="upstream">
    /// The commits to leave out (those reachable from it); <see langword="null"/> for <paramref name="onto"/>.
    /// </param>
    /// <param name="onto">What to rebase onto; <see langword="null"/> for <paramref name="upstream"/>.</param>
    /// <param name="options">How to rebase; <see langword="null"/> for the defaults.</param>
    /// <exception cref="ArgumentException">Neither <paramref name="upstream"/> nor <paramref name="onto"/> is given.</exception>
    /// <exception cref="GitBareRepositoryException">The repository is bare (and the rebase isn't in memory).</exception>
    /// <exception cref="GitRebaseException">
    /// A rebase is already in progress, or the index or the working directory has changes (untracked files are
    /// allowed).
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// The checkout's <see cref="Checkout.GitCheckoutOptions.Notify"/> canceled it (the rebase state is removed).
    /// </exception>
    public GitRebase InitRebase(GitAnnotatedCommit? branch, GitAnnotatedCommit? upstream, GitAnnotatedCommit? onto, GitRebaseOptions? options = null)
    {
        return GitRebases.Init(this, branch, upstream, onto, options);
    }

    /// <summary>
    /// Opens the rebase in progress, started by <see cref="InitRebase"/>.
    /// </summary>
    /// <param name="options">How to continue the rebase; <see langword="null"/> for the defaults.</param>
    /// <exception cref="GitRebaseNotFoundException">There is no rebase in progress.</exception>
    /// <exception cref="GitRebaseException">
    /// The rebase is an interactive or a patch-application one (made by git), or its state is broken.
    /// </exception>
    public GitRebase OpenRebase(GitRebaseOptions? options = null)
    {
        return GitRebases.Open(this, options);
    }
}
