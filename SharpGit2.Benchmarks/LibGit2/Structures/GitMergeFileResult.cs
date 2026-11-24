

namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitMergeFileResult
    {
        public uint AutoMergeable;
        public byte* Path;
        public uint Mode;
        public byte* FileContent;
        public nuint ContentLength;
    }
}
