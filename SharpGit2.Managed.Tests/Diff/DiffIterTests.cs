using SharpGit2.Managed.Diff;

using static SharpGit2.Managed.Tests.Diff.DiffHelpers;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Tests of diff iteration, including racy file timestamps.
/// </summary>
public class DiffIterTests : SharpGit2RepositoryTestBase
{
    private GitRepository Sandbox(string fixture)
    {
        this.InitSandbox(nameof(DiffIterTests), null, fixture);
        return this.Repository;
    }

    [Fact]
    public void Create()
    {
        var repo = this.Sandbox("attr");

        var diff = GitDiff.IndexToWorkDir(repo);

        for (int d = 0; d < diff.Count; d++)
        {
            Assert.NotNull(diff[d]);
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => diff[diff.Count]);
    }

    [Fact]
    public void IterateFiles1()
    {
        var repo = this.Sandbox("attr");

        var diff = GitDiff.IndexToWorkDir(repo);

        Assert.Equal(6, diff.Count);
        Assert.Equal(6, CountFiles(diff).Files);
    }

    [Fact]
    public void IterateFiles2()
    {
        var repo = this.Sandbox("status");

        var diff = GitDiff.IndexToWorkDir(repo);

        Assert.Equal(8, diff.Count);
        Assert.Equal(8, diff.Count());
    }

    [Fact]
    public void IterateFilesProgress()
    {
        var repo = this.Sandbox("status");

        var diff = GitDiff.IndexToWorkDir(repo);

        Assert.True(diff.Count > 1);
        Assert.Equal(diff.Count, CountFiles(diff).Files);
    }

    private static GitDiffOptions StatusOptions(long maxSize = 0) => new()
    {
        ContextLines = 3,
        InterhunkLines = 1,
        Flags = GitDiffOptionFlags.IncludeIgnored | GitDiffOptionFlags.IncludeUntracked,
        MaxSize = maxSize
    };

    [Fact]
    public void IterateFilesAndHunks()
    {
        var repo = this.Sandbox("status");

        var diff = GitDiff.IndexToWorkDir(repo, null, StatusOptions());

        int files = 0, hunks = 0;

        for (int d = 0; d < diff.Count; d++)
        {
            var patch = diff.GetPatch(d);
            Assert.NotNull(patch);

            files++;
            hunks += patch.Hunks.Count;
        }

        Assert.Equal(13, files);
        Assert.Equal(8, hunks);
    }

    [Fact]
    public void MaxSizeThreshold()
    {
        var repo = this.Sandbox("status");

        (int Files, int Binary, int Hunks) Count(GitDiff diff)
        {
            int files = 0, binary = 0, hunks = 0;

            for (int d = 0; d < diff.Count; d++)
            {
                var patch = diff.GetPatch(d)!;

                files++;
                hunks += patch.Hunks.Count;

                // Every delta is known to be binary or not once its patch is made
                Assert.True((patch.Delta.Flags & (GitDiffFlags.Binary | GitDiffFlags.NotBinary)) != 0);

                if ((patch.Delta.Flags & GitDiffFlags.Binary) != 0)
                {
                    binary++;
                }
            }

            return (files, binary, hunks);
        }

        Assert.Equal((13, 0, 8), Count(GitDiff.IndexToWorkDir(repo, null, StatusOptions())));

        // With a low size threshold, anything over 50 bytes counts as binary. Three files are over it:
        // staged_changes_file_deleted, staged_changes_modified_file and staged_new_file_modified_file
        Assert.Equal((13, 3, 5), Count(GitDiff.IndexToWorkDir(repo, null, StatusOptions(maxSize: 50))));
    }

    [Fact]
    public void IterateAll()
    {
        var repo = this.Sandbox("status");

        var diff = GitDiff.IndexToWorkDir(repo, null, StatusOptions());

        int files = 0, hunks = 0, lines = 0;

        for (int d = 0; d < diff.Count; d++)
        {
            var patch = diff.GetPatch(d)!;
            files++;

            foreach (var hunk in patch.Hunks)
            {
                hunks++;

                foreach (var line in hunk.Lines)
                {
                    Assert.False(line.Content.IsEmpty);
                    lines++;
                }
            }
        }

        Assert.Equal(13, files);
        Assert.Equal(8, hunks);
        Assert.Equal(14, lines);
    }

    [Fact]
    public void IterateRandomlyWhileSavingState()
    {
        // Patches stay usable after other patches are made (and after the diff is gone): they're counted only when
        // they leave a small cache, in a pseudo-random order
        var repo = this.Sandbox("status");

        var diff = GitDiff.IndexToWorkDir(repo, null, StatusOptions());

        const int patchCache = 5;
        var patches = new GitPatch?[patchCache];
        var random = new Random(121212);
        int files = 0, hunks = 0, lines = 0;

        void IterateOverPatch(GitPatch patch)
        {
            files++;
            hunks += patch.Hunks.Count;

            // In reverse, just because we can
            for (int h = patch.Hunks.Count - 1; h >= 0; h--)
            {
                lines += patch.Hunks[h].Lines.Count;
            }
        }

        int p = random.Next(patchCache);

        for (int d = 0; d < diff.Count; d++)
        {
            var old = patches[p];
            patches[p] = diff.GetPatch(d);
            Assert.NotNull(patches[p]);

            if (old != null)
            {
                IterateOverPatch(old);
            }

            p = random.Next(patchCache);
        }

        diff = null;

        foreach (var patch in patches)
        {
            if (patch != null)
            {
                IterateOverPatch(patch);
            }
        }

        Assert.Equal(13, files);
        Assert.Equal(8, hunks);
        Assert.Equal(14, lines);
    }

