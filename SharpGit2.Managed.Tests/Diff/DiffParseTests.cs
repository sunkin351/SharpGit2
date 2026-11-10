using System.Text;

using SharpGit2.Managed.Diff;

using static SharpGit2.Managed.Tests.Diff.DiffHelpers;
using static SharpGit2.Managed.Tests.Diff.PatchCommon;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Tests of parsing diffs back from their text.
/// </summary>
public class DiffParseTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public void NonpatchesFailWithNotFound()
    {
        const string not = PatchNotAPatch;
        const string notWithLeading = "Leading text.\n" + PatchNotAPatch;
        const string notWithTrailing = PatchNotAPatch + "Trailing text.\n";
        const string notWithBoth = "Lead.\n" + PatchNotAPatch + "Trail.\n";

        Assert.Throws<GitPatchNotFoundException>(() => GitDiff.Parse(not));
        Assert.Throws<GitPatchNotFoundException>(() => GitDiff.Parse(notWithLeading));
        Assert.Throws<GitPatchNotFoundException>(() => GitDiff.Parse(notWithTrailing));
        Assert.Throws<GitPatchNotFoundException>(() => GitDiff.Parse(notWithBoth));
    }

    // Some random (legitimate) diffs around the invalid one
    private static void TestParseInvalidDiff(string invalidDiff)
    {
        string buffer = PatchOriginalToChangeFirstline
            + PatchBinaryDelta
            + invalidDiff
            + PatchOriginalToChangeMiddle
            + PatchBinaryLiteral;

        Assert.Throws<GitPatchException>(() => GitDiff.Parse(buffer));
    }

    [Fact]
    public void ExactRename()
    {
        const string content =
            "---\n"
            + " old_name.c => new_name.c | 0\n"
            + " 1 file changed, 0 insertions(+), 0 deletions(-)\n"
            + " rename old_name.c => new_name.c  (100%)\n"
            + "\n"
            + "diff --git a/old_name.c b/new_name.c\n"
            + "similarity index 100%\n"
            + "rename from old_name.c\n"
            + "rename to new_name.c\n"
            + "-- \n"
            + "2.9.3\n";

        GitDiff.Parse(content);
    }

    [Fact]
    public void EmptyFile()
    {
        const string content =
            "---\n"
            + " file | 0\n"
            + " 1 file changed, 0 insertions(+), 0 deletions(-)\n"
            + " created mode 100644 file\n"
            + "\n"
            + "diff --git a/file b/file\n"
            + "new file mode 100644\n"
            + "index 0000000..e69de29\n"
            + "-- \n"
            + "2.20.1\n";

        GitDiff.Parse(content);
    }

    [Fact]
    public void NoExtendedHeaders()
    {
        GitDiff.Parse(PatchNoExtendedHeaders);
    }

    [Fact]
    public void AddDeleteNoIndex()
    {
        const string content =
            "diff --git a/file.txt b/file.txt\n"
            + "new file mode 100644\n"
            + "--- /dev/null\n"
            + "+++ b/file.txt\n"
            + "@@ -0,0 +1,2 @@\n"
            + "+one\n"
            + "+two\n"
            + "diff --git a/otherfile.txt b/otherfile.txt\n"
            + "deleted file mode 100644\n"
            + "--- a/otherfile.txt\n"
            + "+++ /dev/null\n"
            + "@@ -1,1 +0,0 @@\n"
            + "-three\n";

        GitDiff.Parse(content);
    }

    [Fact]
    public void InvalidPatchesFails()
    {
        TestParseInvalidDiff(PatchCorruptMissingNewFile);
        TestParseInvalidDiff(PatchCorruptMissingOldFile);
        TestParseInvalidDiff(PatchCorruptNoChanges);
        TestParseInvalidDiff(PatchCorruptMissingHunkHeader);
    }

    private static int ModifiedDeltaCount(GitDiff diff) => diff.Count(static d => d.Status != GitDeltaType.Unmodified);

    /// <summary>
    /// Checks that two diffs have the same deltas, except for the unmodified ones, the sizes and the file
    /// flags: computed deltas have sizes and flags, and parsed deltas don't.
    /// </summary>
    private static void AssertDiffsEqual(GitDiff a, GitDiff b)
    {
        Assert.Equal(ModifiedDeltaCount(a), ModifiedDeltaCount(b));

        for (int i = 0, j = 0; i < a.Count && j < b.Count;)
        {
            var ad = a[i];
            var bd = b[j];

            if (ad.Status == GitDeltaType.Unmodified)
            {
                i++;
                continue;
            }

            if (bd.Status == GitDeltaType.Unmodified)
            {
                j++;
                continue;
            }

            Assert.Equal(ad.Status, bd.Status);
            Assert.Equal(ad.Flags, bd.Flags);
            Assert.Equal(ad.Similarity, bd.Similarity);
            Assert.Equal(ad.FileCount, bd.FileCount);

            // An empty id wasn't shown, because the contents are the same (like a pure rename or a mode change)
            if (ad.OldFile.IdAbbreviation != 0 && bd.OldFile.IdAbbreviation != 0)
            {
                Assert.Equal(ad.OldFile.IdAbbreviation, bd.OldFile.IdAbbreviation);
                Assert.Equal(ad.OldFile.Id, bd.OldFile.Id);
                Assert.Equal(ad.OldFile.Mode, bd.OldFile.Mode);
            }

            Assert.Equal(ad.OldFile.Path, bd.OldFile.Path);

            if (ad.NewFile.IdAbbreviation != 0 && bd.NewFile.IdAbbreviation != 0)
            {
                Assert.Equal(ad.NewFile.Id, bd.NewFile.Id);
                Assert.Equal(ad.NewFile.IdAbbreviation, bd.NewFile.IdAbbreviation);
                Assert.Equal(ad.NewFile.Mode, bd.NewFile.Mode);
            }

            Assert.Equal(ad.NewFile.Path, bd.NewFile.Path);

            i++;
            j++;
        }
    }

    private void TestTreeToTreeComputedToParsed(string sandbox, string aId, string bId, GitDiffOptionFlags diffFlags, GitDiffFindFlags findFlags)
    {
        this.CleanupSandbox();
        this.InitSandbox(nameof(DiffParseTests), null, sandbox);
        var repo = this.Repository!;

        var options = new GitDiffOptions
        {
            IdAbbreviation = GitObjectID.SHA1HexSize,
            Flags = GitDiffOptionFlags.ShowBinary | diffFlags
        };

        var a = ResolveCommitToTree(repo, aId);
        var b = ResolveCommitToTree(repo, bId);

        var computed = GitDiff.TreeToTree(repo, a, b, options);

        if (findFlags != 0)
        {
            computed.FindSimilar(new GitDiffFindOptions { Flags = findFlags });
        }

        byte[] computedText = computed.ToBytes(GitDiffFormat.Patch);

        var parsed = GitDiff.Parse(computedText);

        AssertDiffsEqual(computed, parsed);
    }

    [Fact]
    public void CanParseGeneratedDiff()
    {
        this.TestTreeToTreeComputedToParsed("diff", "d70d245e", "7a9e0b02", 0, 0);
        this.TestTreeToTreeComputedToParsed("unsymlinked.git", "806999", "a8595c", 0, 0);
        this.TestTreeToTreeComputedToParsed("diff", "d70d245ed97ed2aa596dd1af6536e4bfdb047b69", "7a9e0b02e63179929fed24f0a3e0f19168114d10", 0, 0);
        this.TestTreeToTreeComputedToParsed("unsymlinked.git", "7fccd7", "806999", 0, 0);
        this.TestTreeToTreeComputedToParsed("unsymlinked.git", "7fccd7", "a8595c", 0, 0);
        this.TestTreeToTreeComputedToParsed("attr", "605812a", "370fe9ec22", 0, 0);
        this.TestTreeToTreeComputedToParsed("attr", "f5b0af1fb4f5c", "370fe9ec22", 0, 0);
        this.TestTreeToTreeComputedToParsed("diff", "d70d245e", "d70d245e", 0, 0);
        this.TestTreeToTreeComputedToParsed(
            "diff_format_email",
            "873806f6f27e631eb0b23e4b56bea2bfac14a373",
            "897d3af16ca9e420cd071b1c4541bd2b91d04c8c",
            GitDiffOptionFlags.ShowBinary,
            0);
        this.TestTreeToTreeComputedToParsed(
            "diff_format_email",
            "897d3af16ca9e420cd071b1c4541bd2b91d04c8c",
            "873806f6f27e631eb0b23e4b56bea2bfac14a373",
            GitDiffOptionFlags.ShowBinary,
            0);
        this.TestTreeToTreeComputedToParsed(
            "renames",
            "31e47d8c1fa36d7f8d537b96158e3f024de0a9f2",
            "2bc7f351d20b53f1c72c16c4b036e491c478c49a",
            0,
            GitDiffFindFlags.FindRenames);
        this.TestTreeToTreeComputedToParsed(
            "renames",
            "31e47d8c1fa36d7f8d537b96158e3f024de0a9f2",
            "2bc7f351d20b53f1c72c16c4b036e491c478c49a",
            GitDiffOptionFlags.IncludeUnmodified,
            0);
        this.TestTreeToTreeComputedToParsed(
            "renames",
            "31e47d8c1fa36d7f8d537b96158e3f024de0a9f2",
            "2bc7f351d20b53f1c72c16c4b036e491c478c49a",
            GitDiffOptionFlags.IncludeUnmodified,
            GitDiffFindFlags.FindCopiesFromUnmodified | GitDiffFindFlags.ExactMatchOnly);
    }

    [Fact]
    public void GetPatchFromDiff()
    {
        this.InitSandbox(nameof(DiffParseTests), null, "diff");
        var repo = this.Repository!;

        var a = ResolveCommitToTree(repo, "d70d245ed97ed2aa596dd1af6536e4bfdb047b69");
        var b = ResolveCommitToTree(repo, "7a9e0b02e63179929fed24f0a3e0f19168114d10");

        var computed = GitDiff.TreeToTree(repo, a, b, new GitDiffOptions { Flags = GitDiffOptionFlags.ShowBinary });
        byte[] computedText = computed.ToBytes(GitDiffFormat.Patch);
        var patchComputed = computed.GetPatch(0)!;

        var parsed = GitDiff.Parse(computedText);
        var patchParsed = parsed.GetPatch(0)!;

        Assert.Equal(patchComputed.Hunks.Count, patchParsed.Hunks.Count);
    }

    [Fact]
    public void EofNlMissing()
    {
        const string patch =
            "diff --git a/.env b/.env\n"
            + "index f89e4c0..7c56eb7 100644\n"
            + "--- a/.env\n"
            + "+++ b/.env\n"
            + "@@ -1 +1 @@\n"
            + "-hello=12345\n"
            + "+hello=123456\n"
            + "\\ No newline at end of file\n";

        var diff = GitDiff.Parse(patch);
        var parsed = diff.GetPatch(0)!;

        Assert.Equal(GitDiffLineType.DeleteEOFNL, parsed.EnumerateLines().ElementAt(2).Origin);
    }

    [Fact]
    public void ForeachWorksWithParsedPatch()
    {
        const string patch =
            "diff --git a/obj1 b/obj2\n"
            + "index 1234567..7654321 10644\n"
            + "--- a/obj1\n"
            + "+++ b/obj2\n"
            + "@@ -1 +1 @@\n"
            + "-abcde\n"
            + "+12345\n";

        var diff = GitDiff.Parse(patch);

        Assert.Single(diff.EnumeratePatches());
    }

    [Fact]
    public void ParsingMinimalPatchSucceeds()
    {
        const string patch =
            "diff --git a/obj1 b/obj2\n"
            + "index 1234567..7654321 10644\n"
            + "--- a/obj1\n"
            + "+++ b/obj2\n"
            + "@@ -1 +1 @@\n"
            + "-a\n"
            + "+\n";

        Assert.Equal(patch, GitDiff.Parse(patch).ToText());
    }

    [Fact]
    public void PatchRoundtripSucceeds()
    {
        var patch = GitPatch.FromBuffers("a\n"u8.ToArray(), "obj1", "b\n"u8.ToArray(), "obj2");
        string patchText = patch.ToText();

        var diff = GitDiff.Parse(patchText);

        Assert.Equal(patchText, diff.ToText());
    }

    [Fact]
    public void BinaryPatchRoundtripSucceeds()
    {
        Assert.Equal(PatchBinaryLiteral, GitDiff.Parse(PatchBinaryLiteral).ToText());
    }

    private static void AssertLineInfo(int oldLineNumber, int newLineNumber, int lineCount, GitPatch patch, int hunkIndex, int lineIndex)
    {
        var line = patch.Hunks[hunkIndex].Lines[lineIndex];

        Assert.Equal(oldLineNumber, line.OldLineNumber);
        Assert.Equal(newLineNumber, line.NewLineNumber);
        Assert.Equal(lineCount, line.LineCount);
    }

    [Fact]
    public void Issue4672()
    {
        const string text =
            "diff --git a/a b/a\n"
            + "index 7f129fd..af431f2 100644\n"
            + "--- a/a\n"
            + "+++ b/a\n"
            + "@@ -3 +3 @@\n"
            + "-a contents 2\n"
            + "+a contents\n";

        var patch = GitDiff.Parse(text).GetPatch(0)!;
        int l = 0;

        AssertLineInfo(3, -1, 1, patch, 0, l++);
        AssertLineInfo(-1, 3, 1, patch, 0, l++);

        Assert.Equal(patch.Hunks[0].Lines.Count, l);
    }

    [Fact]
    public void LineInfo()
    {
        var patch = GitDiff.Parse(PatchOriginalToChangeMiddle).GetPatch(0)!;
        int l = 0;

        AssertLineInfo(3, 3, 1, patch, 0, l++);
        AssertLineInfo(4, 4, 1, patch, 0, l++);
        AssertLineInfo(5, 5, 1, patch, 0, l++);
        AssertLineInfo(6, -1, 1, patch, 0, l++);
        AssertLineInfo(-1, 6, 1, patch, 0, l++);
        AssertLineInfo(7, 7, 1, patch, 0, l++);
        AssertLineInfo(8, 8, 1, patch, 0, l++);
        AssertLineInfo(9, 9, 1, patch, 0, l++);

        Assert.Equal(patch.Hunks[0].Lines.Count, l);
    }

    [Fact]
    public void NewFileWithSpace()
    {
        var patch = GitDiff.Parse(PatchOriginalNewFileWithSpace).GetPatch(0)!;

        Assert.Null(patch.Options.OldPrefix);
        Assert.Null(patch.Delta.OldFile.Path);
        Assert.Equal("b/", patch.Options.NewPrefix);
        Assert.Equal("sp ace.txt", patch.Delta.NewFile.Path);
    }

    [Fact]
    public void NewFileWithSpaceAndRegeneratePatch()
    {
        GitDiff.Parse(PatchOriginalNewFileWithSpace).ToText();
    }

    [Fact]
    public void DeleteFileWithSpaceAndRegeneratePatch()
    {
        GitDiff.Parse(PatchDeleteFileWithSpace).ToText();
    }

    /// <summary>
    /// The header of these patches can't be split into paths, so the deleted file has no new path, and the
    /// added file no old path. Here the other path is used, which is what git prints for the same change.
    /// </summary>
    [Theory]
    [InlineData(
        PatchDeleteFileWithSpace,
        ":100644 000000 7898192... 0000000... D\tsp ace.txt\n",
        "D\tsp ace.txt\n",
        " sp ace.txt | 1 -\n 1 file changed, 1 deletion(-)\n delete mode 100644 sp ace.txt\n",
        "0       1       sp ace.txt\n")]
    [InlineData(
        PatchOriginalNewFileWithSpace,
        ":000000 100644 0000000... 7898192... A\tsp ace.txt\n",
        "A\tsp ace.txt\n",
        " sp ace.txt | 1 +\n 1 file changed, 1 insertion(+)\n create mode 100644 sp ace.txt\n",
        "1       0       sp ace.txt\n")]
    public void MissingPathPrintsTheOtherOneLikeGit(string patch, string raw, string nameStatus, string stat, string numstat)
    {
        var diff = GitDiff.Parse(patch);

        Assert.Equal(raw, diff.ToText(GitDiffFormat.Raw));
        Assert.Equal(nameStatus, diff.ToText(GitDiffFormat.NameStatus));
        Assert.Equal("sp ace.txt\n", diff.ToText(GitDiffFormat.NameOnly));

        var stats = diff.GetStats();
        Assert.Equal(stat, stats.ToText(GitDiffStatsFormats.Full | GitDiffStatsFormats.IncludeSummary));
        Assert.Equal(numstat, stats.ToText(GitDiffStatsFormats.Number));
    }

    [Fact]
    public void Crlf()
    {
        var delta = GitDiff.Parse(PatchCrlf).GetPatch(0)!.Delta;

        Assert.Equal("test-file", delta.OldFile.Path);
        Assert.Equal("test-file", delta.NewFile.Path);
    }

    [Fact]
    public void DeltasArePatchOrderAndBytesRoundtrip()
    {
        // The deltas keep the order of the patches, and a byte buffer parses like its string
        var diff = GitDiff.Parse(Encoding.UTF8.GetBytes(PatchMultipleFiles));

        Assert.Equal(diff.Count, diff.EnumeratePatches().Count());
        Assert.Equal(PatchMultipleFiles, diff.ToText());
    }
}

