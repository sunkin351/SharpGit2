namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitBlameHunk
    {
        public nuint LinesInHunk;
        public GitObjectID FinalCommitId;
        public nuint FinalStartLineNumber;
        public GitSignature* FinalSignature;
        public GitObjectID OriginalCommitId;
        public byte* OriginalPath;
        public nuint OriginalStartLineNumber;
        public GitSignature* OriginalSignature;
        public byte Boundary;
    }
}
