using System.Diagnostics.CodeAnalysis;
using System.Text;

using Mono.Unix.Native;

namespace SharpGit2.Managed.ReferenceDB.RefTable;

/// <summary>Options for opening a stack.</summary>
internal sealed record ReftableStackOptions
{
    /// <summary>The hash of the object IDs; every table must use it.</summary>
    public GitObjectIDType IdType { get; init; } = GitObjectIDType.SHA1;

    /// <summary>Called whenever the stack reloads, e.g. to drop information cached from the old tables.</summary>
    public Action? OnReload { get; init; }

    /// <summary>Whether the stack's merged view hides tombstones.</summary>
    public bool SuppressDeletions { get; init; }
}

/// <summary>Statistics of past compactions.</summary>
internal sealed class ReftableCompactionStats
{
    /// <summary>The bytes of the tables compacted.</summary>
    public ulong Bytes { get; internal set; }

    /// <summary>Records written, failures included.</summary>
    public ulong EntriesWritten { get; internal set; }

    public int Attempts { get; internal set; }

    /// <summary>Failures happen on concurrent updates.</summary>
    public int Failures { get; internal set; }
}

/// <summary>Reflog expiry for compaction.</summary>
internal sealed record ReftableLogExpiry
{
    /// <summary>Drop entries older than this time (seconds since the epoch); 0 keeps all.</summary>
    public ulong Time { get; init; }

    /// <summary>Drop entries with a smaller update index; 0 keeps all.</summary>
    public ulong MinUpdateIndex { get; init; }
}

/// <summary>A range of tables to compact; <see cref="End"/> is exclusive.</summary>
internal readonly record struct ReftableSegment(int Start, int End, ulong Bytes)
{
    public int Size => this.End - this.Start;
}

/// <summary>
/// A mutable sequence of tables in a directory, listed by "tables.list".
/// Changes push a table on top; the stack compacts itself to keep reads fast.
/// </summary>
/// <remarks>
/// Not thread-safe.
/// </remarks>
internal sealed class ReftableStack : IDisposable
{
    internal const string TablesListName = "tables.list";

    private readonly string listFile;
    private ReftableTable[] tables = [];

    // Set while an addition holds "tables.list" locked
    internal ReftableLockFile? ListLock;

    // The "tables.list" last read, kept open with its identity for the up-to-date check
    private FileStream? listFileStream;
    private (ulong Device, ulong INode) listFileIdentity;

    private ReftableStack(string directory, ReftableStackOptions options)
    {
        this.Directory = directory;
        this.Options = options;
        this.listFile = Path.Combine(directory, TablesListName);
        this.Merged = new ReftableMergedTable([], options.IdType) { SuppressDeletions = options.SuppressDeletions };
    }

    /// <summary>Opens the stack stored in <paramref name="directory"/>, typically ".git/reftable".</summary>
    public static ReftableStack Open(string directory, ReftableStackOptions? options = null)
    {
        var stack = new ReftableStack(directory, options ?? new ReftableStackOptions());
        stack.ReloadMaybeReuse(reuseOpen: true);
        return stack;
    }

    public string Directory { get; }

    public ReftableStackOptions Options { get; }

    public GitObjectIDType IdType => this.Options.IdType;

    /// <summary>The tables, oldest first.</summary>
    public IReadOnlyList<ReftableTable> Tables => this.tables;

    /// <summary>The merged view for reading; valid until the next write or reload.</summary>
    public ReftableMergedTable Merged { get; private set; }

    public ReftableCompactionStats CompactionStats { get; } = new();

    /// <summary>The update index the next table must start at.</summary>
    public ulong NextUpdateIndex => this.tables.Length > 0 ? this.tables[^1].MaxUpdateIndex + 1 : 1;

    /// <summary>An iterator over the refs of the merged tables; valid until the next reload or write.</summary>
    public ReftableIterator CreateRefIterator() => this.Merged.CreateRefIterator();

    /// <summary>An iterator over the logs of the merged tables; valid until the next reload or write.</summary>
    public ReftableIterator CreateLogIterator() => this.Merged.CreateLogIterator();

    private string TablePath(string name) => Path.Combine(this.Directory, name);

