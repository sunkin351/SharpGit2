using SharpGit2.Managed.ReferenceDB.RefTable;

using static SharpGit2.Managed.Tests.RefTable.ReftableTestHelpers;

namespace SharpGit2.Managed.Tests.RefTable;

/// <summary>
/// The stack of tables on disk: additions, locking, reloading, compaction and cleanup.
/// </summary>
public class ReftableStackTests : ReftableDirectoryTestBase
{
    private static readonly ReftableWriteOptions NoAutoCompact = new() { DisableAutoCompact = true };

    private ReftableStack OpenStack(ReftableStackOptions? options = null) => ReftableStack.Open(this.Directory, options);

    private static void AddRef(ReftableStack stack, string name, int id, ReftableWriteOptions? options = null) => stack.Add(writer =>
    {
        ulong index = stack.NextUpdateIndex;

        writer.SetLimits(index, index);
        writer.AddRef(Ref(name, index, Id(id)));
    }, options);

    private static void DeleteRef(ReftableStack stack, string name, ReftableWriteOptions? options = null) => stack.Add(writer =>
    {
        ulong index = stack.NextUpdateIndex;

        writer.SetLimits(index, index);
        writer.AddRef(Deletion(name, index));
    }, options);

    private string[] ListedTables() => File.ReadAllLines(Path.Combine(this.Directory, "tables.list"));

    private string[] TableFiles() => [.. System.IO.Directory.GetFiles(this.Directory, "*.ref").Select(Path.GetFileName).Order()!];

    #region Additions

    [Fact]
    public void EmptyDirectoryIsAnEmptyStack()
    {
        using var stack = this.OpenStack();

        Assert.Empty(stack.Tables);
        Assert.Equal(1UL, stack.NextUpdateIndex);
        Assert.False(stack.TryReadRef("HEAD", out _));
    }

    [Fact]
    public void AddedTableIsListedAndReadable()
    {
        using var stack = this.OpenStack();

        AddRef(stack, "refs/heads/main", 1);

        string name = Assert.Single(this.ListedTables());

        Assert.Matches("^0x000000000001-0x000000000001-[0-9a-f]{8}\\.ref$", name);
        Assert.Equal([name], this.TableFiles());
        Assert.Equal(2UL, stack.NextUpdateIndex);
        Assert.True(stack.TryReadRef("refs/heads/main", out var reference));
        Assert.Equal(Id(1), reference.Value);
        Assert.False(File.Exists(Path.Combine(this.Directory, "tables.list.lock")));
    }

    [Fact]
    public void OtherStacksSeeTheAdditionAfterReloading()
    {
        using var reader = this.OpenStack();
        using var writer = this.OpenStack();

        AddRef(writer, "refs/heads/main", 1);

        Assert.False(reader.TryReadRef("refs/heads/main", out _));

        reader.Reload();

        Assert.True(reader.TryReadRef("refs/heads/main", out _));
    }

    [Fact]
    public void AdditionCatchesUpWithConcurrentWriters()
    {
        using var first = this.OpenStack();
        using var second = this.OpenStack();

        AddRef(second, "refs/heads/a", 1);

        // The addition reloads under the lock, so its update index follows the other writer's table
        using (var addition = first.NewAddition())
        {
            Assert.Equal(2UL, addition.NextUpdateIndex);

            addition.Add(writer =>
            {
                writer.SetLimits(2, 2);
                writer.AddRef(Ref("refs/heads/b", 2, Id(2)));
            });
            addition.Commit();
        }

        Assert.True(first.TryReadRef("refs/heads/a", out _));
        Assert.True(first.TryReadRef("refs/heads/b", out _));
    }

    [Fact]
    public void AdditionHoldsTheLock()
    {
        using var first = this.OpenStack();
        using var second = this.OpenStack();
        string lockFile = Path.Combine(this.Directory, "tables.list.lock");

        using (var addition = first.NewAddition())
        {
            Assert.True(File.Exists(lockFile));

            var e = Assert.Throws<ReftableException>(() => second.NewAddition());
            Assert.Equal(ReftableError.Lock, e.Error);
        }

        Assert.False(File.Exists(lockFile));
        AddRef(second, "refs/heads/main", 1);
    }

