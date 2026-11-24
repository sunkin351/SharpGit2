using SharpGit2.Managed.ReferenceDB.RefTable;

using static SharpGit2.Managed.Tests.RefTable.ReftableTestHelpers;

namespace SharpGit2.Managed.Tests.RefTable;

/// <summary>
/// Reading several tables as one.
/// </summary>
public class ReftableMergedTableTests
{
    private static ReftableTable RefTable(ulong updateIndex, params ReftableRefRecord[] refs) => WriteTable(writer =>
    {
        writer.SetLimits(updateIndex, updateIndex);
        writer.AddRefs(refs);
    }, name: $"table{updateIndex}.ref");

    [Fact]
    public void NewerTablesShadowOlderOnes()
    {
        var tables = new[]
        {
            RefTable(1, Ref("a", 1, Id(1)), Ref("b", 1, Id(1)), Ref("c", 1, Id(1))),
            RefTable(2, Ref("a", 2, Id(2)), Deletion("b", 2)),
            RefTable(3, Ref("c", 3, Id(3)), Ref("d", 3, Id(3))),
        };
        var merged = new ReftableMergedTable(tables, GitObjectIDType.SHA1);
        var iterator = merged.CreateRefIterator();

        iterator.SeekRef("");

        var refs = iterator.EnumerateRefs().ToList();

        // Deletions are produced unless suppressed
        Assert.Equal(["a@2", "b@2", "c@3", "d@3"], refs.Select(r => $"{r.RefName}@{r.UpdateIndex}"));
        Assert.True(refs[1].IsDeletion);
        Assert.Equal(1UL, merged.MinUpdateIndex);
        Assert.Equal(3UL, merged.MaxUpdateIndex);

        merged.SuppressDeletions = true;
        iterator = merged.CreateRefIterator();
        iterator.SeekRef("");

        Assert.Equal(["a", "c", "d"], iterator.EnumerateRefs().Select(r => r.RefName));
    }

    [Fact]
    public void SeekWorksAcrossTables()
    {
        var merged = new ReftableMergedTable(
        [
            RefTable(1, Ref("refs/heads/a", 1, Id(1)), Ref("refs/heads/c", 1, Id(1))),
            RefTable(2, Ref("refs/heads/b", 2, Id(2)), Ref("refs/heads/d", 2, Id(2))),
        ], GitObjectIDType.SHA1);
        var iterator = merged.CreateRefIterator();

        iterator.SeekRef("refs/heads/b");
        Assert.Equal(["refs/heads/b", "refs/heads/c", "refs/heads/d"], iterator.EnumerateRefs().Select(r => r.RefName));

        // Seeking again resets the iterator
        iterator.SeekRef("refs/heads/a");
        Assert.True(iterator.NextRef(out var first));
        Assert.Equal("refs/heads/a", first.RefName);
    }

    [Fact]
    public void LogsOfAllTablesAreMergedNewestFirst()
    {
        var older = WriteTable(writer =>
        {
            writer.SetLimits(1, 2);
            writer.AddLogs([Log("refs/heads/main", 1, Id(0), Id(1)), Log("refs/heads/main", 2, Id(1), Id(2))]);
        });
        var newer = WriteTable(writer =>
        {
            writer.SetLimits(3, 3);
            writer.AddLog(Log("refs/heads/main", 3, Id(2), Id(3)));
        });
        var iterator = new ReftableMergedTable([older, newer], GitObjectIDType.SHA1).CreateLogIterator();

        iterator.SeekLog("refs/heads/main");

        Assert.Equal([3UL, 2UL, 1UL], iterator.EnumerateLogs().Select(l => l.UpdateIndex));
    }

    [Fact]
    public void EmptyMergedTableYieldsNothing()
    {
        var iterator = new ReftableMergedTable([], GitObjectIDType.SHA1).CreateRefIterator();

        iterator.SeekRef("");
        Assert.False(iterator.Next(out _));
    }

    [Fact]
    public void TablesMustShareTheHash()
    {
        var sha1 = RefTable(1, Ref("a", 1, Id(1)));

        Assert.Equal(ReftableError.Format,
            Assert.Throws<ReftableException>(() => new ReftableMergedTable([sha1], GitObjectIDType.SHA256)).Error);
    }

    [Fact]
    public void ManyTablesMergeInOrder()
    {
        var random = new Random(1234);
        var tables = new List<ReftableTable>();
        var expected = new SortedDictionary<string, ulong>(StringComparer.Ordinal);

        for (ulong index = 1; index <= 20; index++)
        {
            var names = Enumerable.Range(0, 30).Select(_ => $"refs/heads/r{random.Next(200):D3}").Distinct().ToList();

            foreach (string name in names)
            {
                expected[name] = index;
            }

            tables.Add(RefTable(index, [.. names.Select(name => Ref(name, index, Id((int)index)))]));
        }

        var iterator = new ReftableMergedTable(tables, GitObjectIDType.SHA1).CreateRefIterator();
        iterator.SeekRef("");

        Assert.Equal(expected.Select(pair => $"{pair.Key}@{pair.Value}"), iterator.EnumerateRefs().Select(r => $"{r.RefName}@{r.UpdateIndex}"));
    }
}