    /// <summary>Reads "tables.list"; a missing file is an empty stack.</summary>
    internal List<string> ReadTableNames()
    {
        byte[] content;

        try
        {
            content = File.ReadAllBytes(this.listFile);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return [];
        }

        return ReftableBasics.ParseNames(content);
    }

    private void ReloadOnce(List<string> names, bool reuseOpen)
    {
        var current = new List<ReftableTable?>(this.tables);
        var newTables = new ReftableTable[names.Count];
        var opened = new List<ReftableTable>();
        ReftableMergedTable merged;

        try
        {
            for (int n = 0; n < names.Count; n++)
            {
                string name = names[n];
                ReftableTable? table = null;

                // Linear, assuming compaction keeps the number of tables small. A reused table moves over with the
                // stack's reference; the old stack is only replaced on success, so failing leaves it intact.
                for (int i = 0; reuseOpen && i < current.Count; i++)
                {
                    if (current[i] is { } candidate && candidate.Name == name)
                    {
                        table = candidate;
                        current[i] = null;
                        break;
                    }
                }

                if (table is null)
                {
                    table = ReftableTable.Open(this.TablePath(name), name);
                    opened.Add(table);
                }

                newTables[n] = table;
            }

            merged = new ReftableMergedTable(newTables, this.IdType) { SuppressDeletions = this.Options.SuppressDeletions };
        }
        catch
        {
            foreach (var table in opened)
            {
                table.DecRef();
            }

            throw;
        }

        // Close the old tables that weren't reused, and remove the files of those that are gone from the stack: a
        // compacting process on Windows couldn't while they were open. Tables still listed are kept, since removing them
        // would delete live tables.
        foreach (var table in current)
        {
            if (table is null)
            {
                continue;
            }

            table.DecRef();

            if (!names.Contains(table.Name))
            {
                ReftableLockFile.TryDelete(this.TablePath(table.Name));
            }
        }

        this.Merged = merged;
        this.tables = newTables;
    }

    internal void ReloadMaybeReuse(bool reuseOpen)
    {
        long deadline = Environment.TickCount64 + 3000;
        int delay = 0, tries = 0;
        FileStream? list = null;
        bool reloaded = false;

        try
        {
            while (true)
            {
                // Only look at the deadline after the first few tries
                tries++;

                if (tries > 3 && Environment.TickCount64 >= deadline)
                {
                    // Give up quietly and keep the tables read so far
                    return;
                }

                list = this.OpenTablesList();

                var names = list is null ? [] : ReadNames(list);

                try
                {
                    this.ReloadOnce(names, reuseOpen);
                    reloaded = true;
                    return;
                }
                catch (ReftableException e) when (e.Error == ReftableError.NotExist)
                {
                    // A missing table can be caused by a concurrent writer; there was one if the list changed
                    if (this.ReadTableNames().SequenceEqual(names))
                    {
                        throw;
                    }
                }

                list?.Dispose();
                list = null;

                delay = delay + (int)((long)delay * Random.Shared.Next() / int.MaxValue) + 1;
                Thread.Sleep(delay);
            }
        }
        finally
        {
            // Invalidate the stat cache
            this.listFileStream?.Dispose();
            this.listFileStream = null;

            // Cache the identity of the "tables.list" just read. The device and inode numbers identify a file, but only
            // while it is open: keeping it open stops the inode from being recycled when another process replaces the file,
            // compacts, and ends up with the same size and timestamps. Windows has no such identity; the contents are compared
            // there.
            if (reloaded && list is not null && TryGetFileIdentity(list, out var identity))
            {
                this.listFileStream = list;
                this.listFileIdentity = identity;
                list = null;
            }

            list?.Dispose();
            this.Options.OnReload?.Invoke();
        }
    }

