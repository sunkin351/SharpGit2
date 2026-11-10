using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.Iterator;

/// <summary>
/// Helpers for the iterator tests.
/// </summary>
internal static class IteratorAssert
{
    private const uint TreeMode = (uint)GitFileMode.Tree;

    private static void CheckEntry(in GitIndexEntry entry, bool noTrees, string[]? paths, int count)
    {
        if (noTrees)
        {
            Assert.NotEqual(TreeMode, entry.Mode);
        }

        if (paths != null)
        {
            string expected = paths[count];

            Assert.Equal(expected, entry.Path);

            if (expected.EndsWith('/'))
            {
                Assert.Equal(TreeMode, entry.Mode);
            }
            else
            {
                Assert.NotEqual(TreeMode, entry.Mode);
            }
        }
    }

    /// <summary>
    /// Checks the items of an iterator: a flat walk with advance, then (after a reset) a walk that goes into each
    /// directory.
    /// </summary>
    public static void ExpectItems(GitIterator i, int expectedFlat, string[]? flatPaths, int expectedTotal, string[]? totalPaths)
    {
        bool noTrees = (i.Flags & GitIteratorFlags.IncludeTrees) == 0;
        int count = 0;

        while (i.Advance(out var entry))
        {
            CheckEntry(in entry, noTrees, flatPaths, count);
            Assert.True(++count <= expectedFlat, $"more than {expectedFlat} items (at '{entry.Path}')");
        }

        Assert.False(i.Advance(out _));
        Assert.Equal(expectedFlat, count);

        i.Reset();
        count = 0;

        bool hasEntry = i.TryGetCurrent(out var current);

        while (hasEntry)
        {
            CheckEntry(in current, noTrees, totalPaths, count);

            if (current.Mode == TreeMode)
            {
                var result = i.AdvanceInto(out current);

                // NotFound if the directory is empty (or disappeared)
                Assert.True(result is GitIteratorResult.Entry or GitIteratorResult.NotFound or GitIteratorResult.Over, result.ToString());

                hasEntry = result == GitIteratorResult.NotFound ? i.Advance(out current) : result == GitIteratorResult.Entry;
            }
            else
            {
                hasEntry = i.Advance(out current);
            }

            if (++count >= expectedTotal)
            {
                break;
            }
        }

        Assert.False(i.Advance(out _));
        Assert.Equal(expectedTotal, count);
    }

    /// <summary>Checks advancing over a directory without going into it.</summary>
    public static void ExpectAdvanceOver(GitIterator i, string expectedPath, GitIteratorStatus expectedStatus)
    {
        Assert.True(i.TryGetCurrent(out var entry));
        Assert.Equal(expectedPath, entry.Path);

        i.AdvanceOver(out _, out var status);
        Assert.Equal(expectedStatus, status);
    }

    /// <summary>Checks advancing into a directory.</summary>
    public static void ExpectAdvanceInto(GitIterator i, string expectedPath)
    {
        Assert.True(i.TryGetCurrent(out var entry));
        Assert.Equal(expectedPath, entry.Path);

        if (GitIndexEntry.IsDirectoryMode(entry.Mode))
        {
            i.AdvanceInto(out _);
        }
        else
        {
            i.Advance(out _);
        }
    }

    public static GitIteratorOptions Options(GitIteratorFlags flags = 0, string? start = null, string? end = null, string?[]? pathList = null)
    {
        return new GitIteratorOptions { Flags = flags, Start = start, End = end, PathList = pathList };
    }
}
