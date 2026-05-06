using JetBrains.Annotations;

namespace SharpGit2.Managed.Index;

[Flags, PublicAPI]
public enum GitIndexCapabilities
{
    FromOwner = -1,

    IgnoreCase = 1,
    NoFileMode = 2,
    NoSymlinks = 4,
}

[PublicAPI]
public sealed class GitIndex : IDisposable
{
    internal string IndexFilePath;
    internal DateTime Timestamp;
    internal GitObjectID.IdByteArray Checksum;
    
    internal List<GitIndexEntry> Entries;
    internal Dictionary<GitIndexEntry, GitIndexEntry> EntriesMap;
    
    internal List<GitIndexEntry> Deleted;
    internal volatile int Readers;

    internal GitObjectIDType OidType;
    
    internal bool OnDisk;
    internal bool IgnoreCase;
    internal bool DistrustFilemode;
    internal bool NoSymlinks;
    internal bool Dirty;

    internal GitTreeCache? Tree;

    internal List<object> Names;
    internal List<object> Reuc;

    internal Func<object, object, int> EntriesComparePath;
    internal Func<object, object, int> EntriesSearch;
    internal Func<object, object, int> EntriesSearchPath;
    internal Func<object, object, int> ReucSearch;

    internal uint Version;
    
    internal GitIndex(string path, GitObjectIDType type)
    {
        throw new NotImplementedException();
    }

    public int EntryCount => throw new NotImplementedException();

    public void Dispose()
    {
        throw new NotImplementedException();
    }

    public ref readonly GitIndexEntry this[int index]
    {
        get
        {
            throw new NotImplementedException();
        }
    }

    internal int FindPosition(string path, int stage)
    {
        // Finds the position of an entry in the index
        throw new NotImplementedException();
    }

    internal void SetCapabilities(GitIndexCapabilities capabilities)
    {
        throw new NotImplementedException();
    }

    public bool TryGetByPath(string path, int stage, out GitIndexEntry entry)
    {
        throw new NotImplementedException();
    }

    public bool HasConflicts()
    {
        throw new NotImplementedException();
    }

    public void SetIgnoreCase(bool ignoreCaseValue)
    {
        throw new NotImplementedException();
    }
}

[PublicAPI]
public sealed class GitIndexEntry
{
    public DateTime CreationTime;
    public DateTime ModifiedTime;

    public uint Device;
    public uint INode;
    public uint Mode;
    public uint Uid;
    public uint Gid;
    public uint FileSize;
    
    public GitObjectID Id;

    public ushort Flags;
    public ushort FlagsExtended;

    public string Path;
}