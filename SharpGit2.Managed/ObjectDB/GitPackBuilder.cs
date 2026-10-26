using System.Buffers;

namespace SharpGit2.Managed.ObjectDB;

public enum GitPackBuilderStage
{
    AddingObjects,
    Deltafication
}

public sealed class GitPackBuilder
{
    public GitPackBuilder(GitRepository repository)
    {
        throw new NotImplementedException();
    }

    public string Name { get; }

    public int ObjectCount { get; }

    public int WrittenObjects { get; }



    /// <summary>
    /// Sets how many threads are used for the delta search.
    /// </summary>
    /// <remarks>
    /// The default starts no threads at all. A value of 0 auto-detects the number of CPU cores.
    /// </remarks>
    /// <param name="threadCount">The number of threads to start</param>
    public void SetParallelism(uint threadCount)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Inserts a single object.
    /// </summary>
    /// <remarks>
    /// For the best pack, insert objects in recency order: commits first, then trees and blobs.
    /// </remarks>
    /// <param name="id">The ID of the object</param>
    /// <param name="name">The name of the object, may be null</param>
    public void Insert(in GitObjectID id, string? name)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Inserts a root tree object.
    /// </summary>
    /// <remarks>
    /// This adds the tree along with every tree and blob it references.
    /// </remarks>
    /// <param name="id">The ID of the tree object</param>
    /// <exception cref="NotImplementedException"></exception>
    public void InsertTree(in GitObjectID id)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Insert a commit object and it's referenced tree
    /// </summary>
    /// <remarks>
    /// This will add the commit, as well as the full tree it references
    /// </remarks>
    /// <param name="id">The ID of the commit object</param>
    public void InsertCommit(in GitObjectID id)
    {
        throw new NotImplementedException();
    }

    public void InsertWalk(GitRevWalk walk)
    {
        throw new NotImplementedException();
    }

    public void InsertRecursive(in GitObjectID id, string? name)
    {
        throw new NotImplementedException();
    }

    public void WriteTo(Stream stream)
    {
        throw new NotImplementedException();
    }

    public void WriteTo(IBufferWriter<byte> writer)
    {
        throw new NotImplementedException();
    }

    public void WriteTo(string filePath, UnixFileMode mode, GitIndexerProgressCallback progressCallback)
    {
        throw new NotImplementedException();
    }

    public IEnumerable<ReadOnlyMemory<byte>> EnumerateObjects()
    {
        throw new NotImplementedException();
    }

    public void SetCallbacks(Action<GitPackBuilderStage, uint, uint> progressCallback)
    {
        throw new NotImplementedException();
    }


    public void WriteTo(IGitObjectDatabaseWritePack writePack)
    {
        throw new NotImplementedException();
    }

    internal void Prepare()
    {
        throw new NotImplementedException();
    }
}