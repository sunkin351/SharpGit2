namespace SharpGit2.Managed.ObjectDB.Backends.Pack;

internal struct GitPackHeader
{
    public uint HeaderSignature;
    public uint HeaderVersion;
    public uint HeaderEntries;
}

internal struct GitPackIdxHeader
{
    public uint IdxSignature;
    public uint IdxVersion;
}

internal sealed class GitPackCacheEntry
{
    public long LastUsage;
    public volatile int RefCount;
    public GitRawObject Raw;
}

internal struct PackChainElement
{
    public long BaseKey;
    public long Offset;
    public long Size;
    public GitObjectType Type;
}

internal sealed class GitPackCache
{
    public readonly Lock Lock = new();
    public readonly Dictionary<long, GitPackCacheEntry> Entries = new();
    public long MemoryUsed;
    public long MemoryLimit = Constants.PackCacheMemoryLimit;
    public long UseCtr;
    
    public GitPackCacheEntry? Get(long offset)
    {
        lock (this.Lock)
        {
            if (this.Entries.TryGetValue(offset, out var entry))
            {
                Interlocked.Increment(ref entry.RefCount);
                return entry;
            }
        }

        return null;
    }

    public bool Add(long baseKey, GitRawObject rawObj)
    {
        var entry = new GitPackCacheEntry()
        {
            RefCount = 1,
            Raw = rawObj
        };

        lock (this.Lock)
        {
            if (this.Entries.TryAdd(baseKey, entry))
            {
                this.MemoryUsed += rawObj.Data.Length;
                return true;
            }

            return false;
        }
    }
}

internal struct GitPackEntry
{
    /// <summary>
    /// Formerly 'p'
    /// </summary>
    public GitPackFile PackFile;
    public long Offset;
    public GitObjectID Id;
}

internal static class GitPack
{
    internal static unsafe (bool exactMatch, uint index) LookupIdInternal(
        byte* oidLookup,
        int stride,
        uint lo,
        uint hi,
        ReadOnlySpan<byte> idPrefix)
    {
        while (lo < hi)
        {
            uint mi = (lo + hi) / 2;

            var current = new ReadOnlySpan<byte>(checked(oidLookup + (nuint)mi * (uint)stride), idPrefix.Length);
            int cmp = current.SequenceCompareTo(idPrefix);

            if (cmp == 0)
            {
                return (true, mi);
            }

            if (cmp > 0)
            {
                hi = mi;
            }
            else
            {
                lo = mi + 1;
            }
        }

        return (false, lo);
    }
}

internal sealed class GitMultiPackIndexEntry
{
    public GitObjectID Id;
    public long Offset;
    public int PackIndex;
}