using System.Buffers;
using System.Collections;

namespace SharpGit2.Managed.ObjectDB.Backends.Loose;

internal sealed class GitOdbLooseBackend : IGitObjectDatabaseBackend
{
    public GitOdbLooseBackend(string objectsDir, in GitObjectDatabaseLooseBackendOptions options)
    {
        throw new NotImplementedException();
    }
    
    public void Dispose()
    {
        throw new NotImplementedException();
    }

    public IEnumerator<GitObjectID> GetEnumerator()
    {
        throw new NotImplementedException();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return this.GetEnumerator();
    }

    public GitObjectDatabase Database { get; set; }
    public GitOdbBackendSupportedOperations SupportedOperations { get; }
    
    public bool TryRead(in GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type)
    {
        throw new NotImplementedException();
    }

    public GitOdbPrefixResult TryReadPrefix(in GitObjectID prefix, ushort prefixLen, out GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type)
    {
        throw new NotImplementedException();
    }

    public bool TryReadHeader(in GitObjectID id, out long size, out GitObjectType type)
    {
        throw new NotImplementedException();
    }

    public GitOdbPrefixResult TryReadHeaderPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId, out long size, out GitObjectType type)
    {
        throw new NotImplementedException();
    }

    public bool TryReadStream(in GitObjectID id, out GitObjectType type, out Stream stream)
    {
        throw new NotImplementedException();
    }

    public void Write(in GitObjectID id, ReadOnlySpan<byte> objectData, GitObjectType type)
    {
        throw new NotImplementedException();
    }

    public GitOdbStream WriteStream(long sizeHint, GitObjectType type)
    {
        throw new NotImplementedException();
    }

    public bool Exists(in GitObjectID id)
    {
        throw new NotImplementedException();
    }

    public GitOdbPrefixResult ExistsPrefix(in GitObjectID prefixId, ushort prefixLen, out GitObjectID id)
    {
        throw new NotImplementedException();
    }

    public void Refresh()
    {
        throw new NotImplementedException();
    }

    public IGitObjectDatabaseWritePack WritePack(GitObjectDatabase objectDatabase, GitIndexerProgressCallback progressCallback)
    {
        throw new NotImplementedException();
    }

    public void WriteMultiPackIndex()
    {
        throw new NotImplementedException();
    }

    public bool Freshen(in GitObjectID id)
    {
        throw new NotImplementedException();
    }
}