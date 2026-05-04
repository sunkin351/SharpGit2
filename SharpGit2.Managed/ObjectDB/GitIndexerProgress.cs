using JetBrains.Annotations;

namespace SharpGit2.Managed.ObjectDB;

[PublicAPI]
public struct GitIndexerProgress
{
    public uint TotalObjects;
    public uint IndexedObjects;
    public uint ReceivedObjects;
    public uint LocalObjects;
    public uint TotalDeltas;
    public uint IndexedDeltas;
    public ulong ReceivedBytes;
}