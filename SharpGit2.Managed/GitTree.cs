using System.Buffers;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using CommunityToolkit.HighPerformance;
using CommunityToolkit.HighPerformance.Buffers;
using JetBrains.Annotations;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB;

using Mono.Unix.Native;

namespace SharpGit2.Managed;

public sealed class GitTree : GitObject
{
    internal const FilePermissions S_IFGITLINK = (FilePermissions)0xE000;
    
    private GitOdbObject _odbObject;
    private Dictionary<string, GitTreeEntry>? _nameLookup;
    private ValueList<GitTreeEntry> _entryList = new();

    internal override GitObjectType ObjectType => GitObjectType.Tree;

    internal override int ObjectSize => throw new NotImplementedException();

    internal GitTree(in GitObjectID oid, GitRepository repository) : base(in oid, repository)
    {
    }

    public GitTreeEntry GetEntryByPath(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        
        if (path.StartsWith('/'))
            throw new ArgumentException("Path may not start with '/'!");

        return this.GetEntryByPath(path, path);
    }

    private GitTreeEntry GetEntryByPath(ReadOnlySpan<char> path, string originalPath)
    {
        if (this._nameLookup is null or { Count: 0 })
            goto EntryDoesNotExist;

        var lookup = this._nameLookup.GetAlternateLookup<ReadOnlySpan<char>>();

        int idx = path.IndexOf('/');
        ReadOnlySpan<char> name = idx < 0 ? path : path.Slice(0, idx);

        if (!lookup.TryGetValue(name, out var entry))
        {
            goto EntryDoesNotExist;
        }

        if (idx < 0) // Nothing left in the path
        {
            return entry;
        }

        if (!entry.IsTree)
        {
            throw new Git2Exception($"The path up to '{name}' exists, but is not a tree!");
        }
        
        var nextPath = path[(idx + 1)..];

        if (nextPath.IsEmpty)
            return entry;

        return this.Repository.Objects.LookupTree(in entry.Oid).GetEntryByPath(nextPath, originalPath);
        
    EntryDoesNotExist:
        throw new Git2Exception($"The path '{originalPath}' does not exist in the given tree!");
    }

    public void Walk(GitTreeWalkMode mode, Action<string, GitTreeEntry> callback)
    {
        
    }

    public int EntryCount => _entryList.Count;
    
    public GitTreeEntry this[int index] => _entryList[index];

    public GitTreeEntry this[string name]
    {
        get
        {
            ArgumentException.ThrowIfNullOrEmpty(name);

            return _nameLookup?[name] ?? throw new KeyNotFoundException();
        }
    }

    public GitTreeEntry? GetById(in GitObjectID id)
    {
        for (int i = 0; i < _entryList.Count; ++i)
        {
            var entry = _entryList[i];

            if (GitObjectID.Equals(in entry.Oid, in id))
            {
                return entry;
            }
        }

        return null;
    }

    public GitTreeEntry? GetByName(string name)
    {
        if (string.IsNullOrEmpty(name))
            return null;

        GitTreeEntry? entry = null;
        _nameLookup?.TryGetValue(name, out entry); // Failing here just means we return null anyway
        return entry;
    }

    internal void WriteIndex(ref GitObjectID oid, GitIndex index, GitRepository repo)
    {
        // Writing the tree index isn't implemented yet.
        throw new NotImplementedException();
    }

    [PublicAPI]
    public sealed class Builder
    {
        public GitRepository Repository { get; }
        private Dictionary<string, GitTreeEntry> Map;
        private StringBuilder WriteCache;

        public Builder(GitRepository repo, GitTree? source = null)
        {
            ArgumentNullException.ThrowIfNull(repo);
            
            this.Repository = repo;
            this.Map = new(8);

            if (source is { _nameLookup.Count: > 0 })
            {
                foreach (var entry in source._nameLookup.Values)
                {
                    this.Insert(entry.FileName, in entry.Oid, (GitFileMode)entry.FileModeRaw);
                }
            }
        }

        public GitTreeEntry Insert(string filename, in GitObjectID id, GitFileMode mode)
        {
            CheckEntry(this.Repository, filename, in id, mode);

            var entry = new GitTreeEntry(filename, in id, (FilePermissions)mode);
            this.Map[filename] = entry;

            return entry;
        }
        
        internal GitTreeEntry? Get(string filename) => this.Map.TryGetValue(filename, out var value) ? value : null;

        internal bool Remove(string filename) => this.Map.Remove(filename);

        public GitObjectID Write()
        {
            throw new NotImplementedException();
        }

