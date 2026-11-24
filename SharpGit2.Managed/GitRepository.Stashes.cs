using System.Collections;

using SharpGit2.Managed.Stash;

namespace SharpGit2.Managed;

// Stashes: saving, applying and dropping the local changes kept in refs/stash.
public partial class GitRepository
{
    /// <summary>
    /// The stashed states; enumerating them gives the most recent first.
    /// </summary>
    public StashCollection Stashes => new(this);

    /// <summary>The stashed states of a repository, returned by <see cref="Stashes"/>.</summary>
    public readonly struct StashCollection(GitRepository parentRepository) : IEnumerable<GitStashEntry>
    {
        /// <summary>
        /// Stashes the local changes: the index and the working directory are saved as commits, <c>refs/stash</c> points
        /// at the new stash, and the changes are reset (as <paramref name="flags"/> says).
        /// </summary>
        /// <param name="stasher">The author and committer of the stash commits.</param>
        /// <param name="message">The description of the stash; <see langword="null"/> for the default.</param>
        /// <param name="flags">How to stash.</param>
        /// <returns>The stash commit (the one that holds the working directory).</returns>
        /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
        /// <exception cref="GitUnbornBranchException">HEAD has no commit yet.</exception>
        /// <exception cref="GitUnchangedException">There is nothing to stash.</exception>
        public GitObjectID Save(GitSignature stasher, string? message = null, GitStashFlags flags = GitStashFlags.None)
        {
            return parentRepository.StashSave(stasher, message, flags);
        }

        /// <summary>
        /// Stashes the local changes with the given options; see
        /// <see cref="Save(GitSignature, string?, GitStashFlags)"/>.
        /// </summary>
        /// <exception cref="ArgumentException"><see cref="GitStashSaveOptions.Stasher"/> isn't set.</exception>
        /// <exception cref="GitUnchangedException">
        /// There is nothing to stash, or one of <see cref="GitStashSaveOptions.Paths"/> has no changes.
        /// </exception>
        public GitObjectID Save(GitStashSaveOptions options)
        {
            return parentRepository.StashSave(options);
        }

        /// <summary>
        /// Applies a stashed state to the working directory, and to the index as <paramref name="options"/> says.
        /// The stash stays in the list.
        /// </summary>
        /// <remarks>
        /// When local changes conflict with the stash, nothing in the index or the working directory changes, except
        /// that restored untracked or ignored files stay when the modified files then conflict. Changes that conflict
        /// with a commit made since the stash leave conflicts in the index, like a merge.
        /// </remarks>
        /// <param name="index">The position of the stash; 0 is the most recent one (<c>stash@{0}</c>).</param>
        /// <param name="options">How to apply it; <see langword="null"/> for the defaults.</param>
        /// <returns>
        /// <see langword="false"/> when <see cref="GitStashApplyOptions.Progress"/> or the checkout's
        /// <see cref="Checkout.GitCheckoutOptions.Notify"/> stopped it.
        /// </returns>
        /// <exception cref="GitReferenceNotFoundException">There is no stash at <paramref name="index"/>.</exception>
        /// <exception cref="GitUncommittedException">The index has changes compared with HEAD.</exception>
        /// <exception cref="GitCheckoutConflictException">
        /// Local changes conflict with the stash, or (with <see cref="GitStashApplyFlags.ReinstateIndex"/>) the
        /// stashed index conflicts with the current one.
        /// </exception>
        public bool Apply(int index = 0, GitStashApplyOptions? options = null)
        {
            return parentRepository.StashApply(index, options);
        }

        /// <summary>
        /// Applies a stashed state like <see cref="Apply"/>, then removes it from the list when it was applied.
        /// </summary>
        /// <inheritdoc cref="Apply"/>
        public bool Pop(int index = 0, GitStashApplyOptions? options = null)
        {
            return parentRepository.StashPop(index, options);
        }

        /// <summary>
        /// Removes a stashed state from the list. The reflog of <c>refs/stash</c> is rewritten so that its history stays
        /// consistent; dropping the last stash deletes <c>refs/stash</c>.
        /// </summary>
        /// <param name="index">The position of the stash; 0 is the most recent one (<c>stash@{0}</c>).</param>
        /// <exception cref="GitReferenceNotFoundException">There is no stash at <paramref name="index"/>.</exception>
        public void Drop(int index = 0)
        {
            parentRepository.StashDrop(index);
        }

        /// <summary>Enumerates the stashes, the most recent first.</summary>
        /// <returns>An enumerator over the stashes.</returns>
        public IEnumerator<GitStashEntry> GetEnumerator()
        {
            return parentRepository.StashEnumerate().GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
    }

    /// <summary>
    /// Implements <see cref="StashCollection.Save(GitSignature, string?, GitStashFlags)"/>.
    /// </summary>
    internal GitObjectID StashSave(GitSignature stasher, string? message, GitStashFlags flags)
    {
        return GitStash.Save(this, stasher, message, flags, null);
    }

    /// <summary>
    /// Implements <see cref="StashCollection.Save(GitStashSaveOptions)"/>.
    /// </summary>
    internal GitObjectID StashSave(GitStashSaveOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var stasher = options.Stasher ?? throw new ArgumentException("The stasher must be set.", nameof(options));

        return GitStash.Save(this, stasher, options.Message, options.Flags, options.Paths);
    }

    /// <summary>
    /// Implements <see cref="StashCollection.Apply"/>.
    /// </summary>
    internal bool StashApply(int index, GitStashApplyOptions? options) => GitStash.Apply(this, index, options);

    /// <summary>
    /// Implements <see cref="StashCollection.Pop"/>.
    /// </summary>
    internal bool StashPop(int index, GitStashApplyOptions? options) => GitStash.Pop(this, index, options);

    /// <summary>
    /// Implements <see cref="StashCollection.Drop"/>.
    /// </summary>
    internal void StashDrop(int index) => GitStash.Drop(this, index);

    /// <summary>
    /// Implements <see cref="StashCollection.GetEnumerator"/>.
    /// </summary>
    internal IEnumerable<GitStashEntry> StashEnumerate() => GitStash.Enumerate(this);
}