    private FileStream? OpenTablesList()
    {
        try
        {
            return new FileStream(this.listFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ReftableException(ReftableError.IO, $"cannot read '{this.listFile}'", e);
        }
    }

    private static List<string> ReadNames(FileStream stream)
    {
        byte[] content = new byte[stream.Length];

        stream.Position = 0;
        stream.ReadExactly(content);
        return ReftableBasics.ParseNames(content);
    }

    private static bool TryGetFileIdentity(FileStream stream, out (ulong Device, ulong INode) identity)
    {
        identity = default;

        if (OperatingSystem.IsWindows()
            || Syscall.fstat(checked((int)stream.SafeFileHandle.DangerousGetHandle()), out var stat) != 0
            || stat.st_dev == 0 || stat.st_ino == 0)
        {
            return false;
        }

        identity = (stat.st_dev, stat.st_ino);
        return true;
    }

    /// <summary>
    /// Whether the tables in memory match "tables.list". With <paramref name="skipIfLocked"/> a stack locked by this
    /// process counts as up to date; right after locking it must be checked for concurrent updates though.
    /// </summary>
    internal bool IsUpToDate(bool skipIfLocked)
    {
        if (skipIfLocked && this.ListLock is not null)
        {
            return true;
        }

        // With a cached identity, "tables.list" referring to the same file means it didn't change: it is only ever
        // replaced by rename, never written in place
        if (this.listFileStream is not null)
        {
            if (Syscall.stat(this.listFile, out var stat) != 0)
            {
                // A missing "tables.list" is fine; the stack is out of date when it has tables
                if (Syscall.GetLastError() == Errno.ENOENT)
                {
                    return this.tables.Length == 0;
                }

                throw new ReftableException(ReftableError.IO, $"cannot stat '{this.listFile}'");
            }

            if (stat.st_dev == this.listFileIdentity.Device && stat.st_ino == this.listFileIdentity.INode)
            {
                return true;
            }
        }

        var names = this.ReadTableNames();

        if (names.Count != this.tables.Length)
        {
            return false;
        }

        for (int i = 0; i < names.Count; i++)
        {
            if (names[i] != this.tables[i].Name)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Reloads the stack if "tables.list" changed; cheap when it didn't.</summary>
    public void Reload()
    {
        if (!this.IsUpToDate(skipIfLocked: true))
        {
            this.ReloadMaybeReuse(reuseOpen: true);
        }
    }

    /// <summary>
    /// Starts adding tables to the stack, which locks it until the addition is committed or disposed.
    /// </summary>
    public ReftableAddition NewAddition(ReftableWriteOptions? options = null) => new(this, options ?? ReftableWriteOptions.Default);

    /// <summary>
    /// Adds a table written by <paramref name="writeTable"/>, which must set the writer's limits and add the records.
    /// </summary>
    public void Add(Action<ReftableWriter> writeTable, ReftableWriteOptions? options = null)
    {
        using var addition = this.NewAddition(options);

        addition.Add(writeTable);
        addition.Commit();
    }

    internal static string FormatName(ulong min, ulong max) => $"0x{min:x12}-0x{max:x12}-{(uint)Random.Shared.NextInt64(0, 1L << 32):x8}";

    /// <summary>Writes a table and flushes it to disk if asked; returns false for an empty table.</summary>
    internal static bool WriteTable(ReftableTempFile file, GitObjectIDType idType, ReftableWriteOptions options,
        Action<ReftableWriter> writeTable, out ReftableWriter writer)
    {
        var stream = file.Stream!;

        // Flush the table to disk as the writer closes
        writer = new ReftableWriter(stream, idType, options, flush: () => stream.Flush(flushToDisk: true));
        writeTable(writer);

        if (!writer.Close())
        {
            return false;
        }

        file.Close();
        return true;
    }

    internal void WriteTablesList(ReftableLockFile listLock, IEnumerable<string> names)
    {
        var content = new StringBuilder();

        foreach (string name in names)
        {
            content.Append(name).Append('\n');
        }

        listLock.Write(Encoding.UTF8.GetBytes(content.ToString()));
        listLock.Flush(toDisk: true);
    }

    private void WriteCompact(ReftableWriter writer, int first, int last, ReftableLogExpiry? expiry)
    {
        ulong entries = 0;

        try
        {
            for (int i = first; i <= last; i++)
            {
                this.CompactionStats.Bytes += (ulong)this.tables[i].Size;
            }

            writer.SetLimits(this.tables[first].MinUpdateIndex, this.tables[last].MaxUpdateIndex);

            // Tombstones are kept unless the compacted range reaches the bottom of the stack
            var merged = new ReftableMergedTable(this.tables[first..(last + 1)], this.IdType);
            using var refs = merged.CreateRefIterator();

            refs.SeekRef("");

            while (refs.NextRef(out var reference))
            {
                if (first == 0 && reference.IsDeletion)
                {
                    continue;
                }

                writer.AddRef(reference);
                entries++;
            }

            using var logs = merged.CreateLogIterator();

            logs.SeekLog("");

            while (logs.NextLog(out var log))
            {
                if (first == 0 && log.IsDeletion)
                {
                    continue;
                }

                if (expiry is not null && expiry.MinUpdateIndex > 0 && log.UpdateIndex < expiry.MinUpdateIndex)
                {
                    continue;
                }

                if (expiry is not null && expiry.Time > 0 && log.Time < expiry.Time)
                {
                    continue;
                }

                writer.AddLog(log);
                entries++;
            }
        }
        finally
        {
            this.CompactionStats.EntriesWritten += entries;
        }
    }

    // Returns the new table's temporary file, or null when it came out empty
    private ReftableTempFile? CompactLocked(int first, int last, ReftableLogExpiry? expiry, ReftableWriteOptions options)
    {
        string name = FormatName(this.tables[first].MinUpdateIndex, this.tables[last].MaxUpdateIndex);
        var file = ReftableTempFile.Create(this.TablePath(name) + ".temp.XXXXXX", options.DefaultPermissions);

        try
        {
            if (!WriteTable(file, this.IdType, options, writer => this.WriteCompact(writer, first, last, expiry), out _))
            {
                file.Dispose();
                return null;
            }

            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Compacts the tables [<paramref name="first"/>, <paramref name="last"/>] into one.
    /// </summary>
    /// <exception cref="ReftableException">
    /// <see cref="ReftableError.Lock"/> when the stack or a table in the range is locked, <see cref="ReftableError.Outdated"/>
    /// when the stack changed underneath; both are benign and can be ignored or retried.
    /// </exception>
    private void CompactRange(int first, int last, ReftableLogExpiry? expiry, ReftableWriteOptions options, bool bestEffort)
    {
        if (first > last || (expiry is null && first == last) || last >= this.tables.Length)
        {
            return;
        }

        this.CompactionStats.Attempts++;

        ReftableLockFile? tablesListLock = null;
        var tableLocks = new List<ReftableLockFile>();
        ReftableTempFile? newTable = null;
        string? newTablePath = null;

        try
        {
            // Hold the lock to read "tables.list" and lock the tables of the range
            tablesListLock = ReftableLockFile.Acquire(this.listFile, options.LockTimeoutMilliseconds);

            // The requested range may have changed when the stack isn't up to date; abort then
            if (!this.IsUpToDate(skipIfLocked: false))
            {
                throw new ReftableException(ReftableError.Outdated, "the reftable stack changed");
            }

            // Lock the tables from last to first. A newer process can then compact the tables it added while an older
            // one is still busy compacting tables that predate them.
            for (int i = last + 1; i > first; i--)
            {
                try
                {
                    var tableLock = ReftableLockFile.Acquire(this.TablePath(this.tables[i - 1].Name), 0);

                    // Close the handles so compacting many tables doesn't exhaust file descriptors
                    tableLock.Close();
                    tableLocks.Add(tableLock);
                }
                catch (ReftableException e) when (e.Error == ReftableError.Lock && bestEffort && last - (i - 1) >= 2)
                {
                    // Best effort: compact the tables locked so far, which needs at least two
                    first = i;
                    break;
                }
            }

            // With the range locked, concurrent updates of the stack may proceed while compacting
            tablesListLock.Release();
            tablesListLock = null;

            // Tombstones may cancel out all refs of the range, leaving no new table
            newTable = this.CompactLocked(first, last, expiry, options);

            tablesListLock = ReftableLockFile.Acquire(this.listFile, options.LockTimeoutMilliseconds);
            tablesListLock.SetPermissions(options.DefaultPermissions);

            // A concurrent process may have updated the stack meanwhile. The compacted tables then still have to be in
            // it, in the same order.
            List<string> names;
            int firstToReplace, lastToReplace;

            if (!this.IsUpToDate(skipIfLocked: false))
            {
                names = this.ReadTableNames();

                int newOffset = names.IndexOf(this.tables[first].Name);

                if (newOffset < 0)
                {
                    throw new ReftableException(ReftableError.Outdated, "the compacted tables are gone from the reftable stack");
                }

                for (int j = 1; j < last - first + 1; j++)
                {
                    string? old = first + j < this.tables.Length ? this.tables[first + j].Name : null;
                    string? updated = newOffset + j < names.Count ? names[newOffset + j] : null;

                    // Shouldn't happen as the tables are locked
                    if (old is null || updated is null || old != updated)
                    {
                        throw new ReftableException(ReftableError.Outdated, "the compacted tables changed in the reftable stack");
                    }
                }

                firstToReplace = newOffset;
                lastToReplace = last + (newOffset - first);
            }
            else
            {
                names = [.. this.tables.Select(table => table.Name)];
                firstToReplace = first;
                lastToReplace = last;
            }

            string? newTableName = null;

            if (newTable is not null)
            {
                newTableName = FormatName(this.tables[first].MinUpdateIndex, this.tables[last].MaxUpdateIndex) + ".ref";
                newTablePath = this.TablePath(newTableName);
                newTable.Rename(newTablePath);
            }

            var list = new List<string>(names.Take(firstToReplace));

            if (newTableName is not null)
            {
                list.Add(newTableName);
            }

            list.AddRange(names.Skip(lastToReplace + 1));

            try
            {
                this.WriteTablesList(tablesListLock, list);
                tablesListLock.Commit();
                tablesListLock = null;
            }
            catch
            {
                if (newTablePath is not null)
                {
                    ReftableLockFile.TryDelete(newTablePath);
                }

                throw;
            }

            // Reload before deleting the compacted tables: Windows can only delete them once closed
            this.ReloadMaybeReuse(reuseOpen: first < last);

            // Concurrent readers may still use the old tables, so deleting them may fail
            foreach (var tableLock in tableLocks)
            {
                ReftableLockFile.TryDelete(tableLock.TargetPath);
            }
        }
        catch (ReftableException e) when (e.Error == ReftableError.Lock)
        {
            this.CompactionStats.Failures++;
            throw;
        }
        finally
        {
            tablesListLock?.Dispose();

            foreach (var tableLock in tableLocks)
            {
                tableLock.Dispose();
            }

            newTable?.Dispose();
        }
    }

    /// <summary>
    /// Compacts all tables into one, expiring reflog entries per <paramref name="expiry"/>.
    /// </summary>
    public void CompactAll(ReftableWriteOptions? options = null, ReftableLogExpiry? expiry = null)
    {
        if (this.tables.Length == 0)
        {
            return;
        }

        this.CompactRange(0, this.tables.Length - 1, expiry, options ?? ReftableWriteOptions.Default, bestEffort: false);
    }

    /// <summary>
    /// The range to compact to restore a geometric sequence of table sizes, each table at least
    /// <paramref name="factor"/> times the size of the next.
    /// </summary>
    internal static ReftableSegment SuggestCompactionSegment(IReadOnlyList<ulong> sizes, byte factor)
    {
        if (factor == 0)
        {
            factor = ReftableBasics.DefaultGeometricFactor;
        }

        int start = 0, end = 0;
        ulong segmentBytes = 0, bytes = 0;

        // No table or a single one is geometric by definition
        if (sizes.Count <= 1)
        {
            return default;
        }

        // Find the end of the segment, iterating backwards from the newest table: the first table whose predecessor
        // is smaller than factor times its size. The tables after it are valid members of the sequence already, and
        // can't sum up to more than the end table.
        int i;

        for (i = sizes.Count - 1; i > 0; i--)
        {
            if (sizes[i - 1] < sizes[i] * factor)
            {
                end = i + 1;
                bytes = sizes[i];
                break;
            }
        }

        // Find the start, comparing each preceding table with the accumulated size as the tables get merged backwards.
        // Keep going past the first candidate: earlier tables may violate the sequence as well.
        for (; i > 0; i--)
        {
            ulong current = bytes;
            bytes += sizes[i - 1];

            if (sizes[i - 1] < current * factor)
            {
                start = i - 1;
                segmentBytes = bytes;
            }
        }

        return new ReftableSegment(start, end, segmentBytes);
    }

    private ReftableSegment SegmentForCompaction(ReftableWriteOptions options)
    {
        int overhead = ReftableBasics.HeaderSize(ReftableBasics.FormatVersion(this.IdType)) - 1;
        var sizes = new ulong[this.tables.Length];

        for (int i = 0; i < sizes.Length; i++)
        {
            sizes[i] = (ulong)(this.tables[i].Size - overhead);
        }

        return SuggestCompactionSegment(sizes, options.AutoCompactionFactor);
    }

    /// <summary>
    /// Whether the stack needs compacting: with heuristics, to keep the geometric sequence; without, whenever it has
    /// more than one table.
    /// </summary>
    public bool IsCompactionRequired(bool useHeuristics, ReftableWriteOptions? options = null)
    {
        if (this.tables.Length < 2)
        {
            return false;
        }

        return !useHeuristics || this.SegmentForCompaction(options ?? ReftableWriteOptions.Default).Size > 0;
    }

    /// <summary>Compacts the part of the stack that breaks the geometric sequence, if any.</summary>
    public void AutoCompact(ReftableWriteOptions? options = null)
    {
        options ??= ReftableWriteOptions.Default;

        if (this.tables.Length < 2)
        {
            return;
        }

        var segment = this.SegmentForCompaction(options);

        if (segment.Size > 0)
        {
            this.CompactRange(segment.Start, segment.End - 1, null, options, bestEffort: true);
        }
    }

    /// <summary>Reads a single ref; false when it doesn't exist.</summary>
    public bool TryReadRef(string refName, [NotNullWhen(true)] out ReftableRefRecord? reference)
    {
        using var iterator = this.Merged.CreateRefIterator();

        iterator.SeekRef(refName);

        if (!iterator.NextRef(out reference) || reference.RefName != refName || reference.IsDeletion)
        {
            reference = null;
            return false;
        }

        return true;
    }

    /// <summary>Reads the newest log entry of a ref; false when there is none.</summary>
    public bool TryReadLog(string refName, [NotNullWhen(true)] out ReftableLogRecord? log)
    {
        using var iterator = this.Merged.CreateLogIterator();

        iterator.SeekLog(refName);

        if (!iterator.NextLog(out log) || log.RefName != refName || log.IsDeletion)
        {
            log = null;
            return false;
        }

        return true;
    }

    /// <summary>Deletes stale tables left behind in the directory, e.g. by crashed writers.</summary>
    public void Clean()
    {
        using var addition = this.NewAddition();

        ulong max = this.Merged.MaxUpdateIndex;

        foreach (string path in System.IO.Directory.EnumerateFiles(this.Directory, "*.ref"))
        {
            string name = Path.GetFileName(path);

            if (!name.EndsWith(".ref", StringComparison.Ordinal) || this.tables.Any(table => table.Name == name))
            {
                continue;
            }

            // Only tables wholly covered by the stack are stale; newer ones may belong to a concurrent addition
            try
            {
                var table = ReftableTable.Open(path, name);
                ulong updateIndex = table.MaxUpdateIndex;

                // Unmapped before deleting, which Windows requires
                table.DecRef();

                if (updateIndex <= max)
                {
                    ReftableLockFile.TryDelete(path);
                }
            }
            catch (ReftableException)
            {
                // Not a readable table; leave it alone
            }
        }
    }

    /// <summary>
    /// Releases the stack and its references to the tables; iterators still in use keep theirs. Removes the files of
    /// loaded tables that are no longer listed (compacted away by another process, which couldn't delete them while
    /// mapped on Windows).
    /// </summary>
    public void Dispose()
    {
        List<string>? names;

        try
        {
            names = this.ReadTableNames();
        }
        catch (Exception e) when (e is ReftableException or IOException or UnauthorizedAccessException)
        {
            names = null;
        }

        // Drop the stack's references; the files can only be deleted once unmapped on Windows
        foreach (var table in this.tables)
        {
            bool unlisted = names is not null && !names.Contains(table.Name);

            table.DecRef();

            if (unlisted)
            {
                ReftableLockFile.TryDelete(this.TablePath(table.Name));
            }
        }

        this.tables = [];
        this.Merged = new ReftableMergedTable([], this.IdType);
        this.listFileStream?.Dispose();
        this.listFileStream = null;
    }
}

/// <summary>
/// A transaction adding tables on top of a stack, which is locked meanwhile.
/// </summary>
internal sealed class ReftableAddition : IDisposable
{
    private readonly ReftableStack stack;
    private readonly ReftableWriteOptions options;
    private readonly List<string> newTables = [];

    // This addition holds the stack's lock; another addition must not clear it
    private bool locked;

    internal ReftableAddition(ReftableStack stack, ReftableWriteOptions options)
    {
        this.stack = stack;
        this.options = options;

        var listLock = ReftableLockFile.Acquire(Path.Combine(stack.Directory, ReftableStack.TablesListName), options.LockTimeoutMilliseconds);

        stack.ListLock = listLock;
        this.locked = true;

        try
        {
            listLock.SetPermissions(options.DefaultPermissions);

            // Concurrent updates may have happened before the lock was taken
            if (!stack.IsUpToDate(skipIfLocked: false))
            {
                stack.ReloadMaybeReuse(reuseOpen: true);
            }

            this.NextUpdateIndex = stack.NextUpdateIndex;
        }
        catch
        {
            this.Dispose();
            throw;
        }
    }

    /// <summary>The update index the tables of this addition start at.</summary>
    public ulong NextUpdateIndex { get; }

    /// <summary>
    /// Writes a table with <paramref name="writeTable"/> and queues it for the commit. An empty table is dropped.
    /// </summary>
    public void Add(Action<ReftableWriter> writeTable)
    {
        if (!this.locked)
        {
            throw ReftableException.Api("the addition is closed");
        }

        string name = ReftableStack.FormatName(this.NextUpdateIndex, this.NextUpdateIndex);
        using var file = ReftableTempFile.Create(Path.Combine(this.stack.Directory, name) + ".temp.XXXXXX", this.options.DefaultPermissions);

        if (!ReftableStack.WriteTable(file, this.stack.IdType, this.options, writeTable, out var writer))
        {
            return;
        }

        if (writer.MinUpdateIndex < this.NextUpdateIndex)
        {
            throw ReftableException.Api($"table starts at update index {writer.MinUpdateIndex} before the stack's next {this.NextUpdateIndex}");
        }

        // Relies on the random part of the name being unique
        name = ReftableStack.FormatName(writer.MinUpdateIndex, writer.MaxUpdateIndex) + ".ref";
        file.Rename(Path.Combine(this.stack.Directory, name));
        this.newTables.Add(name);
    }

    /// <summary>
    /// Publishes the added tables by rewriting "tables.list" and releases the lock. Then compacts the stack unless
    /// disabled; compaction losing a race isn't an error.
    /// </summary>
    public void Commit()
    {
        try
        {
            if (this.newTables.Count == 0)
            {
                return;
            }

            var listLock = this.stack.ListLock!;

            this.stack.WriteTablesList(listLock, this.stack.Tables.Select(table => table.Name).Concat(this.newTables));
            listLock.Commit();
            this.stack.ListLock = null;
            this.locked = false;

            // Committed: nothing left to clean up
            this.newTables.Clear();
            this.stack.ReloadMaybeReuse(reuseOpen: true);

            if (!this.options.DisableAutoCompact)
            {
                // A concurrent writer may be compacting parts of the stack already (locked tables) or have rewritten
                // it (outdated); both are benign
                try
                {
                    this.stack.AutoCompact(this.options);
                }
                catch (ReftableException e) when (e.Error is ReftableError.Lock or ReftableError.Outdated)
                {
                }
            }
        }
        finally
        {
            this.Dispose();
        }
    }

    /// <summary>Drops uncommitted tables and releases the lock if this addition holds it.</summary>
    public void Dispose()
    {
        foreach (string name in this.newTables)
        {
            ReftableLockFile.TryDelete(Path.Combine(this.stack.Directory, name));
        }

        this.newTables.Clear();

        if (this.locked)
        {
            this.locked = false;

            var listLock = this.stack.ListLock;
            this.stack.ListLock = null;
            listLock?.Dispose();
        }
    }
}
