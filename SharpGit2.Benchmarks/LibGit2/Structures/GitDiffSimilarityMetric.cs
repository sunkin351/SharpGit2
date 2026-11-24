namespace SharpGit2.Benchmarks.LibGit2.Native
{
    /// <summary>
    /// Pluggable Similarity Metric
    /// </summary>
    public unsafe struct GitDiffSimilarityMetric
    {
        public delegate* unmanaged[Cdecl]<void**, GitDiffFile*, byte*, nint, int> File;
        public delegate* unmanaged[Cdecl]<void**, GitDiffFile*, byte*, nuint, nint, int> Buffer;
        public delegate* unmanaged[Cdecl]<void*, nint, void> Free;
        public delegate* unmanaged[Cdecl]<int*, void*, void*, nint, int> Similarity;
        public nint Payload;
    }
}