    [Fact]
    public void LockIsWaitedFor()
    {
        using var stack = this.OpenStack();
        string lockFile = Path.Combine(this.Directory, "tables.list.lock");

        File.WriteAllText(lockFile, "");

        var release = new Thread(() =>
        {
            Thread.Sleep(200);
            File.Delete(lockFile);
        });

        release.Start();
        AddRef(stack, "refs/heads/main", 1, new ReftableWriteOptions { LockTimeoutMilliseconds = 10_000 });
        release.Join();

        Assert.True(stack.TryReadRef("refs/heads/main", out _));
    }

    [Fact]
    public void UncommittedAdditionLeavesNothingBehind()
    {
        using var stack = this.OpenStack();

        using (var addition = stack.NewAddition())
        {
            addition.Add(writer =>
            {
                writer.SetLimits(1, 1);
                writer.AddRef(Ref("refs/heads/main", 1, Id(1)));
            });

            Assert.Single(this.TableFiles());
        }

        Assert.Empty(this.TableFiles());
        Assert.Empty(System.IO.Directory.GetFiles(this.Directory));
    }

    [Fact]
    public void FailingWriteLeavesNothingBehind()
    {
        using var stack = this.OpenStack();

        Assert.Throws<InvalidOperationException>(() => stack.Add(writer =>
        {
            writer.SetLimits(1, 1);
            writer.AddRef(Ref("refs/heads/main", 1, Id(1)));
            throw new InvalidOperationException();
        }));

        Assert.Empty(System.IO.Directory.GetFiles(this.Directory));
    }

    [Fact]
    public void TableBeforeTheNextUpdateIndexIsRejected()
    {
        using var stack = this.OpenStack();

        AddRef(stack, "refs/heads/a", 1);

        var e = Assert.Throws<ReftableException>(() => stack.Add(writer =>
        {
            writer.SetLimits(1, 1);
            writer.AddRef(Ref("refs/heads/b", 1, Id(2)));
        }));

        Assert.Equal(ReftableError.Api, e.Error);
        Assert.Single(this.TableFiles());
    }

    [Fact]
    public void EmptyTableIsNotAdded()
    {
        using var stack = this.OpenStack();

        stack.Add(writer => writer.SetLimits(1, 1));

        Assert.Empty(stack.Tables);
        Assert.False(File.Exists(Path.Combine(this.Directory, "tables.list")));
        Assert.Empty(System.IO.Directory.GetFiles(this.Directory));
    }

    [Fact]
    public void ReloadCallsTheCallback()
    {
        int reloads = 0;
        using var stack = this.OpenStack(new ReftableStackOptions { OnReload = () => reloads++ });

        Assert.Equal(1, reloads);

        AddRef(stack, "refs/heads/main", 1, NoAutoCompact);

        Assert.True(reloads >= 2);
    }

    [Fact]
    public void LogsAreReadNewestFirst()
    {
        using var stack = this.OpenStack();

        for (int i = 1; i <= 3; i++)
        {
            int value = i;

            stack.Add(writer =>
            {
                ulong index = stack.NextUpdateIndex;

                writer.SetLimits(index, index);
                writer.AddLog(Log("refs/heads/main", index, Id(value - 1), Id(value)));
            });
        }

        Assert.True(stack.TryReadLog("refs/heads/main", out var newest));
        Assert.Equal(Id(3), newest.NewId);
        Assert.False(stack.TryReadLog("refs/heads/other", out _));

        using var iterator = stack.CreateLogIterator();
        iterator.SeekLog("refs/heads/main");
        Assert.Equal([3UL, 2UL, 1UL], iterator.EnumerateLogs().Select(l => l.UpdateIndex));
    }

    [Fact]
    public void DeletedRefIsGone()
    {
        using var stack = this.OpenStack();

        AddRef(stack, "refs/heads/main", 1, NoAutoCompact);
        DeleteRef(stack, "refs/heads/main", NoAutoCompact);

        Assert.False(stack.TryReadRef("refs/heads/main", out _));
        Assert.Equal(2, stack.Tables.Count);
    }

    #endregion

    #region Loading

    [Fact]
    public void MissingListedTableIsAnError()
    {
        File.WriteAllText(Path.Combine(this.Directory, "tables.list"), "0x000000000001-0x000000000001-12345678.ref\n");

        var e = Assert.Throws<ReftableException>(() => this.OpenStack());

        Assert.Equal(ReftableError.NotExist, e.Error);
    }

    [Fact]
    public void TableOfAnotherHashIsAFormatError()
    {
        using (var stack = this.OpenStack())
        {
            AddRef(stack, "refs/heads/main", 1);
        }

        var e = Assert.Throws<ReftableException>(() => this.OpenStack(new ReftableStackOptions { IdType = GitObjectIDType.SHA256 }));

        Assert.Equal(ReftableError.Format, e.Error);
    }

