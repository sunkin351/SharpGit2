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

internal struct PackChainElement
{
    public long Offset;
    public long Size;
    public GitObjectType Type;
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