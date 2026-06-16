using System.Security.Cryptography;

namespace SharpGit2.Managed.ObjectDB;

public abstract class GitObjectDatabaseStream : Stream
{
    protected internal IGitObjectDatabaseBackend Backend { get; }
    protected internal GitObjectIDType ObjectIdType { get; }
    protected internal IncrementalHash HashContext { get; }

    protected internal readonly ulong DeclaredSize;
    protected internal ulong ReceivedBytes;

    protected GitObjectDatabaseStream(IGitObjectDatabaseBackend backend, GitObjectIDType type, ulong declaredSize)
    {
        this.Backend = backend;
        this.ObjectIdType = type;

        this.HashContext = type switch
        {
            GitObjectIDType.SHA1 => IncrementalHash.CreateHash(HashAlgorithmName.SHA1),
#if GIT_EXPERIMENTAL_SHA256
            GitObjectIDType.SHA256 => IncrementalHash.CreateHash(HashAlgorithmName.SHA256),
#endif
        };

        this.DeclaredSize = declaredSize;
    }

    /// <summary>
    /// Stores the stream's contents as an object with the ID given in <paramref name="oid"/>.
    /// </summary>
    /// <remarks>
    /// The method may be skipped in these cases:
    /// - an earlier error was raised by the `write` callback
    /// - the object named by <paramref name="oid"/> already exists in some backend, or
    /// - the number of bytes received does not match the size declared for the stream
    /// </remarks>
    /// <param name="oid"></param>
    protected internal virtual void FinalizeWrite(in GitObjectID oid)
    {
        throw new NotImplementedException($"{nameof(GitObjectDatabaseStream)}.{nameof(FinalizeWrite)}() was not overriden!");
    }
}