    [Fact]
    public void Sha256StackRoundTrips()
    {
        var options = new ReftableStackOptions { IdType = GitObjectIDType.SHA256 };

        using (var stack = this.OpenStack(options))
        {
            stack.Add(writer =>
            {
                writer.SetLimits(1, 1);
                writer.AddRef(Ref("refs/heads/main", 1, Id(7, GitObjectIDType.SHA256)));
            });
        }

        using var reopened = this.OpenStack(options);

        Assert.True(reopened.TryReadRef("refs/heads/main", out var reference));
        Assert.Equal(Id(7, GitObjectIDType.SHA256), reference.Value);
    }

    #endregion

    #region Compaction

    [Theory]
    [InlineData(new ulong[] { 512, 64, 17, 16, 9, 9, 9, 16, 2, 16 }, 1, 10)]
    [InlineData(new ulong[] { 64, 32, 16, 8, 4, 2 }, 0, 0)]
    [InlineData(new ulong[] { 64, 32, 16, 8, 4, 3, 1 }, 0, 6)]
    [InlineData(new ulong[] { 128, 32, 16, 8, 4, 3, 1 }, 1, 6)]
    [InlineData(new ulong[] { 5 }, 0, 0)]
    public void CompactionSegmentRestoresTheGeometricSequence(ulong[] sizes, int start, int end)
    {
        var segment = ReftableStack.SuggestCompactionSegment(sizes, 2);

        Assert.Equal(start, segment.Start);
        Assert.Equal(end, segment.End);
    }

    [Fact]
    public void AutoCompactionKeepsTheStackSmall()
    {
        using var stack = this.OpenStack();
        const int count = 100;

        for (int i = 0; i < count; i++)
        {
            AddRef(stack, $"refs/heads/branch{i:D3}", i);

            // Logarithmic in the number of additions
            Assert.True(stack.Tables.Count <= 2 * (int)Math.Ceiling(Math.Log2(i + 2)), $"{stack.Tables.Count} tables after {i + 1} additions");
        }

        Assert.Equal(stack.Tables.Count, this.TableFiles().Length);

        using var iterator = stack.CreateRefIterator();
        iterator.SeekRef("");
        Assert.Equal(count, iterator.EnumerateRefs().Count());
    }

    [Fact]
    public void DisabledAutoCompactionKeepsEveryTable()
    {
        using var stack = this.OpenStack();

        for (int i = 0; i < 5; i++)
        {
            AddRef(stack, $"refs/heads/branch{i}", i, NoAutoCompact);
        }

        Assert.Equal(5, stack.Tables.Count);
        Assert.True(stack.IsCompactionRequired(useHeuristics: false));
        Assert.True(stack.IsCompactionRequired(useHeuristics: true));
    }

    [Fact]
    public void CompactAllMergesIntoOneTable()
    {
        using var stack = this.OpenStack();

        for (int i = 0; i < 5; i++)
        {
            AddRef(stack, $"refs/heads/branch{i}", i, NoAutoCompact);
        }

        stack.CompactAll();

        string name = Assert.Single(this.ListedTables());

        Assert.StartsWith("0x000000000001-0x000000000005-", name);
        Assert.Equal([name], this.TableFiles());
        Assert.Equal(6UL, stack.NextUpdateIndex);
        Assert.False(stack.IsCompactionRequired(useHeuristics: false));

        for (int i = 0; i < 5; i++)
        {
            Assert.True(stack.TryReadRef($"refs/heads/branch{i}", out _));
        }

        Assert.Equal(1, stack.CompactionStats.Attempts);
        Assert.Equal(0, stack.CompactionStats.Failures);
    }

    [Fact]
    public void CompactingTheBottomDropsTombstones()
    {
        using var stack = this.OpenStack();

        AddRef(stack, "refs/heads/kept", 1, NoAutoCompact);
        AddRef(stack, "refs/heads/gone", 2, NoAutoCompact);
        DeleteRef(stack, "refs/heads/gone", NoAutoCompact);

        stack.CompactAll();

        using var iterator = stack.Merged.CreateRefIterator();
        iterator.SeekRef("");

        // The merged table here keeps deletions, but there are none left
        Assert.Equal(["refs/heads/kept"], iterator.EnumerateRefs().Select(r => r.RefName));
    }

