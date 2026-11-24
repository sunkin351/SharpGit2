

namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitRemoteHead
    {
        public int Local;
        public GitObjectID OID;
        public GitObjectID LOID;
        public byte* Name;
        public byte* SymRefTarget;
    }
}
