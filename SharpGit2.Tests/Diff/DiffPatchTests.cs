using System.Text;

using SharpGit2.Managed.Diff;

using static SharpGit2.Managed.Tests.Diff.DiffHelpers;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Tests of patches made from diffs.
/// </summary>
/// <remarks>
/// Some tests use an empty repository configuration; here the fixture's configuration is kept.
/// </remarks>
public class DiffPatchTests : SharpGit2RepositoryTestBase
{
    private GitRepository Sandbox(string fixture)
    {
        this.InitSandbox(nameof(DiffPatchTests), null, fixture);
        return this.Repository;
    }

    private string Sandboxed(string path) => Path.Combine(this.SandboxPath, path);

    private const string ExpectedHeader =
        "diff --git a/subdir.txt b/subdir.txt\n"
        + "deleted file mode 100644\n"
        + "index e8ee89e..0000000\n"
        + "--- a/subdir.txt\n"
        + "+++ /dev/null\n";

    private const string ExpectedHunk = "@@ -1,2 +0,0 @@\n";

    private static void CheckRemoval(GitDiffPrintedLine printed)
    {
        var (delta, hunk, line) = printed;

        switch (line.Origin)
        {
            case GitDiffLineType.FileHDR:
                Assert.Equal(ExpectedHeader, line.ToString());
                Assert.Null(hunk);
                break;

            case GitDiffLineType.HunkHDR:
                Assert.Equal(ExpectedHunk, line.ToString());
                CheckHunk(hunk);
                break;

            case GitDiffLineType.Context:
            case GitDiffLineType.Deletion:
                CheckHunk(hunk);
                break;

            default:
                Assert.Fail($"unexpected line origin {line.Origin}");
                break;
        }

        Assert.Equal("subdir.txt", delta.OldFile.Path);
        Assert.Equal("subdir.txt", delta.NewFile.Path);
        Assert.Equal(GitDeltaType.Deleted, delta.Status);

        static void CheckHunk(GitDiffHunk? hunk)
        {
            Assert.NotNull(hunk);
            Assert.Equal((1, 2, 0, 0), (hunk.OldStart, hunk.OldLines, hunk.NewStart, hunk.NewLines));
        }
    }

    private GitDiff RemovalOfAFile()
    {
        // $ git diff 26a125e..735b6a2
        var repo = this.Sandbox("status");

        var one = ResolveCommitToTree(repo, "26a125e");
        var another = ResolveCommitToTree(repo, "735b6a2");

        return GitDiff.TreeToTree(repo, one, another);
    }

    [Fact]
    public void CanProperlyDisplayTheRemovalOfAFile()
    {
        var lines = this.RemovalOfAFile().Print(GitDiffFormat.Patch).ToList();

        Assert.Equal(4, lines.Count);

        foreach (var line in lines)
        {
            CheckRemoval(line);
        }
    }

    [Fact]
    public void CanCancelDiffPrint()
    {
        // Printing stops when the enumeration does
        int printed = 0;

        foreach (var line in this.RemovalOfAFile().Print(GitDiffFormat.Patch))
        {
            CheckRemoval(line);

            if (line.Line.Origin is GitDiffLineType.Context or GitDiffLineType.Deletion)
            {
                break;
            }

            printed++;
        }

        // The file and hunk headers, before the first line
        Assert.Equal(2, printed);
    }

    [Fact]
    public void ToStringOfPatch()
    {
        const string expected = "diff --git a/subdir.txt b/subdir.txt\ndeleted file mode 100644\nindex e8ee89e..0000000\n--- a/subdir.txt\n+++ /dev/null\n@@ -1,2 +0,0 @@\n-Is it a bird?\n-Is it a plane?\n";

        var diff = this.RemovalOfAFile();
        Assert.Single(diff);

        var patch = diff.GetPatch(0)!;

        Assert.Equal(expected, patch.ToText());

        Assert.Equal(31, patch.GetSize(false, false, false));
        Assert.Equal(31, patch.GetSize(true, false, false));
        Assert.Equal(31 + 16, patch.GetSize(true, true, false));
        Assert.Equal(expected.Length, patch.GetSize(true, true, true));
    }

