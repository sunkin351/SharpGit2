namespace SharpGit2.Managed.ObjectDB;

public interface IGitObjectDatabaseWritePack : IDisposable
{
    IGitObjectDatabaseBackend Backend { get; }
    
    void Append(ReadOnlySpan<byte> data, ref GitIndexerProgress stats);
    void Commit(ref GitIndexerProgress stats);
}