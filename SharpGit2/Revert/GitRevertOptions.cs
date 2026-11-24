using JetBrains.Annotations;

using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Merge;

namespace SharpGit2.Managed.Revert;

/// <summary>
/// How to revert a commit. The options can be reused: the revert doesn't change them.
/// </summary>
[PublicAPI]
public sealed class GitRevertOptions
{
    /// <summary>
    /// For a merge commit, the parent (counted from 1) whose side of the merge is kept, like <c>git revert -m</c>;
    /// 0 (the default) for a commit that isn't a merge.
    /// </summary>
    public int Mainline { get; set; }

    /// <summary>How to merge the changes; <see langword="null"/> for the defaults.</summary>
    public GitMergeOptions? MergeOptions { get; set; }

    /// <summary>
    /// How to write the result to the working directory; <see langword="null"/> for the defaults. They aren't changed:
    /// the revert works on a copy that uses <see cref="GitCheckoutStrategy.AllowConflicts"/> when the strategy is
    /// <see cref="GitCheckoutStrategy.Safe"/>, and labels the conflict sides "HEAD" and
    /// "<c>parent of &lt;short id&gt;... &lt;summary&gt;</c>" unless labels are set.
    /// </summary>
    public GitCheckoutOptions? CheckoutOptions { get; set; }
}
