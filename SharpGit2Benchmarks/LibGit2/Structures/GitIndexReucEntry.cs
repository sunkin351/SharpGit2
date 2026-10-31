using System.Runtime.CompilerServices;

namespace SharpGit2Benchmarks.LibGit2.Native;

public unsafe struct GitIndexReucEntry
{
    public ModeArray Mode;
    public ObjectIDArray ObjectID;
    public byte* Path;

    [InlineArray(3)]
    public struct ModeArray
    {
        public uint Element;
    }

    [InlineArray(3)]
    public struct ObjectIDArray
    {
        public GitObjectID Element;
    }
}
