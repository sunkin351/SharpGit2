using System.Runtime.InteropServices;

namespace SharpGit2Benchmarks.LibGit2.Native
{
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct GitDiffLine
    {
        public GitDiffLineType Origin;
        public int OldLineNumber;
        public int NewLineNumber;
        public int LineCount;
        public nuint ContentLength;
        public long ContentOffset;
        public byte* Content;

        public readonly ReadOnlySpan<byte> ContentSpan => new(Content, checked((int)ContentLength));
    }
}
