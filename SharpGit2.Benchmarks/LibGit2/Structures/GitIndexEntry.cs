namespace SharpGit2.Benchmarks.LibGit2
{
    namespace Native
    {
        public unsafe struct GitIndexEntry
        {
            public GitIndexTime CTime;
            public GitIndexTime MTime;

            public uint Dev;
            public uint Ino;
            public uint Mode;
            public uint UID;
            public uint GID;
            public uint FileSize;

            public GitObjectID ID;

            public ushort Flags;
            public ushort FlagsExtended;

            internal byte* Path;
        }
    }
}