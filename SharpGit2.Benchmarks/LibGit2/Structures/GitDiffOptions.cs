namespace SharpGit2.Benchmarks.LibGit2
{
    namespace Native
    {
        public unsafe struct GitDiffOptions
        {
            public uint Version;
            public GitDiffOptionFlags Flags;
            public GitSubmoduleIgnoreType IgnoreSubmodules;
            public GitStringArray PathSpec;
            public delegate* unmanaged[Cdecl]<Git2.Diff*, GitDiffDelta*, byte*, nint, int> NotifyCallback;
            public delegate* unmanaged[Cdecl]<Git2.Diff*, byte*, byte*, nint, int> ProgressCallback;
            public nint Payload;
            public uint ContextLines;
            public uint InterhunkLines;
            public GitObjectIDType OidType;
            public ushort IdAbbrev;
            public long MaxSize;
            public byte* OldPrefix;
            public byte* NewPrefix;

            public GitDiffOptions()
            {
                Version = 1;

                // Non-Zero Default values
                IgnoreSubmodules = GitSubmoduleIgnoreType.Unspecified;
                ContextLines = 3;
            }
        }
    }
}
