using System.Diagnostics.CodeAnalysis;

namespace SharpGit2.Managed.ReferenceDB.RefTable;

/// <summary>
/// A unified view for reading a sequence of immutable tables, later tables shadowing earlier ones.
/// </summary>
/// <remarks>
/// Kept apart from storage on purpose: tables that aren't files can be merged too, e.g. the per-worktree and the
/// shared ref namespaces as a merged table of two stacks. It doesn't own its tables; they must stay alive while it is
/// in use, and its iterators take their own references.
/// </remarks>
internal sealed class ReftableMergedTable
{
    /// <summary>Creates a merged table. All tables must use <paramref name="idType"/>.</summary>
    public ReftableMergedTable(IReadOnlyList<ReftableTable> tables, GitObjectIDType idType)
    {
        ulong first = 0, last = 0;

        for (int i = 0; i < tables.Count; i++)
        {
            var table = tables[i];

            if (table.IdType != idType)
            {
                throw ReftableException.Format($"reftable '{table.Name}' uses {table.IdType} instead of {idType}");
            }

            if (i == 0 || table.MinUpdateIndex < first)
            {
                first = table.MinUpdateIndex;
            }

            if (i == 0 || table.MaxUpdateIndex > last)
            {
                last = table.MaxUpdateIndex;
            }
        }

        this.Tables = tables;
        this.IdType = idType;
        this.MinUpdateIndex = first;
        this.MaxUpdateIndex = last;
    }

    public IReadOnlyList<ReftableTable> Tables { get; }

    public GitObjectIDType IdType { get; }

    /// <summary>
    /// Whether iterators hide tombstones. Off for compaction, which has to keep tombstones of tables it doesn't
    /// merge; a full stack's view should suppress them.
    /// </summary>
    public bool SuppressDeletions { get; set; }

    public ulong MinUpdateIndex { get; }

    public ulong MaxUpdateIndex { get; }

    /// <summary>An iterator over the records of <paramref name="type"/> across all tables.</summary>
    public ReftableIterator CreateIterator(ReftableBlockType type)
    {
        var subiterators = new ReftableIterator[this.Tables.Count];

        try
        {
            for (int i = 0; i < subiterators.Length; i++)
            {
                subiterators[i] = this.Tables[i].CreateIterator(type);
            }
        }
        catch
        {
            foreach (var subiterator in subiterators)
            {
                subiterator?.Dispose();
            }

            throw;
        }

        return new MergedIterator(subiterators, this.SuppressDeletions);
    }

    public ReftableIterator CreateRefIterator() => this.CreateIterator(ReftableBlockType.Ref);

    public ReftableIterator CreateLogIterator() => this.CreateIterator(ReftableBlockType.Log);

    private readonly record struct Entry(ReftableRecord Record, int Index);

    // Smaller key first; for equal keys the later (newer) table wins
    private sealed class EntryComparer : IComparer<Entry>
    {
        public static EntryComparer Instance { get; } = new();

        public int Compare(Entry a, Entry b)
        {
            int cmp = a.Record.CompareKeyTo(b.Record);
            return cmp != 0 ? cmp : b.Index.CompareTo(a.Index);
        }
    }

    private sealed class MergedIterator(ReftableIterator[] subiterators, bool suppressDeletions) : ReftableIterator
    {
        private readonly PriorityQueue<Entry, Entry> queue = new(EntryComparer.Instance);
        private int advanceIndex = -1;

        public override void Dispose()
        {
            this.queue.Clear();

            foreach (var subiterator in subiterators)
            {
                subiterator.Dispose();
            }
        }

        private void AdvanceSubiterator(int index)
        {
            if (subiterators[index].Next(out var record))
            {
                var entry = new Entry(record, index);
                this.queue.Enqueue(entry, entry);
            }
        }

        public override void Seek(ReftableRecord want)
        {
            this.advanceIndex = -1;
            this.queue.Clear();

            for (int i = 0; i < subiterators.Length; i++)
            {
                subiterators[i].Seek(want);
                this.AdvanceSubiterator(i);
            }
        }

        private bool NextEntry([NotNullWhen(true)] out ReftableRecord? record)
        {
            bool empty = this.queue.Count == 0;

            if (this.advanceIndex >= 0)
            {
                // Without queued entries only one subiterator is left, which already yields the right order. Common:
                // most repositories have one large base table holding most refs.
                if (empty)
                {
                    return subiterators[this.advanceIndex].Next(out record);
                }

                this.AdvanceSubiterator(this.advanceIndex);
                this.advanceIndex = -1;
            }

            if (empty)
            {
                record = null;
                return false;
            }

            var entry = this.queue.Dequeue();

            // Drop the shadowed entries of older tables for the same key. (A globally replicated deployment, where
            // newer tables may hold older entries, would have to pick the newest among them instead.)
            while (this.queue.TryPeek(out var top, out _))
            {
                if (top.Record.CompareKeyTo(entry.Record) > 0)
                {
                    break;
                }

                this.queue.Dequeue();
                this.AdvanceSubiterator(top.Index);
            }

            this.advanceIndex = entry.Index;
            record = entry.Record;
            return true;
        }

        public override bool Next([NotNullWhen(true)] out ReftableRecord? record)
        {
            while (this.NextEntry(out record))
            {
                if (!suppressDeletions || !record.IsDeletion)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
