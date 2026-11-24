namespace SharpGit2.Benchmarks.LibGit2.Native
{
    /// <summary>
    /// Apply options structure
    /// </summary>
    public unsafe struct GitApplyOptions
    {
        /// <summary>
        /// The struct version
        /// </summary>
        public uint Version;
        /// <summary>
        /// When applying a patch, callback that will be made per delta (file).
        /// </summary>
        public delegate* unmanaged[Cdecl]<GitDiffDelta*, nint, int> DeltaCallback;
        /// <summary>
        /// When applying a patch, callback that will be made per hunk.
        /// </summary>
        public delegate* unmanaged[Cdecl]<GitDiffHunk*, nint, int> HunkCallback;
        /// <summary>
        /// Payload passed to both delta_cb and hunk_cb.
        /// </summary>
        public nint Payload;
        /// <summary>
        /// Behavioral flags for the Apply operation
        /// </summary>
        public GitApplyFlags Flags;

        /// <summary>
        /// Initialize the structure to it's default values
        /// </summary>
        public GitApplyOptions()
        {
            Version = 1;
        }
    }
}