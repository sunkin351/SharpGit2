using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Expected counts of a diff: its files, and its hunks and lines with patches.
/// </summary>
internal sealed class DiffExpects
{
    public int Files;
    public int FilesBinary;

    public int Hunks;
    public int HunkNewLines;
    public int HunkOldLines;

    public int Lines;
    public int LineContext;
    public int LineAdds;
    public int LineDels;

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
    /// Counts the files, hunks and lines of a diff through its file, binary, hunk and line callbacks.
    /// The files are counted after their patches are made.
    /// </summary>
    public static DiffExpects ForEach(GitDiff diff, string[]? names = null, GitDeltaType[]? statuses = null)
    {
        var expects = new DiffExpects();

        foreach (var patch in diff.EnumeratePatches())
        {
            CountPatch(patch, expects, names, statuses);
        }

        if (names != null)
        {
            Assert.Equal(names.Length, expects.Files);
        }

        return expects;
    }

    /// <summary>
    /// The callbacks for a diff of two blobs or buffers: like <see cref="ForEach"/> for one patch, except
    /// that nothing is called for an unmodified patch (unless the options include unmodified files).
    /// </summary>
    public static DiffExpects ForPatch(GitPatch patch, GitDiffOptions? options = null)
    {
        var expects = new DiffExpects();

        if (patch.Delta.Status == GitDeltaType.Unmodified
            && ((options?.Flags ?? 0) & GitDiffOptionFlags.IncludeUnmodified) == 0)
        {
            return expects;
        }

        CountPatch(patch, expects, null, null);
        return expects;
    }

    // Invokes the callbacks of the patch with the counting callbacks
    private static void CountPatch(GitPatch patch, DiffExpects expects, string[]? names, GitDeltaType[]? statuses)
    {
        var delta = patch.Delta;

        if (names != null)
        {
            Assert.Equal(names[expects.Files], delta.OldFile.Path);
        }

        if (statuses != null)
        {
            Assert.Equal(statuses[expects.Files], delta.Status);
        }

        expects.Files++;

        if ((delta.Flags & GitDiffFlags.Binary) != 0)
        {
            expects.FilesBinary++;
        }

        Assert.True(delta.Status <= GitDeltaType.Conflicted);
        expects.FileStatus[(int)delta.Status]++;

        // A binary file only gets the binary callback
        if ((delta.Flags & GitDiffFlags.Binary) != 0)
        {
            return;
        }

        foreach (var hunk in patch.Hunks)
        {
            Assert.DoesNotContain('\0', hunk.Header);

            expects.Hunks++;
            expects.HunkOldLines += hunk.OldLines;
            expects.HunkNewLines += hunk.NewLines;

            foreach (var line in hunk.Lines)
            {
                expects.Lines++;

                switch (line.Origin)
                {
                    case GitDiffLineType.Context:
                    case GitDiffLineType.ContextEOFNL:
                        expects.LineContext++;
                        break;
                    case GitDiffLineType.Addition:
                    case GitDiffLineType.AddEOFNL:
                        expects.LineAdds++;
                        break;
                    case GitDiffLineType.Deletion:
                    case GitDiffLineType.DeleteEOFNL:
                        expects.LineDels++;
                        break;
                }
            }
        }
    }

    /// <summary>
    /// Asserts the hunk and line counts.
    /// </summary>
    public static void AssertLines(DiffExpects expects, int hunks, int lines, int context, int adds, int dels)
    {
        Assert.Equal(hunks, expects.Hunks);
        Assert.Equal(lines, expects.Lines);
        Assert.Equal(context, expects.LineContext);
        Assert.Equal(adds, expects.LineAdds);
        Assert.Equal(dels, expects.LineDels);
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
        int conflicted = 0,
        int renamed = 0,
        int copied = 0)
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
        Assert.Equal(renamed, expects[GitDeltaType.Renamed]);
        Assert.Equal(copied, expects[GitDeltaType.Copied]);
    }
}
