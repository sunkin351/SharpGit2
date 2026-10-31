using System.Diagnostics.CodeAnalysis;

#pragma warning disable CS0169

namespace SharpGit2Benchmarks.LibGit2.Native
{
    public unsafe struct GitBlobFilterOptions
    {
        public uint Version;
        public GitBlobFilterFlags Flags;
        [SuppressMessage("CodeQuality", "IDE0052:Remove unread private members", Justification = "This is a native padding field, reserved for future use")]
        private void* Reserved;
        public GitObjectID AttributeCommitId;

        public GitBlobFilterOptions()
        {
            Version = 1;
            Flags = GitBlobFilterFlags.CheckForBinary;
        }
    }
}

