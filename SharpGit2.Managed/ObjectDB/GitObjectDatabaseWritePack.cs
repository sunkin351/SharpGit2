namespace SharpGit2.Managed.ObjectDB;

/// <summary>
/// Receives a pack and stores it in an object database backend, from <see cref="GitObjectDatabase.WritePack(GitIndexerProgressCallback?)"/>.
/// </summary>
/// <remarks>
/// Send the pack data with <see cref="Append"/> as it arrives, then call <see cref="Commit"/>. Disposing without
/// committing discards the pack.
/// </remarks>
public interface IGitObjectDatabaseWritePack : IDisposable
{
    /// <summary>The backend the pack is written to.</summary>
    IGitObjectDatabaseBackend Backend { get; }
    
    /// <summary>Adds data of the pack.</summary>
    /// <param name="data">The next bytes of the pack.</param>
    /// <param name="stats">Receives the progress.</param>
    /// <param name="cancellationToken">Cancels the indexing.</param>
    void Append(ReadOnlySpan<byte> data, GitIndexerProgress stats, CancellationToken cancellationToken = default);

    /// <summary>Finishes the pack: resolves its deltas, checks it, and makes it available in the backend.</summary>
    /// <param name="stats">Receives the progress.</param>
    /// <param name="cancellationToken">Cancels the indexing.</param>
    void Commit(GitIndexerProgress stats, CancellationToken cancellationToken = default);
}