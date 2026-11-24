#pragma warning disable CS0169

namespace SharpGit2.Benchmarks.LibGit2.Native
{
    using System.Diagnostics.CodeAnalysis;

    public unsafe struct GitFilterOptions
    {
        public uint Version;
        public GitFilterFlags Flags;
        [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "This is a native padding field, reserved for future use")]
        [SuppressMessage("Style", "IDE0044:Add readonly modifier")]
        private void* Reserved;
        public GitObjectID AttributeCommitId;

        public GitFilterOptions()
        {
            Version = 1;
        }
    }
}
