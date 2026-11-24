namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitDiffFile
    {
        public GitObjectID Id;
        public byte* Path;
        public ulong Size;
        public GitDiffFlags Flags;
        public ushort Mode;
        public ushort IdAbbrev;
    }
}
