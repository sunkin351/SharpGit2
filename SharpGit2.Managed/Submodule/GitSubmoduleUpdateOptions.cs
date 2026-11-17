using JetBrains.Annotations;

using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed.Submodule;

/// <summary>
/// Options for <see cref="GitSubmodule.CloneAsync"/> and <see cref="GitSubmodule.UpdateAsync"/>.
/// </summary>
[PublicAPI]
public sealed class GitSubmoduleUpdateOptions
{
    /// <summary>
    /// How to check out the submodule, or <see langword="null"/> for the defaults (<see cref="GitCheckoutStrategy.Safe"/>).
    /// <see cref="GitCheckoutStrategy.None"/> or <see cref="GitCheckoutStrategy.DryRun"/> skip the checkout.
    /// </summary>
    public GitCheckoutOptions? CheckoutOptions { get; set; }

    /// <summary>
    /// Options for the fetch (callbacks for progress and credentials, for example), or <see langword="null"/> for the
    /// defaults.
    /// </summary>
    public GitFetchOptions? FetchOptions { get; set; }

    /// <summary>
    /// Whether <see cref="GitSubmodule.UpdateAsync"/> may fetch from the submodule's default remote when the commit
    /// recorded in the superproject's index isn't in the submodule's repository. Enabled by default.
    /// </summary>
    public bool AllowFetch { get; set; } = true;
}