    // The output of `git diff` on the status test data
    private static readonly string[] ExpectedPatchText =
    [
        "diff --git a/file_deleted b/file_deleted\n"
        + "deleted file mode 100644\n"
        + "index 5452d32..0000000\n"
        + "--- a/file_deleted\n"
        + "+++ /dev/null\n"
        + "@@ -1 +0,0 @@\n"
        + "-file_deleted\n",
        "diff --git a/modified_file b/modified_file\n"
        + "index 452e424..0a53963 100644\n"
        + "--- a/modified_file\n"
        + "+++ b/modified_file\n"
        + "@@ -1 +1,2 @@\n"
        + " modified_file\n"
        + "+modified_file\n",
        "diff --git a/staged_changes_file_deleted b/staged_changes_file_deleted\n"
        + "deleted file mode 100644\n"
        + "index a6be623..0000000\n"
        + "--- a/staged_changes_file_deleted\n"
        + "+++ /dev/null\n"
        + "@@ -1,2 +0,0 @@\n"
        + "-staged_changes_file_deleted\n"
        + "-staged_changes_file_deleted\n",
        "diff --git a/staged_changes_modified_file b/staged_changes_modified_file\n"
        + "index 906ee77..011c344 100644\n"
        + "--- a/staged_changes_modified_file\n"
        + "+++ b/staged_changes_modified_file\n"
        + "@@ -1,2 +1,3 @@\n"
        + " staged_changes_modified_file\n"
        + " staged_changes_modified_file\n"
        + "+staged_changes_modified_file\n",
        "diff --git a/staged_new_file_deleted_file b/staged_new_file_deleted_file\n"
        + "deleted file mode 100644\n"
        + "index 90b8c29..0000000\n"
        + "--- a/staged_new_file_deleted_file\n"
        + "+++ /dev/null\n"
        + "@@ -1 +0,0 @@\n"
        + "-staged_new_file_deleted_file\n",
        "diff --git a/staged_new_file_modified_file b/staged_new_file_modified_file\n"
        + "index ed06290..8b090c0 100644\n"
        + "--- a/staged_new_file_modified_file\n"
        + "+++ b/staged_new_file_modified_file\n"
        + "@@ -1 +1,2 @@\n"
        + " staged_new_file_modified_file\n"
        + "+staged_new_file_modified_file\n",
        "diff --git a/subdir/deleted_file b/subdir/deleted_file\n"
        + "deleted file mode 100644\n"
        + "index 1888c80..0000000\n"
        + "--- a/subdir/deleted_file\n"
        + "+++ /dev/null\n"
        + "@@ -1 +0,0 @@\n"
        + "-subdir/deleted_file\n",
        "diff --git a/subdir/modified_file b/subdir/modified_file\n"
        + "index a619198..57274b7 100644\n"
        + "--- a/subdir/modified_file\n"
        + "+++ b/subdir/modified_file\n"
        + "@@ -1 +1,2 @@\n"
        + " subdir/modified_file\n"
        + "+subdir/modified_file\n"
    ];

    [Fact]
    public void IterateAndGeneratePatchText()
    {
        var repo = this.Sandbox("status");

        var diff = GitDiff.IndexToWorkDir(repo);
        Assert.Equal(8, diff.Count);

        for (int d = 0; d < diff.Count; d++)
        {
            Assert.Equal(ExpectedPatchText[d], diff.GetPatch(d)!.ToText());
        }
    }

    private static GitDiffNotifyCallback ExpectStatuses((string Path, GitDeltaType Status)[] expected, Action? first = null)
    {
        return (_, delta, _) =>
        {
            first?.Invoke();
            first = null;

            var match = Assert.Single(expected, e => e.Path == delta.NewFile.Path);
            Assert.Equal(match.Status, delta.Status);
            return true;
        };
    }

    [Fact]
    public void RaceBasic()
    {
        var repo = this.Sandbox("diff");

        Directory.CreateDirectory(Path.Combine(this.SandboxPath, "zzzzz"));

        var options = new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeIgnored | GitDiffOptionFlags.RecurseUntrackedDirectories,
            Notify = ExpectStatuses([
                ("another.txt", GitDeltaType.Modified),
                ("readme.txt", GitDeltaType.Modified),
                ("zzzzz/", GitDeltaType.Ignored)])
        };

        GitDiff.IndexToWorkDir(repo, null, options);
    }

    [Fact]
    public void RaceRacy()
    {
        // Deleting a directory after the initial read, before it's visited, must not break the walk
        var repo = this.Sandbox("diff");

        string directory = Path.Combine(this.SandboxPath, "zzzzz");
        Directory.CreateDirectory(directory);

        var options = new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeIgnored | GitDiffOptionFlags.RecurseUntrackedDirectories,
            Notify = ExpectStatuses(
                [("another.txt", GitDeltaType.Modified), ("readme.txt", GitDeltaType.Modified)],
                () => Directory.Delete(directory))
        };

        GitDiff.IndexToWorkDir(repo, null, options);
    }
}
