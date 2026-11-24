namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitBlameOptions
    {
        public uint Version;
        public GitBlameFlags Flags;
        public ushort MinMatchCharacters;
        public GitObjectID NewestCommit;
        public GitObjectID OldestCommit;
        public nuint MinLine;
        public nuint MaxLine;

        public GitBlameOptions()
        {
            Version = 1;
        }
    }
}