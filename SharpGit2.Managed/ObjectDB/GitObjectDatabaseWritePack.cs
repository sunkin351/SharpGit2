namespace SharpGit2.Managed.ObjectDB;

public interface IGitObjectDatabaseWritePack : IDisposable
{
    IGitObjectDatabaseBackend Backend { get; }
    
    void Append(ReadOnlySpan<byte> data, GitIndexerProgress stats);

    void Commit(GitIndexerProgress stats);
}