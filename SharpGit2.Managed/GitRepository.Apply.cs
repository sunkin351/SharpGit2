using SharpGit2.Managed.Apply;
using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    /// <summary>
    /// Applies <paramref name="diff"/> to the working directory, the index or both.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The working directory locations read the files through their filters, and the checkout only touches the
    /// patched paths: other changes in the working directory stay. With <see cref="GitApplyLocation.Both"/>, the
    /// patched files have to match the index. Nothing is changed unless the whole diff applies.
    /// </para>
    /// <para>
    /// Each hunk is only looked for at its line (after the hunks skipped before it); unlike
    /// <c>git apply</c>, there's no search for a moved hunk and no fuzz.
    /// </para>
    /// </remarks>
    /// <returns><see langword="false"/> when a callback stopped applying; nothing is changed then.</returns>
    /// <exception cref="GitApplyFailedException">The diff doesn't apply.</exception>
    /// <exception cref="GitIndexLockedException">The index is locked.</exception>
    public bool Apply(GitDiff diff, GitApplyLocation location, GitApplyOptions? options = null)
    {
        return GitApply.Apply(this, diff, location, options);
    }

    /// <summary>
    /// Applies <paramref name="diff"/> to <paramref name="preimage"/>.
    /// </summary>
    /// <returns>
    /// The result, as an in-memory index (the blobs of the patched files are written to the object database), or
    /// <see langword="null"/> when a callback stopped applying.
    /// </returns>
    /// <inheritdoc cref="Apply" path="/remarks"/>
    /// <exception cref="GitApplyFailedException">The diff doesn't apply.</exception>
    public GitIndex? ApplyToTree(GitTree preimage, GitDiff diff, GitApplyOptions? options = null)
    {
        return GitApply.ApplyToTree(this, preimage, diff, options);
    }
}
