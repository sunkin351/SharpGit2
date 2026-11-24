namespace SharpGit2.Benchmarks.LibGit2.Native;

using System.Runtime.CompilerServices;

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
