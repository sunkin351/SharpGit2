

namespace SharpGit2Benchmarks.LibGit2.Native
{
    public unsafe struct GitWorktreePruneOptions
    {
        public uint Version;
        public GitWorktreePruneFlags Flags;

        public GitWorktreePruneOptions()
        {
            Version = 1;
        }
    }
}