    [Fact]
    public void ConfigOptions()
    {
        const string expected1 = "diff --git c/staged_changes_modified_file i/staged_changes_modified_file\nindex 70bd944..906ee77 100644\n--- c/staged_changes_modified_file\n+++ i/staged_changes_modified_file\n@@ -1 +1,2 @@\n staged_changes_modified_file\n+staged_changes_modified_file\n";
        const string expected2 = "diff --git i/staged_changes_modified_file w/staged_changes_modified_file\nindex 906ee77..011c344 100644\n--- i/staged_changes_modified_file\n+++ w/staged_changes_modified_file\n@@ -1,2 +1,3 @@\n staged_changes_modified_file\n staged_changes_modified_file\n+staged_changes_modified_file\n";
        const string expected3 = "diff --git staged_changes_modified_file staged_changes_modified_file\nindex 906ee77..011c344 100644\n--- staged_changes_modified_file\n+++ staged_changes_modified_file\n@@ -1,2 +1,3 @@\n staged_changes_modified_file\n staged_changes_modified_file\n+staged_changes_modified_file\n";
        const string expected4 = "diff --git staged_changes_modified_file staged_changes_modified_file\nindex 70bd9443ada0..906ee7711f4f 100644\n--- staged_changes_modified_file\n+++ staged_changes_modified_file\n@@ -1 +1,2 @@\n staged_changes_modified_file\n+staged_changes_modified_file\n";

        var repo = this.Sandbox("status");
        var one = ResolveCommitToTree(repo, "26a125e");
        var options = new GitDiffOptions { Pathspec = ["staged_changes_modified_file"] };

        repo.Config.Set("diff.mnemonicprefix", "true");

        var diff = GitDiff.TreeToIndex(repo, one, null, options);
        Assert.Single(diff);
        Assert.Equal(expected1, diff.GetPatch(0)!.ToText());

        diff = GitDiff.IndexToWorkDir(repo, null, options);
        Assert.Single(diff);
        Assert.Equal(expected2, diff.GetPatch(0)!.ToText());

        repo.Config.Set("diff.noprefix", "true");

        diff = GitDiff.IndexToWorkDir(repo, null, options);
        Assert.Single(diff);
        Assert.Equal(expected3, diff.GetPatch(0)!.ToText());

        repo.Config.Set("core.abbrev", 12);

        diff = GitDiff.TreeToIndex(repo, one, null, options);
        Assert.Single(diff);
        Assert.Equal(expected4, diff.GetPatch(0)!.ToText());
    }

    private static void AssertLine(GitDiffLine line, GitDiffLineType origin, string content, int oldLineNumber, int newLineNumber, long? contentOffset = null)
    {
        Assert.Equal(origin, line.Origin);
        Assert.Equal(content, line.ToString());
        Assert.Equal(oldLineNumber, line.OldLineNumber);
        Assert.Equal(newLineNumber, line.NewLineNumber);

        if (contentOffset is { } offset)
        {
            Assert.Equal(offset, line.ContentOffset);
        }
    }

