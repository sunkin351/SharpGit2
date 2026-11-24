namespace SharpGit2.Benchmarks.LibGit2.Native
{
    using System.Runtime.InteropServices;

    /// <summary>
    /// An options structure for querying attributes.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct GitAttributeOptions
    {
        public uint Version;
        public GitAttributeCheckFlags Flags;
        private void* Reserved;
        public GitObjectID AttributeCommitID;

        public GitAttributeOptions()
        {
            Version = 1;
        }
    }
}
