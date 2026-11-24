#pragma warning disable CS0169

namespace SharpGit2.Benchmarks.LibGit2.Native
{
    using System.Diagnostics.CodeAnalysis;

    public unsafe struct GitRebaseOptions
    {
        public uint Version;
        public int Quiet;
        public int InMemory;
        public byte* RewriteNotesRef;
        public GitMergeOptions MergeOptions;
        public GitCheckoutOptions CheckoutOptions;
        public delegate* unmanaged[Cdecl]<GitObjectID*, GitSignature*, GitSignature*, byte*, byte*, Git2.Tree*, nuint, Git2.Commit**, nint, int> CreateCommit;
        [SuppressMessage("Style", "IDE0044:Add readonly modifier")]
        private void* Reserved;
        public nint Payload;

        public GitRebaseOptions()
        {
            Version = 1;
            MergeOptions = new();
            CheckoutOptions = new();
        }
    }
}
