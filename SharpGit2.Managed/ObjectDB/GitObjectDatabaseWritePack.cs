namespace SharpGit2.Managed.ObjectDB;

public interface IGitObjectDatabaseWritePack : IDisposable
{
    IGitObjectDatabaseBackend Backend { get; }
    
    void Append(ReadOnlySpan<byte> data, GitIndexerProgress stats, CancellationToken cancellationToken = default);

    void Commit(GitIndexerProgress stats, CancellationToken cancellationToken = default);
}