namespace SharpGit2.Benchmarks.LibGit2.Native
{
    using System.Runtime.CompilerServices;

    public unsafe struct GitDiffHunk
    {
        public int OldStart;
        public int OldLines;
        public int NewStart;
        public int NewLines;
        public nuint HeaderLength;
        public HeaderMemory Header;

        [InlineArray(128)]
        public struct HeaderMemory
        {
            public byte Element;
        }
    }
}