    [Fact]
    public void CompactingToNothingEmptiesTheStack()
    {
        using var stack = this.OpenStack();

        AddRef(stack, "refs/heads/gone", 1, NoAutoCompact);
        DeleteRef(stack, "refs/heads/gone", NoAutoCompact);

        stack.CompactAll();

        Assert.Empty(stack.Tables);
        Assert.Empty(this.ListedTables());
        Assert.Empty(this.TableFiles());
    }

    [Fact]
    public void CompactionExpiresLogs()
    {
        using var stack = this.OpenStack();

        for (int i = 1; i <= 4; i++)
        {
            int value = i;

            stack.Add(writer =>
            {
                ulong index = stack.NextUpdateIndex;

                writer.SetLimits(index, index);
                writer.AddLog(Log("refs/heads/main", index, Id(value - 1), Id(value)));
            }, NoAutoCompact);
        }

        // Log times are 1_700_000_000 + update index
        stack.CompactAll(expiry: new ReftableLogExpiry { Time = 1_700_000_003 });

        using var iterator = stack.CreateLogIterator();
        iterator.SeekLog("refs/heads/main");
        Assert.Equal([4UL, 3UL], iterator.EnumerateLogs().Select(l => l.UpdateIndex));

        stack.CompactAll(expiry: new ReftableLogExpiry { MinUpdateIndex = 4 });

        using var expired = stack.CreateLogIterator();
        expired.SeekLog("refs/heads/main");
        Assert.Equal([4UL], expired.EnumerateLogs().Select(l => l.UpdateIndex));
    }

    [Fact]
    public void CompactingAnOutdatedStackFails()
    {
        using var writer = this.OpenStack();

        AddRef(writer, "refs/heads/a", 1, NoAutoCompact);

        using var stale = this.OpenStack();

        AddRef(writer, "refs/heads/b", 2, NoAutoCompact);

        // Compacting the single table it knows (expiry makes that worthwhile) finds the stack changed
        var e = Assert.Throws<ReftableException>(() => stale.CompactAll(expiry: new ReftableLogExpiry()));

        Assert.Equal(ReftableError.Outdated, e.Error);
        Assert.Equal(2, this.ListedTables().Length);
    }

    [Fact]
    public void LockedTableStopsCompactAll()
    {
        using var stack = this.OpenStack();

        AddRef(stack, "refs/heads/a", 1, NoAutoCompact);
        AddRef(stack, "refs/heads/b", 2, NoAutoCompact);

        File.WriteAllText(Path.Combine(this.Directory, stack.Tables[0].Name + ".lock"), "");

        var e = Assert.Throws<ReftableException>(() => stack.CompactAll());

        Assert.Equal(ReftableError.Lock, e.Error);
        Assert.Equal(1, stack.CompactionStats.Failures);
        Assert.Equal(2, this.ListedTables().Length);
        Assert.False(File.Exists(Path.Combine(this.Directory, "tables.list.lock")));
    }

    [Fact]
    public void AutoCompactionWorksAroundLockedTables()
    {
        using var stack = this.OpenStack();

        for (int i = 0; i < 3; i++)
        {
            AddRef(stack, $"refs/heads/branch{i}", i, NoAutoCompact);
        }

        // Another process compacting the oldest table
        File.WriteAllText(Path.Combine(this.Directory, stack.Tables[0].Name + ".lock"), "");

        // Best effort: the tables after the locked one are compacted
        AddRef(stack, "refs/heads/branch3", 3);

        Assert.Equal(2, stack.Tables.Count);

        for (int i = 0; i < 4; i++)
        {
            Assert.True(stack.TryReadRef($"refs/heads/branch{i}", out _));
        }
    }

    #endregion

    #region Table lifetimes and the up-to-date check

    [Fact]
    public void IteratorKeepsItsTablesAcrossReloads()
    {
        using var stack = this.OpenStack();

        AddRef(stack, "refs/heads/a", 1, NoAutoCompact);
        AddRef(stack, "refs/heads/b", 2, NoAutoCompact);

        using var iterator = stack.CreateRefIterator();
        iterator.SeekRef("");

        // Compaction replaces and releases the stack's tables; the iterator still reads its own
        stack.CompactAll();

        Assert.Single(stack.Tables);
        Assert.Equal(["refs/heads/a", "refs/heads/b"], iterator.EnumerateRefs().Select(r => r.RefName));
    }

