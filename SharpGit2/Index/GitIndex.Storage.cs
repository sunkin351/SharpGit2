using System.Collections;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace SharpGit2.Managed.Index;

// How the entries are stored:
//
// - `slots` holds the entries. An entry stays in its slot until it's removed, so nothing large is ever moved, and
//   slot numbers stay valid while the index is sorted or changed. Removed slots are reused.
// - `order` lists the slot numbers in index order (path, then stage). It's sorted lazily: new entries are appended,
//   and it's only sorted when the order is needed. Sorting only moves ints.
// - `map` finds an entry by path and stage without sorting.
//
// Snapshots (for enumeration) share `slots` and `order`. Whichever one is changed next is copied first.
public sealed partial class GitIndex
{
    private GitIndexEntry[] slots = [];
    private int slotsUsed;
    private readonly Stack<int> freeSlots = new();

    private int[] order = [];
    private int count;
    private bool sorted = true;

    /// <summary>Whether the order is currently sorted (for tests: by-path lookups must not sort).</summary>
    internal bool IsSorted => this.sorted;

    private bool slotsShared;
    private bool orderShared;

    private Dictionary<GitIndexEntryKey, int> map = new(GitIndexEntryKeyComparer.CaseSensitive);

    /// <summary>The number of entries, conflict stages included.</summary>
    public int EntryCount => this.count;

    /// <summary>
    /// The entry at <paramref name="position"/>, in index order.
    /// </summary>
    public ref readonly GitIndexEntry this[int position]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(position);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(position, this.count);

            this.EnsureSorted();

