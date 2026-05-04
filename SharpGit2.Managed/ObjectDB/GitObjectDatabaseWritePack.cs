namespace SharpGit2.Managed.ObjectDB;

public interface IGitObjectDatabaseWritePack : IDisposable
{
    void Append(ReadOnlySpan<byte> data, in GitIndexerProgress stats);
    void Commit(in GitIndexerProgress stats);
}