    [Fact]
    public void LastReferenceReleasesTheMapping()
    {
        using (var stack = this.OpenStack())
        {
            AddRef(stack, "refs/heads/a", 1);
        }

        string name = this.ListedTables()[0];
        var table = ReftableTable.Open(Path.Combine(this.Directory, name), name);
        var iterator = table.CreateRefIterator();

        table.DecRef();

        // The iterator's reference keeps the table readable
        iterator.SeekRef("refs/heads/a");
        Assert.True(iterator.NextRef(out _));

        iterator.Dispose();

        // Released: no new references
        var e = Assert.Throws<ReftableException>(() =>
        {
            using var again = new ReftableTableIterator(table);
        });

        Assert.Equal(ReftableError.Api, e.Error);
    }

    [Fact]
    public void MappedTableCanBeDeleted()
    {
        using var stack = this.OpenStack();

        AddRef(stack, "refs/heads/a", 1);

        string path = Path.Combine(this.Directory, stack.Tables[0].Name);

        // Like a compacting process removing a table another process has open
        File.Delete(path);

        Assert.False(File.Exists(path));
        Assert.True(stack.TryReadRef("refs/heads/a", out _));
    }

    [Fact]
    public void UpToDateCheckNoticesAReplacedList()
    {
        using var stack = this.OpenStack();
        using var other = this.OpenStack();

        AddRef(stack, "refs/heads/a", 1, NoAutoCompact);

        Assert.True(stack.IsUpToDate(skipIfLocked: false));

        AddRef(other, "refs/heads/b", 2, NoAutoCompact);

        Assert.False(stack.IsUpToDate(skipIfLocked: false));

        stack.Reload();

        Assert.True(stack.IsUpToDate(skipIfLocked: false));

        // A removed list means out of date for a stack with tables
        File.Delete(Path.Combine(this.Directory, "tables.list"));

        Assert.False(stack.IsUpToDate(skipIfLocked: false));
    }

    #endregion

    #region Cleanup

    [Fact]
    public void CleanRemovesStaleTablesOnly()
    {
        using var stack = this.OpenStack();

        AddRef(stack, "refs/heads/a", 1, NoAutoCompact);
        AddRef(stack, "refs/heads/b", 2, NoAutoCompact);

        // A stale table covered by the stack, and one from a concurrent addition ahead of it
        File.Copy(Path.Combine(this.Directory, stack.Tables[0].Name), Path.Combine(this.Directory, "0x000000000001-0x000000000001-deadbeef.ref"));

        using (var ahead = new FileStream(Path.Combine(this.Directory, "0x000000000003-0x000000000003-deadbeef.ref"), FileMode.CreateNew))
        {
            var writer = new ReftableWriter(ahead, GitObjectIDType.SHA1);
            writer.SetLimits(3, 3);
            writer.AddRef(Ref("refs/heads/c", 3, Id(3)));
            writer.Close();
        }

        stack.Clean();

        Assert.Equal([.. stack.Tables.Select(t => t.Name).Append("0x000000000003-0x000000000003-deadbeef.ref").Order()], this.TableFiles());
    }

    [Fact]
    public void DisposeRemovesTablesCompactedAwayByOthers()
    {
        using var stale = this.OpenStack();
        using var other = this.OpenStack();

        AddRef(other, "refs/heads/a", 1, NoAutoCompact);
        AddRef(other, "refs/heads/b", 2, NoAutoCompact);
        stale.Reload();

        // Simulate the compacting process having been unable to delete the files
        var oldTables = stale.Tables.Select(t => t.Name).ToList();
        var copies = oldTables.Select(name => File.ReadAllBytes(Path.Combine(this.Directory, name))).ToList();

        other.CompactAll();

        for (int i = 0; i < oldTables.Count; i++)
        {
            File.WriteAllBytes(Path.Combine(this.Directory, oldTables[i]), copies[i]);
        }

        // Readers keep working on the tables they loaded
        Assert.True(stale.TryReadRef("refs/heads/a", out _));

        stale.Dispose();

        Assert.Equal(this.ListedTables(), this.TableFiles());
    }

    [FactOnUnix]
    public void DefaultPermissionsApplyToNewFiles()
    {
        using var stack = this.OpenStack();
        var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;

        AddRef(stack, "refs/heads/main", 1, new ReftableWriteOptions { DefaultPermissions = mode });

        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Equal(mode, File.GetUnixFileMode(Path.Combine(this.Directory, stack.Tables[0].Name)));
        Assert.Equal(mode, File.GetUnixFileMode(Path.Combine(this.Directory, "tables.list")));
    }

    #endregion
}
