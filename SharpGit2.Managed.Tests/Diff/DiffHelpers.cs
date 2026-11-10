using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// The file counts of a diff's expectations. The hunk and line counts come with patches.
/// </summary>
internal sealed class DiffExpects
{
    public int Files;

    /// <summary>The number of deltas of each status (indexed by <see cref="GitDeltaType"/>).</summary>
    public readonly int[] FileStatus = new int[11];

    public int this[GitDeltaType status] => this.FileStatus[(int)status];
}

internal static class DiffHelpers
{
    /// <summary>
    /// The tree of the commit with the (abbreviated) id.
    /// </summary>
    public static GitTree ResolveCommitToTree(GitRepository repo, string partialId)
    {
        var id = GitObjectID.Parse(partialId.PadRight(GitObjectID.SHA1HexSize, '0'), GitObjectIDType.SHA1);

        return (GitTree)repo.Objects.LookupPrefix(in id, (ushort)partialId.Length).Peel(GitObjectType.Tree);
    }

    /// <summary>
    /// Counts the deltas that the diff's options don't leave out, through the file callback.
    /// </summary>
    /// <param name="names">When given, the old path each counted delta must have, in order.</param>
    /// <param name="statuses">When given, the status each counted delta must have, in order.</param>
    public static DiffExpects CountFiles(GitDiff diff, string[]? names = null, GitDeltaType[]? statuses = null)
    {
        var expects = new DiffExpects();

        foreach (var delta in diff)
        {
            if (GitDiff.ShouldSkip(diff.Options, delta))
            {
                continue;
            }

            if (names != null)
            {
                Assert.Equal(names[expects.Files], delta.OldFile.Path);
            }

            if (statuses != null)
            {
                Assert.Equal(statuses[expects.Files], delta.Status);
            }

            expects.Files++;

            Assert.True(delta.Status <= GitDeltaType.Conflicted);
            expects.FileStatus[(int)delta.Status]++;
        }

        if (names != null)
        {
            Assert.Equal(names.Length, expects.Files);
        }

        return expects;
    }

    /// <summary>
    /// Asserts the file counts: the total, then the count of each listed status.
    /// </summary>
    public static void AssertCounts(
        DiffExpects expects,
        int files,
        int added = 0,
        int deleted = 0,
        int modified = 0,
        int ignored = 0,
        int untracked = 0,
        int unmodified = 0,
        int typeChange = 0,
        int conflicted = 0)
    {
        Assert.Equal(files, expects.Files);
        Assert.Equal(added, expects[GitDeltaType.Added]);
        Assert.Equal(deleted, expects[GitDeltaType.Deleted]);
        Assert.Equal(modified, expects[GitDeltaType.Modified]);
        Assert.Equal(ignored, expects[GitDeltaType.Ignored]);
        Assert.Equal(untracked, expects[GitDeltaType.Untracked]);
        Assert.Equal(unmodified, expects[GitDeltaType.Unmodified]);
        Assert.Equal(typeChange, expects[GitDeltaType.TypeChange]);
        Assert.Equal(conflicted, expects[GitDeltaType.Conflicted]);
    }
}
