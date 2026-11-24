

namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitMergeFileInput
    {
        public uint Version;
        public byte* FileContent;
        public nuint ContentLength;
        public byte* Path;
        public uint Mode;

        public GitMergeFileInput()
        {
            Version = 1;
        }
    }
}