        public void RemoveAll(Func<GitTreeEntry, bool> shouldRemovePredicate)
        {
            // Dictionary enumeration will throw if the collection is modified during enumeration.
            // Save the keys we want removed and remove them after we're done finding everything.
            List<string> toRemove = [];
            
            foreach (var pair in this.Map)
            {
                if (shouldRemovePredicate(pair.Value))
                {
                    toRemove.Add(pair.Key);
                }
            }

            foreach (var key in toRemove)
            {
                this.Map.Remove(key);
            }
        }

        public void Clear()
        {
            this.Map.Clear();
        }

        private void WriteToBuffer(IBufferWriter<byte> buffer)
        {
            var oidSize = this.Repository.ObjectIdType.HashSize;

            var entryCount = this.Map.Count;

            foreach (var entry in this.Map.Values.Order())
            {
                // Write the raw file mode in octal format
                uint value = (uint)entry.FileModeRaw;
                
                Span<byte> span = buffer.GetSpan(12);

                int length = 0;
                do
                {
                    span[length++] = (byte) (48UL /*0x30*/ + (value & 7UL));
                    value >>= 3;
                }
                while (value != 0UL);
                
                span.Slice(0, length).Reverse();
                span[length++] = (byte)' ';

                var maxNameLen = Encoding.UTF8.GetMaxByteCount(entry.FileName.Length);

                if (span.Length - length < maxNameLen + 1)
                {
                    buffer.Advance(length);
                    length = 0;
                    span = buffer.GetSpan(maxNameLen + 1);
                }

                length += Encoding.UTF8.GetBytes(entry.FileName, span.Slice(length));

                span[length++] = 0;
                
                ReadOnlySpan<byte> oidSpan = ((ReadOnlySpan<byte>)entry.Oid.Id).Slice(0, oidSize);
                if (oidSpan.TryCopyTo(span.Slice(length)))
                {
                    buffer.Advance(length + oidSize);
                }
                else
                {
                    buffer.Advance(length);

                    span = buffer.GetSpan(oidSpan.Length);
                    
                    oidSpan.CopyTo(span);
                    
                    buffer.Advance(oidSpan.Length);
                }
            }
        }
    }

    internal static void WriteTree(
        GitRepository repository,
        GitIndex index,
        string directoryName,
        nuint start,
        IBuffer<byte> sharedBuffer)
    {
        var entryCount = index.EntryCount;
        
        var builder = new Builder(repository);

        
        

        static int FindNextDir(string directoryName, GitIndex index, int start)
        {
            int entryCount = index.EntryCount, i = start;
            for (; i < entryCount; ++i)
            {
                var entry = index[i];
                var entryPath = entry.Path;

                if (!entryPath.StartsWith(directoryName, StringComparison.Ordinal)
                    || (directoryName.Length > 0 && ((uint)directoryName.Length >= (uint)entryPath.Length || entryPath[directoryName.Length] != '/')))
                {
                    break;
                }
            }

            return i;
        }
    }

    internal override void Parse(ReadOnlySpan<byte> data, GitObjectIDType oidType)
    {
        int oidSize = oidType.HashSize;

        this._odbObject = null!;
        
        var entries = this._nameLookup;
        
        if (entries is null)
        {
            entries = new(StringComparer.OrdinalIgnoreCase);
            this._nameLookup = entries;
        }
        else
        {
            entries.Clear();
        }

        while (!data.IsEmpty)
        {
            ushort mode = ParseMode(ref data);

            if (data.IsEmpty || data[0] != ' ')
                throw GetTreeParseException("Missing space after file mode!");

            data = data.Slice(1);

            int nullIdx = data.IndexOf((byte)0);
            
            if (nullIdx < 0)
                throw GetTreeParseException("Object is corrupted!");

            if (nullIdx is 0 or > ushort.MaxValue)
                throw GetTreeParseException("Can't parse filename!");

            string fileName = Encoding.UTF8.GetString(data[..nullIdx]);

            data = data.Slice(nullIdx + 1);

            if (data.Length < oidSize)
                throw GetTreeParseException("Can't parse OID!");

            var entry = new GitTreeEntry(fileName, new GitObjectID(oidType, data[..oidSize]), (FilePermissions)mode);

            data = data.Slice(oidSize);
            
            entries.Add(entry.FileName, entry);
            _entryList.Add(entry);
        }

        _entryList.TrimExcess();
        entries.TrimExcess();
    }

    internal override void Parse(GitOdbObject obj, GitObjectIDType oidType)
    {
        Debug.Assert(GitObjectID.Equals(in this.Oid, in obj.Oid));
        
        this.Parse(obj.RawObject.Data, oidType);
        this._odbObject = obj;
    }