    [Fact]
    public void HunksHaveCorrectLineNumbers()
    {
        const string newContent = "The Song of Seven Cities\n------------------------\n\nI WAS Lord of Cities very sumptuously builded.\nSeven roaring Cities paid me tribute from afar.\nIvory their outposts were--the guardrooms of them gilded,\nAnd garrisoned with Amazons invincible in war.\n\nThis is some new text;\nNot as good as the old text;\nBut here it is.\n\nSo they warred and trafficked only yesterday, my Cities.\nTo-day there is no mark or mound of where my Cities stood.\nFor the River rose at midnight and it washed away my Cities.\nThey are evened with Atlantis and the towns before the Flood.\n\nRain on rain-gorged channels raised the water-levels round them,\nFreshet backed on freshet swelled and swept their world from sight,\nTill the emboldened floods linked arms and, flashing forward, drowned them--\nDrowned my Seven Cities and their peoples in one night!\n\nLow among the alders lie their derelict foundations,\nThe beams wherein they trusted and the plinths whereon they built--\nMy rulers and their treasure and their unborn populations,\nDead, destroyed, aborted, and defiled with mud and silt!\n\nAnother replacement;\nBreaking up the poem;\nGenerating some hunks.\n\nTo the sound of trumpets shall their seed restore my Cities\nWealthy and well-weaponed, that once more may I behold\nAll the world go softly when it walks before my Cities,\nAnd the horses and the chariots fleeing from them as of old!\n\n  -- Rudyard Kipling\n";

        var repo = this.Sandbox("renames");
        string path = this.Sandboxed("songof7cities.txt");

        string oldContent = File.ReadAllText(path);
        File.WriteAllText(path, newContent);

        var head = repo.GetHeadTree();

        var diff = GitDiff.TreeToWorkDir(repo, head, new GitDiffOptions());
        Assert.Single(diff);

        var patch = diff.GetPatch(0)!;
        Assert.Equal(GitDeltaType.Modified, patch.Delta.Status);
        Assert.Equal(2, patch.Hunks.Count);

        // Hunk 0
        var hunk = patch.Hunks[0];
        Assert.Equal(18, hunk.Lines.Count);
        Assert.Equal((6, 15, 6, 9), (hunk.OldStart, hunk.OldLines, hunk.NewStart, hunk.NewLines));

        AssertLine(hunk.Lines[0], GitDiffLineType.Context, "Ivory their outposts were--the guardrooms of them gilded,\n", 6, 6, -1);
        AssertLine(hunk.Lines[3], GitDiffLineType.Deletion, "All the world went softly when it walked before my Cities--\n", 9, -1, 252);
        AssertLine(hunk.Lines[12], GitDiffLineType.Addition, "This is some new text;\n", -1, 9, 252);

        // Hunk 1
        hunk = patch.Hunks[1];
        Assert.Equal(18, hunk.Lines.Count);
        Assert.Equal((31, 15, 25, 9), (hunk.OldStart, hunk.OldLines, hunk.NewStart, hunk.NewLines));

        AssertLine(hunk.Lines[0], GitDiffLineType.Context, "My rulers and their treasure and their unborn populations,\n", 31, 25, -1);
        AssertLine(hunk.Lines[3], GitDiffLineType.Deletion, "The Daughters of the Palace whom they cherished in my Cities,\n", 34, -1, 1468);
        AssertLine(hunk.Lines[12], GitDiffLineType.Addition, "Another replacement;\n", -1, 28, 1066);

        // The line numbers when there's no newline
        File.WriteAllText(path, oldContent.TrimEnd(' ', '\t', '\n', '\v', '\f', '\r'));

        diff = GitDiff.TreeToWorkDir(repo, head, new GitDiffOptions());
        Assert.Single(diff);

        patch = diff.GetPatch(0)!;
        Assert.Equal(GitDeltaType.Modified, patch.Delta.Status);

        hunk = Assert.Single(patch.Hunks);
        Assert.Equal(6, hunk.Lines.Count);
        Assert.Equal((46, 4, 46, 4), (hunk.OldStart, hunk.OldLines, hunk.NewStart, hunk.NewLines));

        AssertLine(hunk.Lines[1], GitDiffLineType.Context, "And the horses and the chariots fleeing from them as of old!\n", 47, 47);
        AssertLine(hunk.Lines[2], GitDiffLineType.Context, "\n", 48, 48);
        AssertLine(hunk.Lines[3], GitDiffLineType.Deletion, "  -- Rudyard Kipling\n", 49, -1);
        AssertLine(hunk.Lines[4], GitDiffLineType.Addition, "  -- Rudyard Kipling", -1, 49);
        AssertLine(hunk.Lines[5], GitDiffLineType.DeleteEOFNL, "\n\\ No newline at end of file\n", -1, 49);
    }

    private void CheckSinglePatchStats(int hunks, int adds, int dels, int context, long[]? sizes = null, string? expected = null)
    {
        var diff = GitDiff.IndexToWorkDir(this.Repository!);
        Assert.Single(diff);

        var patch = diff.GetPatch(0)!;
        Assert.Equal(GitDeltaType.Modified, patch.Delta.Status);
        Assert.Equal(hunks, patch.Hunks.Count);

        Assert.Equal(new GitPatchLineStats(context, adds, dels), patch.LineStats);

        if (expected != null)
        {
            Assert.Equal(expected, patch.ToText());
            Assert.Equal(expected.Length, patch.GetSize(true, true, true));
        }

        if (sizes != null)
        {
            Assert.Equal(sizes[0], patch.GetSize(false, false, false));
            Assert.Equal(sizes[1], patch.GetSize(true, false, false));
            Assert.Equal(sizes[2], patch.GetSize(true, true, false));
        }

        // Walk the lines of each hunk with basic sanity checks
        foreach (var hunk in patch.Hunks)
        {
            int lastNew = -1, lastOld = -1;

            foreach (var line in hunk.Lines)
            {
                int step = line.Origin is GitDiffLineType.AddEOFNL or GitDiffLineType.DeleteEOFNL or GitDiffLineType.ContextEOFNL
                    ? 0
                    : 1;

                if (line.OldLineNumber >= 0)
                {
                    if (lastOld >= 0)
                    {
                        Assert.Equal(step, line.OldLineNumber - lastOld);
                    }

                    lastOld = line.OldLineNumber;
                }

                if (line.NewLineNumber >= 0)
                {
                    if (lastNew >= 0)
                    {
                        Assert.Equal(step, line.NewLineNumber - lastNew);
                    }

                    lastNew = line.NewLineNumber;
                }
            }
        }
    }