            return ref this.slots[this.order[position]];
        }
    }

    /// <summary>
    /// Removes all entries and extension data. The file is not changed.
    /// </summary>
    public void Clear()
    {
        this.IsDirty = true;
        this.Tree = null;

        this.ClearEntries();

        this.extensions.Clear();
        this.ClearNames();
        this.ClearReuc();

        this.Stamp = default;
    }

    /// <summary>
    /// Finds the first entry for <paramref name="path"/>, in any stage.
    /// </summary>
    public bool TryFind(string path, out int position)
    {
        ArgumentNullException.ThrowIfNull(path);

        return this.TryFindPosition(path, (int)GitIndexStage.Any, out position);
    }

    /// <summary>
    /// Finds the first entry whose path starts with <paramref name="prefix"/>.
    /// </summary>
    public bool TryFindPrefix(string prefix, out int position)
    {
        ArgumentNullException.ThrowIfNull(prefix);

        this.TryFindPosition(prefix, (int)GitIndexStage.Any, out position);

        if (position < this.count)
        {
            ref readonly var entry = ref this.slots[this.order[position]];

            // Always case-sensitive.
            if (GitIndexPath.StartsWith(entry.Path, entry.RawPath, prefix))
            {
                return true;
            }
        }

        position = -1;
        return false;
    }

    /// <summary>
    /// Finds the entry for <paramref name="path"/> and <paramref name="stage"/> (or the first stage, for
    /// <see cref="GitIndexStage.Any"/>).
    /// </summary>
    /// <param name="position">The position of the entry, or the position it would be inserted at.</param>
    /// <param name="path">The path of the entry.</param>
    /// <param name="stage">The stage of the entry, or <see cref="GitIndexStage.Any"/>.</param>
    internal bool TryFindPosition(ReadOnlySpan<char> path, int stage, out int position)
    {
        this.EnsureSorted();

        return FindInOrder(this.slots, this.order.AsSpan(0, this.count), path, stage, this.IgnoreCase, out position);
    }

    /// <summary>
    /// A lower-bound binary search, so the first of several stages is found.
    /// </summary>
    private static bool FindInOrder(
        GitIndexEntry[] slots,
        ReadOnlySpan<int> order,
        ReadOnlySpan<char> path,
        int stage,
        bool ignoreCase,
        out int position)
    {
        int low = 0, high = order.Length;

        while (low < high)
        {
            int mid = (int)((uint)(low + high) >> 1);

            if (CompareKey(path, stage, in slots[order[mid]], ignoreCase) > 0)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        position = low;

        return low < order.Length && CompareKey(path, stage, in slots[order[low]], ignoreCase) == 0;
    }

    // Compares a path and stage with an entry, for the binary search.
    private static int CompareKey(ReadOnlySpan<char> path, int stage, in GitIndexEntry entry, bool ignoreCase)
    {
        int diff = GitIndexPath.Compare(path, entry.Path, entry.RawPath, ignoreCase);

        if (diff == 0 && stage != (int)GitIndexStage.Any)
        {
            diff = stage - entry.Stage;
        }

        return diff;
    }

    /// <summary>
    /// Gets the entry for <paramref name="path"/> at <paramref name="stage"/>.
    /// </summary>
    /// <remarks>
    /// When the index ignores case and holds several spellings of the path, the one added last is returned.
    /// <see cref="GitIndexStage.Any"/> returns the first stage instead.
    /// </remarks>
    public bool TryGetByPath(string path, int stage, out GitIndexEntry entry)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (stage is < (int)GitIndexStage.Any or > (int)GitIndexStage.Theirs)
        {
            throw new ArgumentOutOfRangeException(nameof(stage));
        }

        int slot;

        if (stage == (int)GitIndexStage.Any)
        {
            if (!this.TryFindPosition(path, stage, out int position))
            {
                entry = default;
                return false;
            }

            slot = this.order[position];
        }
        else if (!this.map.TryGetValue(new GitIndexEntryKey(path, null, stage), out slot))
        {
            entry = default;
            return false;
        }

        entry = this.slots[slot];
        return true;
    }

    /// <inheritdoc cref="TryGetByPath(string, int, out GitIndexEntry)"/>
    public bool TryGetByPath(string path, GitIndexStage stage, out GitIndexEntry entry)
    {
        return this.TryGetByPath(path, (int)stage, out entry);
    }

    /// <summary>
    /// Whether any entry is in a conflict stage.
    /// </summary>
    public bool HasConflicts()
    {
        foreach (int slot in this.order.AsSpan(0, this.count))
        {
            if (this.slots[slot].Stage > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Sets whether the index ignores case.
    /// </summary>
    internal void SetIgnoreCase(bool ignoreCase)
    {
        this.IgnoreCase = ignoreCase;

        this.sorted = false;
        this.EnsureSorted();

        this.RebuildMap();

        this.reuc.Sort(this.CompareReuc);
    }

    /// <summary>
    /// Snapshot of the entries in index order, which stay unchanged while the index changes.
    /// </summary>
    internal GitIndexSnapshot GetSnapshot()
    {
        this.EnsureSorted();

        this.slotsShared = true;
        this.orderShared = true;

        return new GitIndexSnapshot(this.slots, this.order, this.count, this.IgnoreCase);
    }

    /// <summary>
    /// A snapshot sorted case-sensitively or not, whatever the index does, for iterators that sort by their own case
    /// setting.
    /// </summary>
    internal GitIndexSnapshot GetSnapshot(bool ignoreCase)
    {
        if (ignoreCase == this.IgnoreCase)
        {
            return this.GetSnapshot();
        }

        this.EnsureSorted();

        // The order is a private copy; the entries stay shared with the snapshot.
        int[] sortedOrder = this.order.AsSpan(0, this.count).ToArray();
        Array.Sort(sortedOrder, new SlotComparer(this.slots, ignoreCase));

        this.slotsShared = true;

        return new GitIndexSnapshot(this.slots, sortedOrder, this.count, ignoreCase);
    }

    /// <summary>
    /// Enumerates a snapshot of the entries; changes made to the index while enumerating aren't seen.
    /// </summary>
    public Enumerator GetEnumerator() => new(this.GetSnapshot());

    IEnumerator<GitIndexEntry> IEnumerable<GitIndexEntry>.GetEnumerator() => this.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    /// <summary>Enumerates a snapshot of the entries of an index, by reference.</summary>
    public struct Enumerator : IEnumerator<GitIndexEntry>
    {
        private readonly GitIndexSnapshot snapshot;
        private int position;

        internal Enumerator(GitIndexSnapshot snapshot)
        {
            this.snapshot = snapshot;
            this.position = -1;
        }

        /// <summary>The current entry.</summary>
        public readonly ref readonly GitIndexEntry Current => ref this.snapshot[this.position];

        readonly GitIndexEntry IEnumerator<GitIndexEntry>.Current => this.Current;

        readonly object IEnumerator.Current => this.Current;

        /// <inheritdoc/>
        public bool MoveNext()
        {
            if (this.position + 1 < this.snapshot.Count)
            {
                this.position++;
                return true;
            }

            this.position = this.snapshot.Count;
            return false;
        }

        /// <inheritdoc/>
        public void Reset() => this.position = -1;

        /// <inheritdoc/>
        public readonly void Dispose()
        {
        }
    }

    /// <summary>
    /// Adds an entry without any checks (paths, collisions, an existing entry). The caller has done those.
    /// </summary>
    /// <returns>The slot of the entry.</returns>
    internal int InsertUnchecked(in GitIndexEntry entry)
    {
        int slot = this.AllocateSlot();
        this.slots[slot] = entry;

        this.EnsureOrderWritable();

        if (this.count == this.order.Length)
        {
            Array.Resize(ref this.order, Math.Max(32, this.order.Length * 2));
        }

        // Appending in order (reading a file, reading a tree) keeps the entries sorted.
        if (this.sorted && this.count > 0
            && GitIndexEntryComparer.Compare(in this.slots[this.order[this.count - 1]], in entry, this.IgnoreCase) >= 0)
        {
            this.sorted = false;
        }

        this.order[this.count++] = slot;

        // The latest entry wins when the index ignores case and has several spellings of a path.
        this.map[GitIndexEntryKey.For(in entry)] = slot;

        return slot;
    }

    /// <summary>
    /// Adds an entry at its sorted <paramref name="position"/>, without any checks. Unlike <see cref="InsertUnchecked"/>
    /// the entries stay sorted, which is cheaper when lookups and adds alternate (shifting ints instead of sorting again).
    /// </summary>
    /// <returns>The slot of the entry.</returns>
    internal int InsertAtUnchecked(int position, in GitIndexEntry entry)
    {
        Debug.Assert(this.sorted);
        Debug.Assert((uint)position <= (uint)this.count);

        int slot = this.AllocateSlot();
        this.slots[slot] = entry;

        this.EnsureOrderWritable();

        if (this.count == this.order.Length)
        {
            Array.Resize(ref this.order, Math.Max(32, this.order.Length * 2));
        }

        this.order.AsSpan(position, this.count - position).CopyTo(this.order.AsSpan(position + 1));
        this.order[position] = slot;
        this.count++;

        this.map[GitIndexEntryKey.For(in entry)] = slot;

        return slot;
    }

    /// <summary>
    /// Overwrites the entry in <paramref name="slot"/> with one for the same path (in the index's case sensitivity)
    /// and stage.
    /// </summary>
    internal void ReplaceUnchecked(int slot, in GitIndexEntry entry)
    {
        this.EnsureSlotsWritable();

        ref var existing = ref this.slots[slot];

        Debug.Assert(GitIndexEntryKeyComparer.Get(this.IgnoreCase).Equals(GitIndexEntryKey.For(in existing), GitIndexEntryKey.For(in entry)));

        bool spellingChanged = !string.Equals(existing.Path, entry.Path, StringComparison.Ordinal)
            || !ReferenceEquals(existing.RawPath, entry.RawPath);

        existing = entry;

        if (spellingChanged)
        {
            // Same key for the map's comparer, but keep the stored key up to date with the new spelling.
            var key = GitIndexEntryKey.For(in entry);

            if (this.map.TryGetValue(key, out int mapped) && mapped == slot)
            {
                this.map.Remove(key);
                this.map[key] = slot;
            }

            // Only spellings of the same path are ordered by case, and only when ignoring case.
            if (this.IgnoreCase)
            {
                this.sorted = false;
            }
        }
    }

    /// <summary>
    /// Removes the entry at <paramref name="position"/>.
    /// </summary>
    internal void RemoveAtUnchecked(int position)
    {
        this.EnsureSorted();
        Debug.Assert((uint)position < (uint)this.count);

        int slot = this.order[position];
        ref readonly var entry = ref this.slots[slot];

        this.Tree?.InvalidatePath(entry.Path);

        this.EnsureOrderWritable();
        this.order.AsSpan(position + 1, this.count - position - 1).CopyTo(this.order.AsSpan(position));
        this.count--;

        var key = GitIndexEntryKey.For(in entry);

        if (this.map.TryGetValue(key, out int mapped) && mapped == slot)
        {
            this.map.Remove(key);

            // Another spelling of the path (in an index that ignores case) takes its place. They're next to each other.
            if (position > 0 && GitIndexEntryKeyComparer.Get(this.IgnoreCase).Equals(key, GitIndexEntryKey.For(in this.slots[this.order[position - 1]])))
            {
                this.map[key] = this.order[position - 1];
            }
            else if (position < this.count && GitIndexEntryKeyComparer.Get(this.IgnoreCase).Equals(key, GitIndexEntryKey.For(in this.slots[this.order[position]])))
            {
                this.map[key] = this.order[position];
            }
        }

        this.FreeSlot(slot);

        this.IsDirty = true;
    }

    /// <summary>
    /// Gives write access to an entry, for internal updates of in-memory state (flags, the file size of racy entries).
    /// </summary>
    internal ref GitIndexEntry GetEntryForUpdate(int position)
    {
        Debug.Assert((uint)position < (uint)this.count);

        this.EnsureSorted();
        this.EnsureSlotsWritable();

        return ref this.slots[this.order[position]];
    }

    /// <summary>
    /// Makes room for <paramref name="entryCount"/> entries, before loading them.
    /// </summary>
    private void ReserveEntries(int entryCount)
    {
        if (this.count == 0 && entryCount > this.slots.Length)
        {
            this.slots = new GitIndexEntry[entryCount];
            this.order = new int[entryCount];
            this.slotsUsed = 0;
            this.freeSlots.Clear();
            this.slotsShared = false;
            this.orderShared = false;
        }

        this.map.EnsureCapacity(entryCount);
    }

    private void ClearEntries()
    {
        if (this.slotsShared)
        {
            this.slots = [];
            this.slotsShared = false;
        }
        else
        {
            Array.Clear(this.slots, 0, this.slotsUsed);
        }

        if (this.orderShared)
        {
            this.order = [];
            this.orderShared = false;
        }

        this.slotsUsed = 0;
        this.freeSlots.Clear();
        this.count = 0;
        this.sorted = true;
        this.map.Clear();
    }

    /// <summary>
    /// Sorts the entries if needed; they're sorted lazily.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void EnsureSorted()
    {
        if (!this.sorted)
        {
            this.SortEntries();
        }
    }

    private void SortEntries()
    {
        this.EnsureOrderWritable();

        Array.Sort(this.order, 0, this.count, new SlotComparer(this.slots, this.IgnoreCase));

        this.sorted = true;
    }

    /// <summary>
    /// The slots in the order the entries are written: always case-sensitive, even when the index ignores case.
    /// </summary>
    private ReadOnlySpan<int> GetOrderForWriting()
    {
        this.EnsureSorted();

        if (!this.IgnoreCase)
        {
            return this.order.AsSpan(0, this.count);
        }

        int[] caseSorted = this.order.AsSpan(0, this.count).ToArray();
        Array.Sort(caseSorted, new SlotComparer(this.slots, false));

        return caseSorted;
    }

    /// <summary>
    /// The entries in case-sensitive order (the order of trees and of the index file), without changing the index.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="GetSnapshot()"/>, the arrays aren't marked shared: the view must be used before the index
    /// changes. Switching the index to case-sensitive and back instead would sort it twice and rebuild the map.
    /// </remarks>
    internal GitIndexSnapshot GetCaseSensitiveView()
    {
        this.EnsureSorted();

        int[] caseSorted = this.order;

        if (this.IgnoreCase)
        {
            caseSorted = this.order.AsSpan(0, this.count).ToArray();
            Array.Sort(caseSorted, new SlotComparer(this.slots, false));
        }

        return new GitIndexSnapshot(this.slots, caseSorted, this.count, false);
    }

    private void RebuildMap()
    {
        var newMap = new Dictionary<GitIndexEntryKey, int>(this.count, GitIndexEntryKeyComparer.Get(this.IgnoreCase));

        foreach (int slot in this.order.AsSpan(0, this.count))
        {
            newMap[GitIndexEntryKey.For(in this.slots[slot])] = slot;
        }

        this.map = newMap;
    }

    private int AllocateSlot()
    {
        // A snapshot may still read a removed slot, so slots are only reused while nothing shares them.
        if (!this.slotsShared && this.freeSlots.TryPop(out int slot))
        {
            return slot;
        }

        if (this.slotsUsed == this.slots.Length)
        {
            // The new array isn't shared with any snapshot.
            Array.Resize(ref this.slots, Math.Max(32, this.slots.Length * 2));
            this.slotsShared = false;
        }

        // A slot past the used ones isn't read by any snapshot, so it can be written even while the array is shared.
        return this.slotsUsed++;
    }

    private void FreeSlot(int slot)
    {
        if (this.slotsShared)
        {
            // Leave it for the snapshot; EnsureSlotsWritable() collects it once the array is copied.
            return;
        }

        this.slots[slot] = default;
        this.freeSlots.Push(slot);
    }

    private void EnsureOrderWritable()
    {
        if (this.orderShared)
        {
            int[] copy = new int[Math.Max(this.order.Length, 32)];
            this.order.AsSpan(0, this.count).CopyTo(copy);

            this.order = copy;
            this.orderShared = false;
        }
    }

    private void EnsureSlotsWritable()
    {
        if (!this.slotsShared)
        {
            return;
        }

        // Copy only the live entries, which also collects the slots freed while the array was shared.
        var copy = new GitIndexEntry[Math.Max(this.slots.Length, 32)];
        var live = new BitArray(this.slotsUsed);

        foreach (int slot in this.order.AsSpan(0, this.count))
        {
            copy[slot] = this.slots[slot];
            live[slot] = true;
        }

        this.freeSlots.Clear();

        for (int slot = this.slotsUsed - 1; slot >= 0; slot--)
        {
            if (!live[slot])
            {
                this.freeSlots.Push(slot);
            }
        }

        this.slots = copy;
        this.slotsShared = false;
    }

    private sealed class SlotComparer(GitIndexEntry[] slots, bool ignoreCase) : IComparer<int>
    {
        public int Compare(int x, int y) => GitIndexEntryComparer.Compare(in slots[x], in slots[y], ignoreCase);
    }
}

/// <summary>
/// The entries of an index at one point in time, in index order.
/// </summary>
internal readonly struct GitIndexSnapshot
{
    private readonly GitIndexEntry[] slots;
    private readonly int[] order;

    internal GitIndexSnapshot(GitIndexEntry[] slots, int[] order, int count, bool ignoreCase)
    {
        this.slots = slots;
        this.order = order;
        this.Count = count;
        this.IgnoreCase = ignoreCase;
    }

    public int Count { get; }

    public bool IgnoreCase { get; }

    public ref readonly GitIndexEntry this[int position]
    {
        get
        {
            if ((uint)position >= (uint)this.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(position));
            }

            return ref this.slots[this.order[position]];
        }
    }

    /// <summary>
    /// Finds the entry for a path and stage in a snapshot.
    /// </summary>
    public bool TryFind(ReadOnlySpan<char> path, int stage, out int position)
    {
        int low = 0, high = this.Count;

        while (low < high)
        {
            int mid = (int)((uint)(low + high) >> 1);

            if (Compare(path, stage, in this[mid], this.IgnoreCase) > 0)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        position = low;

        return low < this.Count && Compare(path, stage, in this[low], this.IgnoreCase) == 0;

        static int Compare(ReadOnlySpan<char> path, int stage, in GitIndexEntry entry, bool ignoreCase)
        {
            int diff = GitIndexPath.Compare(path, entry.Path, entry.RawPath, ignoreCase);

            return diff == 0 && stage != (int)GitIndexStage.Any ? stage - entry.Stage : diff;
        }
    }
}

/// <summary>
/// The key of an entry in the index map: its path and stage.
/// </summary>
internal readonly record struct GitIndexEntryKey(string Path, byte[]? RawPath, int Stage)
{
    public static GitIndexEntryKey For(in GitIndexEntry entry) => new(entry.Path, entry.RawPath, entry.Stage);
}

/// <summary>
/// The hash and equality of the entry map: case-sensitive, or with an ASCII-only case fold.
/// </summary>
internal sealed class GitIndexEntryKeyComparer : IEqualityComparer<GitIndexEntryKey>
{
    public static readonly GitIndexEntryKeyComparer CaseSensitive = new(false);
    public static readonly GitIndexEntryKeyComparer IgnoreCase = new(true);

    private readonly bool ignoreCase;

    private GitIndexEntryKeyComparer(bool ignoreCase)
    {
        this.ignoreCase = ignoreCase;
    }

    public static GitIndexEntryKeyComparer Get(bool ignoreCase) => ignoreCase ? IgnoreCase : CaseSensitive;

    public bool Equals(GitIndexEntryKey x, GitIndexEntryKey y)
    {
        return x.Stage == y.Stage
            && GitIndexPath.Compare(x.Path, x.RawPath, y.Path, y.RawPath, this.ignoreCase) == 0;
    }

    public int GetHashCode(GitIndexEntryKey key)
    {
        // A raw path is never equal to a string path (it isn't valid UTF-8), so they can hash differently.
        uint hash = key.RawPath != null ? HashBytes(key.RawPath, this.ignoreCase) : HashChars(key.Path, this.ignoreCase);

        return (int)(hash + (uint)key.Stage);
    }

    private static uint HashChars(ReadOnlySpan<char> path, bool ignoreCase)
    {
        if (!ignoreCase)
        {
            return (uint)string.GetHashCode(path);
        }

        uint hash = 0;

        foreach (char c in path)
        {
            hash = (hash << 5) - hash + (uint)Utilities.ToLowerAscii(c);
        }

        return hash;
    }

    private static uint HashBytes(ReadOnlySpan<byte> path, bool ignoreCase)
    {
        uint hash = 0;

        foreach (byte b in path)
        {
            hash = (hash << 5) - hash + (uint)(ignoreCase ? Utilities.ToLowerAscii(b) : b);
        }

        return hash;
    }

}
