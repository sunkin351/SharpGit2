using SharpGit2.Managed.Checkout;

namespace SharpGit2.Managed.Worktree;

public struct GitWorktreeAddOptions
{
    public bool Lock;
    public bool CheckoutExisting;
    public GitReference? Reference;
    public GitCheckoutOptions? CheckoutOptions;
}