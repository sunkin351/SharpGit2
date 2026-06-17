namespace SharpGit2.Managed.ObjectDB;

internal sealed class GitIndexer : IDisposable
{
    public GitIndexer(string prefix, UnixFileMode mode, GitObjectDatabase odb, GitIndexerProgressCallback progress)
        : this(prefix, GitObjectIDType.SHA1, mode, odb, progress)
    {
    }

    public GitIndexer(string prefix, GitObjectIDType oidType, UnixFileMode mode, GitObjectDatabase odb, GitIndexerProgressCallback progress)
    {
        throw new NotImplementedException();
    }
    
    public void Dispose()
    {
        throw new NotImplementedException();
    }

    public void Append(ReadOnlySpan<byte> data, ref GitIndexerProgress stats)
    {
        throw new NotImplementedException();
    }

    public void Commit(ref GitIndexerProgress stats)
    {
        throw new NotImplementedException();
    }
}