using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using CommunityToolkit.HighPerformance.Buffers;
using JetBrains.Annotations;
using SharpGit2.Managed.Cache;
using SharpGit2.Managed.CommitGraph;
using SharpGit2.Managed.Filter;

namespace SharpGit2.Managed.ObjectDB;

internal enum GitObjectDatabaseCapabilities
{
    FromOwner = -1,
}

internal struct GitRawObject
{
    public GitObjectType Type;
    public byte[] Data; // TODO: Figure out a better buffering scheme

    public GitObjectID HashObject(GitObjectIDType type)
    {
        Span<byte> buffer = stackalloc byte[32];
        int length = GitObjectDatabase.FormatObjectHeader(buffer, this.Data.Length, this.Type);

        using var hash = IncrementalHash.CreateHash(type.GetHashAlgorithmName());
        
        hash.AppendData(buffer.Slice(0, length));
        hash.AppendData(this.Data);

        int written = hash.GetHashAndReset(buffer);

        return new GitObjectID(type, buffer.Slice(0, written));
    }
}

[PublicAPI]
public sealed class GitObjectDatabase : IDisposable
{
    internal static bool StrictHashVerification { get; set; } = true;
    
    private readonly Lock Lock = new();

    internal readonly GitObjectIDType Options_OID_Type;

    private readonly List<BackendInternal> _backends = [];

    private readonly GitCache _ownCache;
    private readonly GitCommitGraph _cgraph;
    private bool _doFsync;

    internal GitObjectDatabase(GitObjectIDType type)
    {
        Debug.Assert(type != default);

        Options_OID_Type = type;
    }

    public void Dispose()
    {
        throw new NotImplementedException();
    }

    public void AddDiskAlternate(string alt)
    {
        throw new NotImplementedException();
    }

    internal void SetCaps(GitObjectDatabaseCapabilities caps)
    {
        throw new NotImplementedException();
    }

    internal void AddDefaultBackends(string objectsDir, bool asAlternates, int alternateDepth)
    {
        throw new NotImplementedException();
    }

    internal GitOdbObject? Read(in GitObjectID id)
    {
        if (id.IsZero)
            return null;

        throw new NotImplementedException();
    }

    private GitOdbObject? ReadSingle(in GitObjectID id, bool onlyRefreshed)
    {
        GitRawObject rawObject = default;

        bool found = !onlyRefreshed && ReadHardcoded(ref rawObject, in id);

        using var buffer = new ArrayPoolBufferWriter<byte>();

        if (!found)
        {
            lock (this.Lock)
            {
                for (int i = 0; i < _backends.Count; ++i)
                {
                    var backend = _backends[i].Backend;

                    if (backend.TryRead(in id, buffer, out var objectType))
                    {
                        rawObject.Type = objectType;
                        found = true;
                        break;
                    }
                }
            }

            if (!found)
            {
                return null;
            }
        }

        if (StrictHashVerification)
        {
            var hashedId = Hash(buffer.WrittenSpan, rawObject.Type, this.Options_OID_Type);

            if (!GitObjectID.Equals(in id, in hashedId))
            {
                throw ExceptionForIdMismatch(in id, in hashedId);
            }
        }

        rawObject.Data = buffer.WrittenSpan.ToArray();

        return new GitOdbObject(in id, in rawObject);
    }
    
    internal static int FormatObjectHeader(Span<byte> header, long objectLength, GitObjectType type)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(objectLength);
        
        ReadOnlySpan<byte> typeString = type switch
        {
            GitObjectType.Commit => "commit"u8,
            GitObjectType.Tree => "tree"u8,
            GitObjectType.Blob => "blob"u8,
            GitObjectType.Tag => "tag"u8,
            _ => throw new GitObjectDatabaseException("Invalid object type!")
        };

        if (typeString.TryCopyTo(header) && (uint)typeString.Length < (uint)header.Length)
        {
            header[typeString.Length] = (byte)' ';

            if (objectLength.TryFormat(header.Slice(typeString.Length + 1), out int written, provider: CultureInfo.InvariantCulture))
            {
                int nullTerminatorIndex = typeString.Length + 1 + written;

                if ((uint)nullTerminatorIndex < (uint)header.Length)
                {
                    header[nullTerminatorIndex] = 0; // Header is null terminated
                    return nullTerminatorIndex + 1;
                }
            }
        }