/// <summary>
/// Tests of patch ids.
/// </summary>
public class DiffPatchIdTests
{
    private static void VerifyPatchId(string diffContent, string expectedId)
    {
        var diff = GitDiff.Parse(diffContent);

        Assert.Equal(GitObjectID.Parse(expectedId, GitObjectIDType.SHA1), diff.GetPatchId());
    }

    [Fact]
    public void SimpleCommit()
    {
        VerifyPatchId(PatchSimpleCommit, "06094b1948b878b7d9ff7560b4eae672a014b0ec");
    }

    [Fact]
    public void DeletedFile()
    {
        VerifyPatchId(PatchDeleteOriginal, "d18507fe189f49c028b32c8c34e1ad98dd6a1aad");
        VerifyPatchId(PatchDeletedFile2Hunks, "f31412498a17e6c3fbc635f2c5f9aa3ef4c1a9b7");
    }

    [Fact]
    public void CreatedFile()
    {
        VerifyPatchId(PatchAddOriginal, "a7d39379308021465ae2ce65e338c048a3110db6");
    }

    [Fact]
    public void BinaryFile()
    {
        VerifyPatchId(PatchAddBinaryNotPrinted, "2b31236b485faa30cf4dd33e4d6539829996739f");
    }

    [Fact]
    public void RenamedFile()
    {
        VerifyPatchId(PatchRenameExact, "4666d50cea4976f6f727448046d43461912058fd");
        VerifyPatchId(PatchRenameSimilar, "a795087575fcb940227be524488bedd6b3d3f438");
    }

