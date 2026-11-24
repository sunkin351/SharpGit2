#pragma warning disable CS0169

namespace SharpGit2.Benchmarks.LibGit2.Native
{
    using System.Diagnostics.CodeAnalysis;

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