        throw new GitObjectDatabaseException("Object header creation failed!");
    }

    internal static GitObjectID HashFileStream(FileStream file, GitObjectType objectType, GitObjectIDType oidType)
    {
        long fileLen = file.Length;

        Span<byte> buffer = stackalloc byte[32];
        int length = FormatObjectHeader(buffer, fileLen, objectType);

        using var hash = IncrementalHash.CreateHash(oidType.GetHashAlgorithmName());
        
        hash.AppendData(buffer.Slice(0, length));

        long total = 0;
        byte[] array = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            Span<byte> fileBuffer = array;

            int read;
            while ((read = file.Read(fileBuffer)) > 0)
            {
                hash.AppendData(fileBuffer[..read]);
                total += read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(array);
        }

        if (total != fileLen)
        {
            throw new GitOSException("Error reading file for hashing!");
        }
        
        int written = hash.GetHashAndReset(buffer);

        return new GitObjectID(oidType, buffer.Slice(0, written));
    }

    internal static GitObjectID HashFileStream(
        FileStream file,
        GitObjectType objectType,
        GitObjectIDType oidType,
        GitFilterList? filters)
    {
        if (filters == null)
            return HashFileStream(file, objectType, oidType);

        throw new NotImplementedException();
    }

    internal static GitObjectID HashLink(string path, GitObjectType type)
    {
        throw new NotImplementedException();
    }

    internal static void ThrowIfMismatch(in GitObjectID expected, in GitObjectID actual)
    {
        if (!GitObjectID.Equals(in expected, in actual))
        {
            throw new Git2Exception(""); // TODO: Find message to use here
        }
    }

    internal (GitObject? obj, int size, GitObjectType type) ReadHeaderOrObject(in GitObjectID id)
    {
        throw new NotImplementedException();
    }
    
    internal GitCommitGraphFile GetCommitGraphFile() => throw new NotImplementedException();

    internal void Freshen(in GitObjectID id)
    {
        throw new NotImplementedException();
    }

    internal static GitObjectID Hash(ReadOnlySpan<byte> data, GitObjectType type, GitObjectIDType oidType)
    {
        throw new NotImplementedException();
    }

    internal static GitObjectID Hash(string filePath, GitObjectType type, GitObjectIDType oidType)
    {
        throw new NotImplementedException();
    }

    public static IGitObjectDatabaseBackend LooseBackend(
        string objectsDir,
        in GitObjectDatabaseLooseBackendOptions options)
    {
        throw new NotImplementedException();
    }

    public static IGitObjectDatabaseBackend PackBackend(
        string objectsDir,
        in GitObjectDatabasePackBackendOptions options)
    {
        throw new NotImplementedException();
    }
    
    public static IGitObjectDatabaseBackend OnePackBackend(
        string indexFile,
        in GitObjectDatabasePackBackendOptions options)
    {
        throw new NotImplementedException();
    }

    internal GitObjectID Write(ReadOnlySpan<byte> objectData, GitObjectType type)
    {
        throw new NotImplementedException();
    }

    private struct BackendInternal
    {
        public IGitObjectDatabaseBackend Backend;
        public int Priority;
        public bool IsAlternate;
        public ulong DiskINode;
    }

    private GitObjectType ObjectTypeFast(in GitObjectID id)
    {
        throw new NotImplementedException();
    }

    private static GitObjectType HardcodedType(in GitObjectID id)
    {
        return GitObjectID.Equals(in id, in Constants.EmptyTreeSHA1) ? GitObjectType.Tree : GitObjectType.Invalid;
    }

    private static bool ReadHardcoded(ref GitRawObject raw, in GitObjectID id)
    {
        var type = HardcodedType(in id);
        if (type == GitObjectType.Invalid)
            return false;

        raw.Type = type;
        raw.Data = Array.Empty<byte>();
        return true;
    }

    private void LoadAlternates(string objectsDir, int alternateDepth)
    {
        throw new NotImplementedException();
    }

    private static void ThrowNullObjectID(string message)
    {
        throw new GitObjectDatabaseException($"odb: {message}: null object id cannot exist!");
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // I suspect the string interpolation will have a bunch of code bloat
    private static Exception ExceptionForIdMismatch(in GitObjectID expected, in GitObjectID actual)
    {
        return new GitObjectDatabaseException($"Object hash mismatch - expected {expected} but got {actual}");
    }
}