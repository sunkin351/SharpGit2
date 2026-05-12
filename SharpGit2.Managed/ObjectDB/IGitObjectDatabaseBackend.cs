using System.Buffers;
using JetBrains.Annotations;

namespace SharpGit2.Managed.ObjectDB;

public delegate void GitIndexerProgressCallback(in GitIndexerProgress stats);

[PublicAPI]
public interface IGitObjectDatabaseBackend : IEnumerable<GitObjectID>, IDisposable
{
    public GitObjectDatabase Database { get; set; }
    
    public bool Refreshed { get; }
    
    bool TryRead(in GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type);

    bool TryReadPrefix(
        in GitObjectID prefix,
        ushort prefixLen,
        out GitObjectID id,
        IBufferWriter<byte> destination,
        out GitObjectType type);

    bool TryReadHeader(in GitObjectID id, out int size, out GitObjectType type);

    bool TryReadStream(in GitObjectID id, out GitObjectType type, out Stream stream);

    bool SupportsWriting { get; }
    void Write(in GitObjectID id, ReadOnlySpan<byte> objectData, GitObjectType type);
    
    bool SupportsStreamWriting { get; }
    Stream WriteStream(int sizeHint, GitObjectType type);

    bool Exists(in GitObjectID id);
    
    bool ExistsPrefix(in GitObjectID prefix, ushort prefixLen, out GitObjectID id);

    /// <summary>
    /// A backend with a refreshing mechanism exposes it through this member.
    /// Each call to <see cref="GitObjectDatabase.Refresh()"/> invokes it.
    /// </summary>
    void Refresh();

    IGitObjectDatabaseWritePack WritePack(GitObjectDatabase objectDB, GitIndexerProgressCallback progressCB);

    /// <summary>
    /// If the backend supports pack files, it can create a `multi-pack-index` file that indexes all objects
    /// across all the `.pack` files.
    /// </summary>
    void WriteMIDX(); // TODO: Figure out the exact casing for this method name

    /// <summary>
    /// Freshens an object that already exists, updating its last-used time. This happens when a write finds the
    /// object already present, so it is not written again. The implementation may update last-used timestamps.
    /// </summary>
    /// <param name="id">The object id of the object in question</param>
    void Freshen(in GitObjectID id);
}