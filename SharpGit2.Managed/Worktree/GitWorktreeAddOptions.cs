using JetBrains.Annotations;

using SharpGit2.Managed.Checkout;

namespace SharpGit2.Managed.Worktree;

/// <summary>
/// Options for <see cref="GitRepository.WorktreeCollection.Add"/>.
/// </summary>
[PublicAPI]
public sealed class GitWorktreeAddOptions
{
    /// <summary>
    /// Whether to lock the new worktree (see <see cref="GitWorktree.Lock"/>), without a reason.
    /// </summary>
    public bool Lock { get; set; }

    /// <summary>
    /// Without <see cref="Reference"/>: whether to check out the existing local branch named like the worktree, instead
    /// of failing because a branch with that name exists. Ignored when there's no such branch.
    /// </summary>
    /// <remarks>
    /// Like git, a failed <see cref="GitRepository.WorktreeCollection.Add"/> keeps the branch it created, so a retry with
    /// the same name needs this (or the branch deleted first).
    /// </remarks>
    public bool CheckoutExisting { get; set; }

    /// <summary>
    /// The local branch to check out in the worktree, or <see langword="null"/> for the branch named like the worktree
    /// (created at the commit of HEAD, unless <see cref="CheckoutExisting"/>). It must not be checked out in another
    /// worktree.
    /// </summary>
    public GitLocalBranch? Reference { get; set; }

    /// <summary>
    /// How to check out the worktree's files, or <see langword="null"/> for the defaults
    /// (<see cref="GitCheckoutStrategy.Safe"/>); <see cref="GitCheckoutStrategy.None"/> leaves the working directory
    /// and the index empty.
    /// </summary>
    public GitCheckoutOptions? CheckoutOptions { get; set; }
}
