namespace SharpGit2.Benchmarks.LibGit2.Native
{
    /// <summary>
    /// Worktree add options structure
    /// </summary>
    public unsafe struct GitWorktreeAddOptions
    {
        public uint Version;

        /// <summary>
        /// Lock newly created worktree
        /// </summary>
        public int Lock;

        /// <summary>
        /// Allow checkout of existing branch matching worktree name
        /// </summary>
        public int CheckoutExisting;

        /// <summary>
        /// Reference to use for the new worktree HEAD
        /// </summary>
        public Git2.Reference* Ref;
        /// <summary>
        /// Options for the checkout.
        /// </summary>
        public GitCheckoutOptions CheckoutOptions;

        public GitWorktreeAddOptions()
        {
            Version = 1;
            CheckoutOptions = new();
        }
    }
}
