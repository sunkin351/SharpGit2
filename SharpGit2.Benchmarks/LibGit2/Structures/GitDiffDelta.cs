

namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public struct GitDiffDelta
    {
        public GitDeltaType Status;
        public GitDiffFlags Flags;
        public ushort Similarity;
        public ushort FileCount;
        public GitDiffFile OldFile;
        public GitDiffFile NewFile;
    }
}
