using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using CommunityToolkit.HighPerformance.Buffers;
using JetBrains.Annotations;
using Mono.Unix.Native;
using SharpGit2.Managed.Cache;
using SharpGit2.Managed.CommitGraph;
using SharpGit2.Managed.Filter;
using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.ObjectDB;

internal enum GitObjectDatabaseCapabilities
{
    FromOwner = -1,
}

public struct GitRawObject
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

    internal static int LoosePriority { get; set; } = 1;
    internal static int PackedPriority { get; set; } = 2;
    
    private readonly Lock Lock = new();

    internal readonly GitObjectIDType Options_OID_Type;

    private readonly List<BackendInternal> _backends = [];

    private readonly GitCache _ownCache = new();
    private GitCommitGraph? _cgraph;
    private bool _doFsync;

    public GitObjectDatabase(GitObjectIDType type = GitObjectIDType.Default)
    {
        Debug.Assert(type != default);

        this.Options_OID_Type = type;
    }

    public GitObjectDatabase(string objectsDir, GitObjectIDType type = GitObjectIDType.Default) : this(type)
    {
        this.AddDefaultBackends(objectsDir, false, 0);
    }

    public void Dispose()
    {
        throw new NotImplementedException();
    }

    public void AddDiskAlternate(string alt)
    {
        this.AddDefaultBackends(alt, true, 0);
    }

    public static GitObjectDatabase Open(string objectsDirectory, GitObjectIDType oidType = GitObjectIDType.Default)
    {
        return new GitObjectDatabase(objectsDirectory, oidType);
    }

    internal void SetCaps(GitObjectDatabaseCapabilities caps)
    {
        throw new NotImplementedException();
    }

    internal void AddDefaultBackends(string objectsDir, bool asAlternates, int alternateDepth)
    {
        ulong inode = 0;
        if (!OperatingSystem.IsWindows())
        {
            Stat stat;
            try
            {
                FileSystemHelpers.p_stat(objectsDir, out stat, true);
            }
            catch (Exception e)
            {
                if (asAlternates)
                {
                    // TODO: Warn
                    return;
                }
                
                throw new GitObjectDatabaseException($"Failed to load object database in '{objectsDir}'!", e);
            }

            inode = stat.st_ino;

            lock (this.Lock)
            {
                int count = _backends.Count;

                for (int i = 0; i < count; ++i)
                {
                    if (_backends[i].DiskINode == inode)
                        return; // backend has already been added
                }
            }
        }

        GitObjectDatabaseLooseBackendFlags looseFlags = default;
        if (this._doFsync)
            looseFlags |= GitObjectDatabaseLooseBackendFlags.FSync;
        
        var looseBackend = LooseBackend(objectsDir, new GitObjectDatabaseLooseBackendOptions() { Flags = looseFlags, ObjectIdType = this.Options_OID_Type });
        this.AddBackendInternal(looseBackend, LoosePriority, asAlternates, inode);

        var packBackend = PackBackend(objectsDir, new GitObjectDatabasePackBackendOptions() { ObjectIdType = this.Options_OID_Type });
        this.AddBackendInternal(packBackend, PackedPriority, asAlternates, inode);

        lock (this.Lock)
        {
            _cgraph ??= new GitCommitGraph(objectsDir, false, this.Options_OID_Type);
        }
        
        LoadAlternates(objectsDir, alternateDepth);
    }

    public void AddBackend(IGitObjectDatabaseBackend backend, int priority)
    {
        AddBackendInternal(backend, priority, false, 0);
    }

    public void AddAlternate(IGitObjectDatabaseBackend backend, int priority)
    {
        AddBackendInternal(backend, priority, true, 0);
    }

    private void AddBackendInternal(IGitObjectDatabaseBackend backend, int priority, bool isAlternate, ulong diskINode)
    {
        var bi = new BackendInternal()
        {
            Backend = backend, DiskINode = diskINode, IsAlternate = isAlternate, Priority = priority
        };

        lock (this.Lock)
        {
            _backends.Add(bi);
            _backends.Sort();

            backend.Database = this;
        }
    }

    internal GitOdbObject? Read(in GitObjectID id)
    {
        if (id.IsZero)
            return null;

        throw new NotImplementedException();
    }

    public GitOdbObject? Read(in GitObjectID id, ushort prefixLength)
    {
        throw new NotImplementedException();
    }

    public (int length, GitObjectType type) ReadHeader(in GitObjectID id)
    {
        throw new NotImplementedException();
    }

    public bool Exists(in GitObjectID id)
    {
        throw new NotImplementedException();
    }

    public bool Exists(in GitObjectID id, GitObjectDatabaseLookupFlags flags)
    {
        throw new NotImplementedException();
    }

    public int Exists(in GitObjectID id, ushort prefixLength)
    {
        throw new NotImplementedException();
    }
    
    public int Exists(in GitObjectID id, ushort prefixLength, out GitObjectID foundId)
    {
        throw new NotImplementedException();
    }

    public void ExpandIDs(Span<GitObjectIDExpandStruct> Ids)
    {
        throw new NotImplementedException();
    }

    public void Refresh()
    {
        throw new NotImplementedException();
    }

    public IEnumerable<GitObjectID> Enumerate()
    {
        throw new NotImplementedException();
    }
    
    public GitObjectID Write(ReadOnlySpan<byte> objectData, GitObjectType type)
    {
        throw new NotImplementedException();
    }

    public GitOdbWriteStream OpenWriteStream(long size, GitObjectType objectType)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        
        throw new NotImplementedException();
    }

    public Stream OpenReadStream(in GitObjectID id, out GitObjectType objectType)
    {
        throw new NotImplementedException();
    }

    public IGitObjectDatabaseWritePack WritePack(Action<GitIndexerProgress> progressCallback)
    {
        throw new NotImplementedException();
    }

    public void WriteMultiPackIndex()
    {
        throw new NotImplementedException();
    }

    public int BackendCount => _backends.Count;

    public IGitObjectDatabaseBackend this[int index]
    {
        get
        {
            lock (this.Lock)
            {
                return _backends[index].Backend;
            }
        }
    }

    public void SetCommitGraph(GitCommitGraph graph)
    {
        lock (this.Lock)
        {
            _cgraph = graph;
        }
    }

    private bool ExistsOne(in GitObjectID id, bool onlyRefreshed)
    {
        lock (this.Lock)
        {
            foreach (var backendInternal in _backends)
            {
                var backend = backendInternal.Backend;
                
                if (onlyRefreshed && !backend.Refreshed)
                    continue;

                if (backend.Exists(in id))
                    return true;
            }

            return false;
        }
    }

    private void FreshenOne(in GitObjectID id, bool onlyRefreshed)
    {
        lock (this.Lock)
        {
            
        }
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

    internal static void ThrowIfMismatch(in GitObjectID expected, in GitObjectID actual)
    {
        if (!GitObjectID.Equals(in expected, in actual))
        {
            throw new GitObjectDatabaseException($"Object ID Mismatch, expected {expected.IdType} {expected}, computed {actual.IdType} {actual}"); // TODO: Find message to use here
        }
    }

    internal (GitObject? obj, int size, GitObjectType type) ReadHeaderOrObject(in GitObjectID id)
    {
        throw new NotImplementedException();
    }

    internal GitCommitGraphFile? GetCommitGraphFile()
    {
        lock (this.Lock)
        {
            return _cgraph.GetFile();
        }
    }

    internal void Freshen(in GitObjectID id)
    {
        throw new NotImplementedException();
    }

    public static GitObjectID Hash(ReadOnlySpan<byte> data, GitObjectType type, GitObjectIDType oidType = GitObjectIDType.SHA1)
    {
        Span<byte> buffer = stackalloc byte[32];
        int length = FormatObjectHeader(buffer, data.Length, type);

        using var hash = IncrementalHash.CreateHash(oidType.GetHashAlgorithmName());
        
        hash.AppendData(buffer.Slice(0, length));
        hash.AppendData(data);
        
        int written = hash.GetHashAndReset(buffer);

        return new GitObjectID(oidType, buffer.Slice(0, written));
    }

    public static GitObjectID Hash(string filePath, GitObjectType type, GitObjectIDType oidType = GitObjectIDType.SHA1)
    {
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);

        return HashFileStream(stream, type, oidType);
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

        var size = checked((int)file.Length);
        using var raw = new ArrayPoolBufferWriter<byte>(size);

        var readLength = file.ReadAtLeast(raw.GetSpan(size), size, false);
        raw.Advance(readLength);

        using var post = new ArrayPoolBufferWriter<byte>(size);
        
        filters.ApplyToBuffer(raw.WrittenSpan, post);
        
        return Hash(post.WrittenSpan, objectType, oidType);
    }

    internal static GitObjectID HashLink(string path, GitObjectIDType type)
    {
        FileSystemHelpers.p_lstat(path, out var stat, true);

        int size = checked((int)(uint)stat.st_size);
        
        if ((stat.st_mode & FilePermissions.S_IFMT) == FilePermissions.S_IFLNK)
        {
            Span<byte> buffer = size <= 256 ?  stackalloc byte[256] : new byte[size];
            try
            {
                FileSystemHelpers.p_readlink(path, buffer, out int written, true);
                
                buffer = buffer.Slice(0, written);
            }
            catch (Exception e)
            {
                if (e is ArgumentException)
                    throw;
                
                throw new GitOSException($"Failed to read symlink data for '{path}'!", e);
            }

            return Hash(buffer, GitObjectType.Blob, type);
        }
        else
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

            return HashFileStream(stream, GitObjectType.Blob, type);
        }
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
        if (alternateDepth > Constants.AlternatesMaxDepth)
            return;

        var alternatesPath = Path.Combine(objectsDir, "info/alternates");

        if (!Path.Exists(alternatesPath))
            return;

        using var reader = new StreamReader(alternatesPath);

        string? alternate;
        while ((alternate = reader.ReadLine()) != null)
        {
            if (alternate.Length == 0 || alternate[0] == '#')
                continue;

            if (alternate[0] == '.')
            {
                alternate = Path.GetFullPath(alternate, objectsDir);
            }
            
            this.AddDefaultBackends(alternate, true, alternateDepth + 1);
        }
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
    
    private struct BackendInternal : IComparable<BackendInternal>
    {
        public IGitObjectDatabaseBackend Backend;
        public int Priority;
        public bool IsAlternate;
        public ulong DiskINode;

        public int CompareTo(BackendInternal other)
        {
            return this.Priority == other.Priority
                ? this.IsAlternate.CompareTo(other.IsAlternate)
                : this.Priority.CompareTo(other.Priority);
        }
    }
}

/// <summary>
/// Flags for controlling the behavior of Object Database lookup operations
/// </summary>
[Flags]
public enum GitObjectDatabaseLookupFlags
{
    /// <summary>
    /// Skips <see cref="GitObjectDatabase.Refresh()"/> when a lookup fails. This is useful for a batch of lookups for
    /// objects that may legitimately not exist. With this flag, you may want to call
    /// <see cref="GitObjectDatabase.Refresh()"/> yourself before processing a batch of objects.
    /// </summary>
    NoRefresh = 1
}