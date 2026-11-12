using System.Diagnostics.CodeAnalysis;

namespace SharpGit2.Managed.ReferenceDB.RefTable;

/// <summary>
/// The generic interface for walking over reftable data.
/// </summary>
/// <remarks>
/// Dispose iterators: table iterators hold a reference to their table, which keeps its file mapped.
/// </remarks>
internal abstract class ReftableIterator : IDisposable
{
    /// <summary>Releases the iterator's resources.</summary>
    public virtual void Dispose()
    {
    }

    /// <summary>
    /// Positions the iterator so that <see cref="Next"/> yields the wanted record if it exists, else the first record
    /// after it. A missing record isn't an error.
    /// </summary>
    public abstract void Seek(ReftableRecord want);

    /// <summary>Yields the next record and advances; false once the iterator is exhausted.</summary>
    public abstract bool Next([NotNullWhen(true)] out ReftableRecord? record);

    /// <summary>Positions the iterator at the ref with the given name.</summary>
    public void SeekRef(string name) => this.Seek(new ReftableRefRecord { RefName = name });

    /// <summary>Reads the next ref record.</summary>
    public bool NextRef([NotNullWhen(true)] out ReftableRefRecord? record)
    {
        if (!this.Next(out var next))
        {
            record = null;
            return false;
        }

        record = next as ReftableRefRecord ?? throw ReftableException.Api("reading a ref record from a log iterator");
        return true;
    }

    /// <summary>
    /// Positions the iterator at the log record with the given name and update index; the default positions it at the
    /// newest entry.
    /// </summary>
    public void SeekLog(string name, ulong updateIndex = ulong.MaxValue) =>
        this.Seek(new ReftableLogRecord { RefName = name, UpdateIndex = updateIndex });

    /// <summary>Reads the next log record.</summary>
    public bool NextLog([NotNullWhen(true)] out ReftableLogRecord? record)
    {
        if (!this.Next(out var next))
        {
            record = null;
            return false;
        }

        record = next as ReftableLogRecord ?? throw ReftableException.Api("reading a log record from a ref iterator");
        return true;
    }

    /// <summary>Enumerates the remaining ref records.</summary>
    public IEnumerable<ReftableRefRecord> EnumerateRefs()
    {
        while (this.NextRef(out var record))
        {
            yield return record;
        }
    }

    /// <summary>Enumerates the remaining log records.</summary>
    public IEnumerable<ReftableLogRecord> EnumerateLogs()
    {
        while (this.NextLog(out var record))
        {
            yield return record;
        }
    }
}

/// <summary>An iterator without entries.</summary>
internal sealed class ReftableEmptyIterator : ReftableIterator
{
    public static ReftableEmptyIterator Instance { get; } = new();

    public override void Seek(ReftableRecord want)
    {
    }

    public override bool Next([NotNullWhen(true)] out ReftableRecord? record)
    {
        record = null;
        return false;
    }
}

/// <summary>
/// Yields only the ref records of <paramref name="inner"/> that point to <paramref name="id"/>, directly or peeled.
/// </summary>
internal sealed class ReftableFilteringRefIterator(ReftableIterator inner, GitObjectID id, GitObjectIDType idType) : ReftableIterator
{
    public override void Seek(ReftableRecord want) => inner.Seek(want);

    public override void Dispose() => inner.Dispose();

    public override bool Next([NotNullWhen(true)] out ReftableRecord? record)
    {
        while (inner.NextRef(out var reference))
        {
            if (PointsTo(reference, id, idType))
            {
                record = reference;
                return true;
            }
        }

        record = null;
        return false;
    }

    internal static bool PointsTo(ReftableRefRecord reference, in GitObjectID id, GitObjectIDType idType)
    {
        int size = idType.HashSize;

        return reference.Kind switch
        {
            ReftableRefValueType.Val1 => ReftableRefRecord.SameId(reference.Value, id, size),
            ReftableRefValueType.Val2 => ReftableRefRecord.SameId(reference.Value, id, size)
                || ReftableRefRecord.SameId(reference.TargetValue, id, size),
            _ => false,
        };
    }
}