    private static ushort ParseMode(ref ReadOnlySpan<byte> buffer)
    {
        var span = buffer;

        if (span.IsEmpty || Utilities.IsSpace(span[0]))
            goto fail;
        
        if (!Utilities.TryParseInt32(span, out var mode, out int consumed, 8))
            goto fail;

        if (unchecked((uint)mode) > ushort.MaxValue)
            goto fail;

        buffer = span.Slice(consumed);
        return (ushort)mode;

    fail:
        throw GetTreeParseException("Can't parse file mode!");
    }

    private static bool IsValidFileMode(GitFileMode mode)
    {
        return mode is GitFileMode.Tree or GitFileMode.Blob or GitFileMode.BlobExecutable or GitFileMode.Link
            or GitFileMode.Commit;
    }

    private static bool IsValidEntryName(GitRepository repo, string filename)
    {
        const GitPath.ValidationFlags flags =
            GitPath.ValidationFlags.RejectTraversal | GitPath.ValidationFlags.RejectDotGit | GitPath.ValidationFlags.RejectSlash;
        
        return !string.IsNullOrEmpty(filename)
            && GitPath.PathStringIsValid(repo, filename, 0, flags);
    }

    private static void CheckEntry(GitRepository repo, string filename, in GitObjectID id, GitFileMode filemode)
    {
        if (!IsValidFileMode(filemode))
            throw GetTreeInsertException("Invalid file mode for file!");
        
        if (!IsValidEntryName(repo, filename))
            throw GetTreeInsertException("Invalid entry name for a tree entry!");

        if (id.IsZero)
            throw GetTreeInsertException("Invalid Null OID!");
        
        if (filemode != GitFileMode.Commit
            && !repo.IsValidObjectId(in id, filemode switch {
                GitFileMode.Tree => GitObjectType.Tree,
                _ => GitObjectType.Blob
            }))
        {
            throw GetTreeInsertException("Invalid Object Specified!");
        }
    }

    private static Exception GetTreeParseException(string reason)
    {
        return new GitObjectDatabaseException("Failed to parse tree: " + reason);
    }

    private static Exception GetTreeInsertException(string reason)
    {
        return new GitObjectDatabaseException("Failed to insert entry: " + reason);
    }
}

public enum GitTreeWalkMode
{
    Pre = 0,
    Post
}

[PublicAPI]
public sealed class GitTreeEntry : IComparable<GitTreeEntry>
{
    public string FileName { get; }
    public FilePermissions FileModeRaw { get; }
    
    internal readonly GitObjectID Oid;
    
    internal GitTreeEntry(string filename, in GitObjectID id, FilePermissions fileMode)
    {
        this.FileName = filename;
        this.Oid = id;
        this.FileModeRaw = fileMode;
    }

    public bool IsSubmodule => (this.FileModeRaw & FilePermissions.S_IFMT) == GitTree.S_IFGITLINK;

    public bool IsTree => (this.FileModeRaw & FilePermissions.S_IFMT) == FilePermissions.S_IFDIR;
    
    public ref readonly GitObjectID ObjectId => ref Oid;

    public GitObjectType Type
    {
        get
        {
            var fileMode = this.FileModeRaw;
            return (fileMode & FilePermissions.S_IFMT) == GitTree.S_IFGITLINK
                ? GitObjectType.Commit
                : ((fileMode & FilePermissions.S_IFMT) == FilePermissions.S_IFDIR
                    ? GitObjectType.Tree
                    : GitObjectType.Blob);
        }
    }

    public GitFileMode FileMode => NormalizeFileMode((ushort)this.FileMode);

    public int CompareTo(GitTreeEntry? other)
    {
        return GitPath.ComparePaths(this.FileName, this.IsTree, other!.FileName, other.IsTree, true);
    }

    public GitObject ToObject(GitRepository repo)
    {
        return repo.Objects.Lookup(in this.Oid, GitObjectType.Any);
    }
    
    private static GitFileMode NormalizeFileMode(ushort mode)
    {
        var modeType = mode & 0xf000;
        
        if (modeType == (int)GitFileMode.Tree)
            return GitFileMode.Tree;

        const UnixFileMode executePerms =
            UnixFileMode.GroupExecute | UnixFileMode.OtherExecute | UnixFileMode.UserExecute;

        if (((UnixFileMode)mode & executePerms) != 0)
            return GitFileMode.BlobExecutable;

        if (modeType == (int)GitFileMode.Commit)
            return GitFileMode.Commit;
        
        if (modeType == (int)GitFileMode.Link)
            return GitFileMode.Link;

        return GitFileMode.Blob;
    }

}