    [Fact]
    public void LineCountsWithEofnl()
    {
        // Pasted output of 'git diff', with the function context removed
        const string expected =
            "diff --git a/songof7cities.txt b/songof7cities.txt\n"
            + "index 378a7d9..3d0154e 100644\n"
            + "--- a/songof7cities.txt\n"
            + "+++ b/songof7cities.txt\n"
            + "@@ -42,7 +42,7 @@ With peoples undefeated of the dark, enduring blood.\n"
            + " \n"
            + " To the sound of trumpets shall their seed restore my Cities\n"
            + " Wealthy and well-weaponed, that once more may I behold\n"
            + "-All the world go softly when it walks before my Cities,\n"
            + "+#All the world go softly when it walks before my Cities,\n"
            + " And the horses and the chariots fleeing from them as of old!\n"
            + " \n"
            + "   -- Rudyard Kipling\n"
            + "\\ No newline at end of file\n";

        // The patch size without context, with context, and with the hunk headers
        long[] expectedSizes = [115, 119 + 115 + 114, 119 + 115 + 114 + 71];

        var repo = this.Sandbox("renames");
        string path = this.Sandboxed("songof7cities.txt");

        var content = new StringBuilder(File.ReadAllText(path));

        // Remove the first line
        content.Remove(0, content.ToString().IndexOf('\n') + 1);
        File.WriteAllText(path, content.ToString());

        this.CheckSinglePatchStats(1, 0, 1, 3);

        // Remove the trailing whitespace
        string trimmed = content.ToString().TrimEnd(' ', '\t', '\n', '\v', '\f', '\r');
        content.Clear().Append(trimmed);
        File.WriteAllText(path, content.ToString());

        this.CheckSinglePatchStats(2, 1, 2, 6);

        // Add trailing whitespace
        repo.Index.AddByPath("songof7cities.txt");
        repo.Index.Write();

        content.Append('\n');
        File.WriteAllText(path, content.ToString());

        this.CheckSinglePatchStats(1, 1, 1, 3);

        // No trailing whitespace as a context line: walk back five lines, and shift a '#' in (dropping the last '\n')
        string text = content.ToString();
        int scan = text.Length;

        for (int i = 0; i < 5; i++)
        {
            for (--scan; scan > 0 && text[scan] != '\n'; --scan)
            {
            }
        }

        Assert.True(scan > 0);

        text = text[..(scan + 1)] + "#" + text[(scan + 1)..^1];
        File.WriteAllText(path, text);

        this.CheckSinglePatchStats(1, 1, 1, 6, expectedSizes, expected);
    }

    private const string Utf8HunkHeader = "日本語日本語日本語日本語日本語日本語日本語日本語日本語日本語日本語日本語日本語\n";
    private const string Utf8TruncatedAHunkHeader = "日本語日本語日本語日本語日本語日本語日本語日本語日本\n";
    private const string Utf8TruncatedLHunkHeader = "日本語日本語日本語日本語日本語日本語日本語日本語日\n";

    [Fact]
    public void CanStripBadUtf8()
    {
        const string a = "A " + Utf8HunkHeader
            + "  B\n  C\n  D\n  E\n  F\n  G\n  H\n  I\n  J\n  K\n"
            + "L  " + Utf8HunkHeader
            + "  M\n  N\n  O\n  P\n  Q\n  R\n  S\n  T\n  U\n  V\n";

        const string b = "A " + Utf8HunkHeader
            + "  B\n  C\n  D\n  E modified\n  F\n  G\n  H\n  I\n  J\n  K\n"
            + "L  " + Utf8HunkHeader
            + "  M\n  N\n  O\n  P modified\n  Q\n  R\n  S\n  T\n  U\n  V\n";

        // The function names cut to 80 bytes end in the middle of a character: the partial character is dropped
        const string expected =
            "diff --git a/file b/file\n"
            + "index d0647c4..7827ce5 100644\n"
            + "--- a/file\n"
            + "+++ b/file\n"
            + "@@ -2,7 +2,7 @@ A " + Utf8TruncatedAHunkHeader
            + "   B\n   C\n   D\n-  E\n+  E modified\n   F\n   G\n   H\n"
            + "@@ -13,7 +13,7 @@ L  " + Utf8TruncatedLHunkHeader
            + "   M\n   N\n   O\n-  P\n+  P modified\n   Q\n   R\n   S\n";

        var patch = GitPatch.FromBuffers(Encoding.UTF8.GetBytes(a), null, Encoding.UTF8.GetBytes(b), null, new GitDiffOptions());

        Assert.Equal(expected, patch.ToText());
    }
}