    [Fact]
    public void Modechange()
    {
        VerifyPatchId(PatchModechangeUnchanged, "dbf3423ee98375ef1c72a79fbd29a049a2bae771");
        VerifyPatchId(PatchModechangeModified, "93aba696e1bbd2bbb73e3e3e62ed71f232137657");
    }

    [Fact]
    public void ShuffleHunks()
    {
        VerifyPatchId(PatchDeletedFile2HunksShuffled, "f31412498a17e6c3fbc635f2c5f9aa3ef4c1a9b7");
    }

    [Fact]
    public void FilenameWithSpaces()
    {
        VerifyPatchId(PatchAppendNoNl, "f0ba05413beaef743b630e796153839462ee477a");
    }

    [Fact]
    public void MultipleHunks()
    {
        VerifyPatchId(PatchMultipleHunks, "81e26c34643d17f521e57c483a6a637e18ba1f57");
    }

    [Fact]
    public void MultipleFiles()
    {
        VerifyPatchId(PatchMultipleFiles, "192d1f49d23f2004517963aecd3f8a6c467f50ff");
    }

    [Fact]
    public void SameDiffWithDifferingWhitespaceHasSameId()
    {
        const string tabs =
            "diff --git a/file.txt b/file.txt\n"
            + "index 8fecc09..1d43a92 100644\n"
            + "--- a/file.txt\n"
            + "+++ b/file.txt\n"
            + "@@ -1 +1 @@\n"
            + "-old text\n"
            + "+\t\tnew text\n";
        const string spaces =
            "diff --git a/file.txt b/file.txt\n"
            + "index 8fecc09..1d43a92 100644\n"
            + "--- a/file.txt\n"
            + "+++ b/file.txt\n"
            + "@@ -1 +1 @@\n"
            + "-old text\n"
            + "+        new text\n";
        const string id = "11efdd13c30f7a1056eac2ae2fb952da475e2c23";

        VerifyPatchId(tabs, id);
        VerifyPatchId(spaces, id);
    }
}
