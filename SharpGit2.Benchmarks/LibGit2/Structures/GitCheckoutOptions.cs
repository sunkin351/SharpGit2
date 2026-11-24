namespace SharpGit2.Benchmarks.LibGit2.Native
{
    using System.Runtime.InteropServices;

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct GitCheckoutOptions
    {
        public uint Version;
        public GitCheckoutStrategyFlags CheckoutStrategy;
        public int DisableFilters;
        public uint DirectoryMode;
        public uint FileMode;
        public int FileOpenFlags;
        public GitCheckoutNotifyFlags NotifyFlags;
        public delegate* unmanaged[Cdecl]<GitCheckoutNotifyFlags, byte*, GitDiffFile*, GitDiffFile*, GitDiffFile*, nint, int> NotifyCallback;
        public nint NotifyPayload;
        public delegate* unmanaged[Cdecl]<byte*, nuint, nuint, nint, void> ProgressCallback;
        public nint ProgressPayload;
        public GitStringArray Paths;
        public Git2.Tree* Baseline;
        public Git2.Index* BaselineIndex;
        public byte* TargetDirectory;
        public byte* AncestorLabel;
        public byte* OurLabel;
        public byte* TheirLabel;
        public delegate* unmanaged[Cdecl]<GitCheckoutPerformanceData*, nint, void> PerfDataCallback;
        public nint PerfDataPayload;

        public GitCheckoutOptions()
        {
            Version = 1;
            CheckoutStrategy = GitCheckoutStrategyFlags.Safe;
        }
    }
}
