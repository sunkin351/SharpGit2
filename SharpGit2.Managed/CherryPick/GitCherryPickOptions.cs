using JetBrains.Annotations;

using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Merge;

namespace SharpGit2.Managed.CherryPick;

/// <summary>
/// How to cherry-pick a commit. The options can be reused: the cherry-pick doesn't change them.
/// </summary>
[PublicAPI]
public sealed class GitCherryPickOptions
{
    /// <summary>
    /// For a merge commit, the parent (counted from 1) whose changes to the commit are picked, like
    /// <c>git cherry-pick -m</c>; 0 (the default) for a commit that isn't a merge.
    /// </summary>
    public int Mainline { get; set; }

    /// <summary>How to merge the changes; <see langword="null"/> for the defaults.</summary>
    public GitMergeOptions? MergeOptions { get; set; }

    /// <summary>
    /// How to write the result to the working directory; <see langword="null"/> for the defaults. They aren't changed:
    /// the cherry-pick works on a copy that uses <see cref="GitCheckoutStrategy.AllowConflicts"/> when the strategy is
    /// <see cref="GitCheckoutStrategy.Safe"/>, and labels the conflict sides "HEAD" and
    /// "<c>&lt;short id&gt;... &lt;summary&gt;</c>" unless labels are set.
    /// </summary>
    public GitCheckoutOptions? CheckoutOptions { get; set; }
}
