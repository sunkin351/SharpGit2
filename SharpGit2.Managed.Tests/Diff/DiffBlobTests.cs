using System.Text;

using SharpGit2.Managed.Diff;

using static SharpGit2.Managed.Tests.Diff.DiffHelpers;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Tests of diffing blobs and buffers. The callbacks are counted from the patch
/// (<see cref="DiffHelpers.ForPatch"/>); the options version checks don't apply.
/// </summary>
public class DiffBlobTests : SharpGit2RepositoryTestBase
{
    private readonly GitDiffOptions options = new() { ContextLines = 1 };

    // tests/resources/attr/root_test4.txt, and alien.png
    private readonly GitBlob d;
    private readonly GitBlob alien;

    public DiffBlobTests()
    {
        this.InitSandbox(nameof(DiffBlobTests), null, "attr");

        this.d = this.LookupBlob("a0f7217a");
        this.alien = this.LookupBlob("edf3dcee");
    }

    private GitBlob LookupBlob(string prefix)
    {
        var id = GitObjectID.Parse(prefix.PadRight(GitObjectID.SHA1HexSize, '0'), GitObjectIDType.SHA1);

        return this.Repository!.Objects.LookupBlobPrefix(in id, (ushort)prefix.Length);
    }

    private DiffExpects DiffBlobs(GitBlob? oldBlob, GitBlob? newBlob, string? oldPath = null, string? newPath = null)
    {
        return ForPatch(GitPatch.FromBlobs(oldBlob, oldPath, newBlob, newPath, this.options), this.options);
    }

    private DiffExpects DiffBuffers(string oldContent, string newContent)
    {
        var patch = GitPatch.FromBuffers(Encoding.UTF8.GetBytes(oldContent), null, Encoding.UTF8.GetBytes(newContent), null, this.options);

        return ForPatch(patch, this.options);
    }

    private DiffExpects QuickDiffBlobToStr(GitBlob? blob, string? blobPath, byte[]? content, string? contentPath = null)
    {
        // A null array would convert to an empty (not a missing) buffer
        ReadOnlyMemory<byte>? buffer = content is null ? (ReadOnlyMemory<byte>?)null : content;

        var patch = GitPatch.FromBlobAndBuffer(blob, blobPath, buffer, contentPath, this.options);

        return ForPatch(patch, this.options);
    }

    private DiffExpects QuickDiffBlobToStr(GitBlob? blob, string? blobPath, string? content, string? contentPath = null)
    {
        return this.QuickDiffBlobToStr(blob, blobPath, content == null ? null : Encoding.Latin1.GetBytes(content), contentPath);
    }

    private static void AssertOneModified(int hunks, int lines, int context, int adds, int dels, DiffExpects expects)
    {
        Assert.Equal(1, expects.Files);
        Assert.Equal(1, expects[GitDeltaType.Modified]);
        Assert.Equal(0, expects.FilesBinary);

        AssertLines(expects, hunks, lines, context, adds, dels);
    }

    [Fact]
    public void PatchWithFreedBlobs()
    {
        // tests/resources/attr/root_test1 and root_test2
        var a = this.LookupBlob("45141a79");
        var b = this.LookupBlob("4d713dc4");

        var patch = GitPatch.FromBlobs(a, null, b, null);

        Assert.Equal(
            "diff --git a/file b/file\n"
            + "index 45141a7..4d713dc 100644\n"
            + "--- a/file\n"
            + "+++ b/file\n"
            + "@@ -1 +1,6 @@\n"
            + " Hello from the root\n"
            + "+\n"
            + "+Some additional lines\n"
            + "+\n"
            + "+Down here below\n"
            + "+\n",
            patch.ToText());
    }

    [Fact]
    public void CanCompareTextBlobs()
    {
        // tests/resources/attr/root_test1, root_test2 and root_test3
        var a = this.LookupBlob("45141a79");
        var b = this.LookupBlob("4d713dc4");
        var c = this.LookupBlob("c96bbb2c2557a832");

        // The equivalent of `git diff -U1` on these files

        // root_test1
        AssertOneModified(1, 6, 1, 5, 0, this.DiffBlobs(a, b));

        // The same diff, with direct buffers
        var patch = GitPatch.FromBuffers(a.GetRawContent(), null, b.GetRawContent(), null, this.options);
        AssertOneModified(1, 6, 1, 5, 0, ForPatch(patch, this.options));

        // root_test2
        AssertOneModified(1, 15, 3, 9, 3, this.DiffBlobs(b, c));

        // root_test3
        AssertOneModified(1, 13, 0, 12, 1, this.DiffBlobs(a, c));

        AssertOneModified(2, 14, 4, 6, 4, this.DiffBlobs(c, this.d));
    }

    private static void AssertPatchMatchesBlobs(GitPatch patch, GitBlob a, GitBlob b, int hunks, int l0, int l1, int context, int adds, int dels)
    {
        var delta = patch.Delta;

        Assert.Equal(GitDeltaType.Modified, delta.Status);
        Assert.Equal(a.ObjectID, delta.OldFile.Id);
        Assert.Equal(a.RawSize, delta.OldFile.Size);
        Assert.Equal(b.ObjectID, delta.NewFile.Id);
        Assert.Equal(b.RawSize, delta.NewFile.Size);

        Assert.Equal(hunks, patch.Hunks.Count);

        if (hunks > 0)
        {
            Assert.Equal(l0, patch.Hunks[0].Lines.Count);
        }

        if (hunks > 1)
        {
            Assert.Equal(l1, patch.Hunks[1].Lines.Count);
        }

        Assert.Equal(new GitPatchLineStats(context, adds, dels), patch.LineStats);
    }

    [Fact]
    public void CanCompareTextBlobsWithPatch()
    {
        var a = this.LookupBlob("45141a79");
        var b = this.LookupBlob("4d713dc4");
        var c = this.LookupBlob("c96bbb2c2557a832");

        AssertPatchMatchesBlobs(GitPatch.FromBlobs(a, null, b, null, this.options), a, b, 1, 6, 0, 1, 5, 0);
        AssertPatchMatchesBlobs(GitPatch.FromBlobs(b, null, c, null, this.options), b, c, 1, 15, 0, 3, 9, 3);
        AssertPatchMatchesBlobs(GitPatch.FromBlobs(a, null, c, null, this.options), a, c, 1, 13, 0, 0, 12, 1);
        AssertPatchMatchesBlobs(GitPatch.FromBlobs(c, null, this.d, null, this.options), c, this.d, 2, 5, 9, 4, 6, 4);
    }

    [Fact]
    public void CanCompareAgainstNullBlobs()
    {
        var expects = this.DiffBlobs(this.d, null);
        Assert.Equal(1, expects.Files);
        Assert.Equal(1, expects[GitDeltaType.Deleted]);
        Assert.Equal(0, expects.FilesBinary);
        Assert.Equal(1, expects.Hunks);
        Assert.Equal(14, expects.HunkOldLines);
        Assert.Equal(14, expects.Lines);
        Assert.Equal(14, expects.LineDels);

        this.options.Flags |= GitDiffOptionFlags.Reverse;

        expects = this.DiffBlobs(this.d, null);
        Assert.Equal(1, expects.Files);
        Assert.Equal(1, expects[GitDeltaType.Added]);
        Assert.Equal(0, expects.FilesBinary);
        Assert.Equal(1, expects.Hunks);
        Assert.Equal(14, expects.HunkNewLines);
        Assert.Equal(14, expects.Lines);
        Assert.Equal(14, expects.LineAdds);

        this.options.Flags ^= GitDiffOptionFlags.Reverse;

        expects = this.DiffBlobs(this.alien, null);
        Assert.Equal(1, expects.Files);
        Assert.Equal(1, expects.FilesBinary);
        Assert.Equal(1, expects[GitDeltaType.Deleted]);
        Assert.Equal(0, expects.Hunks);
        Assert.Equal(0, expects.Lines);

        expects = this.DiffBlobs(null, this.alien);
        Assert.Equal(1, expects.Files);
        Assert.Equal(1, expects.FilesBinary);
        Assert.Equal(1, expects[GitDeltaType.Added]);
        Assert.Equal(0, expects.Hunks);
        Assert.Equal(0, expects.Lines);
    }

    [Fact]
    public void CanCompareAgainstNullBlobsWithPatch()
    {
        var patch = GitPatch.FromBlobs(this.d, null, null, null, this.options);

        var delta = patch.Delta;
        Assert.Equal(GitDeltaType.Deleted, delta.Status);
        Assert.Equal(this.d.ObjectID, delta.OldFile.Id);
        Assert.Equal(this.d.RawSize, delta.OldFile.Size);
        Assert.True(delta.NewFile.Id.IsZero);
        Assert.Equal(0, delta.NewFile.Size);

        var hunk = Assert.Single(patch.Hunks);
        Assert.Equal(14, hunk.Lines.Count);
        Assert.All(hunk.Lines, l => Assert.Equal(GitDiffLineType.Deletion, l.Origin));

        this.options.Flags |= GitDiffOptionFlags.Reverse;

        patch = GitPatch.FromBlobs(this.d, null, null, null, this.options);

        delta = patch.Delta;
        Assert.Equal(GitDeltaType.Added, delta.Status);
        Assert.True(delta.OldFile.Id.IsZero);
        Assert.Equal(0, delta.OldFile.Size);
        Assert.Equal(this.d.ObjectID, delta.NewFile.Id);
        Assert.Equal(this.d.RawSize, delta.NewFile.Size);

        hunk = Assert.Single(patch.Hunks);
        Assert.Equal(14, hunk.Lines.Count);
        Assert.All(hunk.Lines, l => Assert.Equal(GitDiffLineType.Addition, l.Origin));

        this.options.Flags ^= GitDiffOptionFlags.Reverse;

        patch = GitPatch.FromBlobs(this.alien, null, null, null, this.options);
        Assert.Equal(GitDeltaType.Deleted, patch.Delta.Status);
        Assert.True((patch.Delta.Flags & GitDiffFlags.Binary) != 0);
        Assert.Empty(patch.Hunks);

        patch = GitPatch.FromBlobs(null, null, this.alien, null, this.options);
        Assert.Equal(GitDeltaType.Added, patch.Delta.Status);
        Assert.True((patch.Delta.Flags & GitDiffFlags.Binary) != 0);
        Assert.Empty(patch.Hunks);
    }

    private static void AssertIdenticalBlobsComparison(DiffExpects expects)
    {
        Assert.Equal(1, expects.Files);
        Assert.Equal(1, expects[GitDeltaType.Unmodified]);
        Assert.Equal(0, expects.Hunks);
        Assert.Equal(0, expects.Lines);
    }

    [Fact]
    public void CanCompareIdenticalBlobs()
    {
        this.options.Flags |= GitDiffOptionFlags.IncludeUnmodified;

        var expects = this.DiffBlobs(this.d, this.d);
        AssertIdenticalBlobsComparison(expects);
        Assert.Equal(0, expects.FilesBinary);

        expects = this.DiffBlobs(null, null);
        AssertIdenticalBlobsComparison(expects);
        Assert.Equal(0, expects.FilesBinary);

        expects = this.DiffBlobs(this.alien, this.alien);
        AssertIdenticalBlobsComparison(expects);
        Assert.True(expects.FilesBinary > 0);
    }

    [Fact]
    public void CanCompareIdenticalBlobsWithPatch()
    {
        var patch = GitPatch.FromBlobs(this.d, null, this.d, null, this.options);

        var delta = patch.Delta;
        Assert.Equal(GitDeltaType.Unmodified, delta.Status);
        Assert.Equal(this.d.RawSize, delta.OldFile.Size);
        Assert.Equal(this.d.ObjectID, delta.OldFile.Id);
        Assert.Equal(this.d.RawSize, delta.NewFile.Size);
        Assert.Equal(this.d.ObjectID, delta.NewFile.Id);
        Assert.Empty(patch.Hunks);

        patch = GitPatch.FromBlobs(null, null, null, null, this.options);

        delta = patch.Delta;
        Assert.Equal(GitDeltaType.Unmodified, delta.Status);
        Assert.Equal(0, delta.OldFile.Size);
        Assert.True(delta.OldFile.Id.IsZero);
        Assert.Equal(0, delta.NewFile.Size);
        Assert.True(delta.NewFile.Id.IsZero);
        Assert.Empty(patch.Hunks);

        patch = GitPatch.FromBlobs(this.alien, null, this.alien, null, this.options);
        Assert.Equal(GitDeltaType.Unmodified, patch.Delta.Status);
        Assert.Empty(patch.Hunks);
    }

    private static void AssertBinaryBlobsComparison(DiffExpects expects)
    {
        Assert.True(expects.FilesBinary > 0);

        Assert.Equal(1, expects.Files);
        Assert.Equal(1, expects[GitDeltaType.Modified]);
        Assert.Equal(0, expects.Hunks);
        Assert.Equal(0, expects.Lines);
    }

    [Fact]
    public void CanCompareTwoBinaryBlobs()
    {
        // heart.png
        var heart = this.LookupBlob("de863bff");

        AssertBinaryBlobsComparison(this.DiffBlobs(this.alien, heart));
        AssertBinaryBlobsComparison(this.DiffBlobs(heart, this.alien));
    }

    [Fact]
    public void CanCompareABinaryBlobAndATextBlob()
    {
        AssertBinaryBlobsComparison(this.DiffBlobs(this.alien, this.d));
        AssertBinaryBlobsComparison(this.DiffBlobs(this.d, this.alien));
    }

    [Fact]
    public void ComparingTwoTextBlobsHonorsInterhunkContext()
    {
        // git diff fe773770 a0f7217: two hunks, three lines apart
        this.options.ContextLines = 3;

        // tests/resources/attr/root_test1 from commit f5b0af1
        var oldD = this.LookupBlob("fe773770");

        // The default inter-hunk context is 0
        Assert.Equal(2, this.DiffBlobs(oldD, this.d).Hunks);

        this.options.InterhunkLines = 0;
        Assert.Equal(2, this.DiffBlobs(oldD, this.d).Hunks);

        this.options.InterhunkLines = 1;
        Assert.Equal(1, this.DiffBlobs(oldD, this.d).Hunks);
    }

    [Fact]
    public void CanCorrectlyDetectABinaryBlobAsBinary()
    {
        Assert.True(this.alien.IsBinary);
    }

    [Fact]
    public void CanCorrectlyDetectBinaryBlobDataAsBinary()
    {
        Assert.True(GitBlob.IsBinaryData(this.alien.GetRawContent().Span));
    }

    [Fact]
    public void CanCorrectlyDetectATextualBlobAsNonBinary()
    {
        Assert.False(this.d.IsBinary);
    }

    [Fact]
    public void CanCorrectlyDetectTextualBlobDataAsNonBinary()
    {
        Assert.False(GitBlob.IsBinaryData(this.d.GetRawContent().Span));
    }

    private static void AssertChangedSingleOneLineFile(DiffExpects expects, GitDeltaType status)
    {
        Assert.Equal(1, expects.Files);
        Assert.Equal(1, expects[status]);
        Assert.Equal(1, expects.Hunks);
        Assert.Equal(1, expects.Lines);

        if (status == GitDeltaType.Added)
        {
            Assert.Equal(1, expects.LineAdds);
        }
        else if (status == GitDeltaType.Deleted)
        {
            Assert.Equal(1, expects.LineDels);
        }
    }

    private const string AContent = "Hello from the root\n";
    private const string BContent = "Hello from the root\n\nSome additional lines\n\nDown here below\n\n";

    [Fact]
    public void CanCompareBlobToBuffer()
    {
        // tests/resources/attr/root_test1
        var a = this.LookupBlob("45141a79");

        // From blob a to the content of b
        AssertOneModified(1, 6, 1, 5, 0, this.QuickDiffBlobToStr(a, null, BContent));

        // From blob a to the content of a
        this.options.Flags |= GitDiffOptionFlags.IncludeUnmodified;
        AssertIdenticalBlobsComparison(this.QuickDiffBlobToStr(a, null, AContent));

        // From a null blob to the content of a
        AssertChangedSingleOneLineFile(this.QuickDiffBlobToStr(null, null, AContent), GitDeltaType.Added);

        // From blob a to a null buffer
        AssertChangedSingleOneLineFile(this.QuickDiffBlobToStr(a, null, (string?)null), GitDeltaType.Deleted);

        // Reversed
        this.options.Flags ^= GitDiffOptionFlags.Reverse;
        AssertChangedSingleOneLineFile(this.QuickDiffBlobToStr(a, null, (string?)null), GitDeltaType.Added);
    }

    [Fact]
    public void CanCompareBlobToBufferWithPatch()
    {
        var a = this.LookupBlob("45141a79");

        // From blob a to the content of b
        var patch = GitPatch.FromBlobAndBuffer(a, null, Encoding.UTF8.GetBytes(BContent), null, this.options);
        Assert.Equal(GitDeltaType.Modified, patch.Delta.Status);
        Assert.Equal(6, Assert.Single(patch.Hunks).Lines.Count);
        Assert.Equal(new GitPatchLineStats(1, 5, 0), patch.LineStats);

        // From blob a to the content of a
        this.options.Flags |= GitDiffOptionFlags.IncludeUnmodified;
        patch = GitPatch.FromBlobAndBuffer(a, null, Encoding.UTF8.GetBytes(AContent), null, this.options);
        Assert.Equal(GitDeltaType.Unmodified, patch.Delta.Status);
        Assert.Empty(patch.Hunks);

        // From a null blob to the content of a
        patch = GitPatch.FromBlobAndBuffer(null, null, Encoding.UTF8.GetBytes(AContent), null, this.options);
        Assert.Equal(GitDeltaType.Added, patch.Delta.Status);
        Assert.Single(Assert.Single(patch.Hunks).Lines);

        // From blob a to a null buffer
        patch = GitPatch.FromBlobAndBuffer(a, null, null, null, this.options);
        Assert.Equal(GitDeltaType.Deleted, patch.Delta.Status);
        Assert.Single(Assert.Single(patch.Hunks).Lines);

        // Reversed
        this.options.Flags ^= GitDiffOptionFlags.Reverse;
        patch = GitPatch.FromBlobAndBuffer(a, null, null, null, this.options);
        Assert.Equal(GitDeltaType.Added, patch.Delta.Status);
        Assert.Single(Assert.Single(patch.Hunks).Lines);
    }

    private static void AssertOneModifiedWithLines(DiffExpects expects, int lines)
    {
        Assert.Equal(1, expects.Files);
        Assert.Equal(1, expects[GitDeltaType.Modified]);
        Assert.Equal(0, expects.FilesBinary);
        Assert.Equal(lines, expects.Lines);
    }

    private const string NonBinContent = "Hello from the root\n";
    private const string BinContent = "0123456789\n\x01\x02\x03\x04\x05\x06\x07\x08\x09\x00\n0123456789\n";

    [Fact]
    public void BinaryDataComparisons()
    {
        this.options.Flags |= GitDiffOptionFlags.IncludeUnmodified;

        var nonbin = this.LookupBlob("45141a79");
        var bin = this.LookupBlob("b435cd56");

        Assert.Equal(33, BinContent.Length);

        // Non-binary to reference content
        var expects = this.QuickDiffBlobToStr(nonbin, null, NonBinContent);
        AssertIdenticalBlobsComparison(expects);
        Assert.Equal(0, expects.FilesBinary);

        // Binary to reference content
        expects = this.QuickDiffBlobToStr(bin, null, BinContent);
        AssertIdenticalBlobsComparison(expects);
        Assert.Equal(1, expects.FilesBinary);

        // Non-binary to binary content
        AssertBinaryBlobsComparison(this.QuickDiffBlobToStr(nonbin, null, BinContent));

        // Binary to non-binary content
        AssertBinaryBlobsComparison(this.QuickDiffBlobToStr(bin, null, NonBinContent));

        // Non-binary to binary blob
        AssertBinaryBlobsComparison(this.DiffBlobs(bin, nonbin));

        // Again, with force-text
        this.options.Flags |= GitDiffOptionFlags.ForceText;

        AssertIdenticalBlobsComparison(this.QuickDiffBlobToStr(bin, null, BinContent));
        AssertOneModifiedWithLines(this.QuickDiffBlobToStr(nonbin, null, BinContent), 4);
        AssertOneModifiedWithLines(this.QuickDiffBlobToStr(bin, null, NonBinContent), 4);
        AssertOneModifiedWithLines(this.DiffBlobs(bin, nonbin), 4);
    }

    [Fact]
    public void UsingPathAndAttributes()
    {
        var repo = this.Repository!;

        // Custom diff drivers, and the 'diff' attribute mapping to them
        repo.Config.Set("diff.iam_binary.binary", true);
        repo.Config.Set("diff.iam_text.binary", false);
        repo.Config.Set("diff.iam_alphactx.xfuncname", "^[A-Za-z].*$");
        repo.Config.Set("diff.iam_textalpha.binary", false);
        repo.Config.Set("diff.iam_textalpha.xfuncname", "^[A-Za-z].*$");
        repo.Config.Set("diff.iam_numctx.funcname", "^[0-9][0-9]*");
        repo.Config.Set("diff.iam_textnum.binary", false);
        repo.Config.Set("diff.iam_textnum.funcname", "^[0-9][0-9]*");

        File.AppendAllText(
            Path.Combine(this.SandboxPath, ".gitattributes"),
            "\n\n# test_diff_blob__using_path_and_attributes extra\n\n"
            + "*.binary  diff=iam_binary\n"
            + "*.textary diff=iam_text\n"
            + "*.alphary diff=iam_alphactx\n"
            + "*.textalphary diff=iam_textalpha\n"
            + "*.textnumary diff=iam_textnum\n"
            + "*.numary  diff=iam_numctx\n\n");

        this.options.ContextLines = 0;
        this.options.Flags |= GitDiffOptionFlags.IncludeUnmodified;

        // 20b: "Hello from the root\n", and 33b of binary
        var nonbin = this.LookupBlob("45141a79");
        var bin = this.LookupBlob("b435cd56");

        // Non-binary to reference content
        var expects = this.QuickDiffBlobToStr(nonbin, null, NonBinContent);
        AssertIdenticalBlobsComparison(expects);
        Assert.Equal(0, expects.FilesBinary);

        // Binary to reference content
        expects = this.QuickDiffBlobToStr(bin, null, BinContent);
        AssertIdenticalBlobsComparison(expects);
        Assert.Equal(1, expects.FilesBinary);

        // Add some text
        string changed = "Hello from the root\nMore lines\nAnd more\nGo here\n";

        AssertOneModified(1, 3, 0, 3, 0, this.QuickDiffBlobToStr(nonbin, null, changed));

        expects = this.QuickDiffBlobToStr(nonbin, "foo/bar.binary", changed);
        Assert.Equal(1, expects.Files);
        Assert.Equal(1, expects[GitDeltaType.Modified]);
        Assert.Equal(1, expects.FilesBinary);
        Assert.Equal(0, expects.Hunks);
        Assert.Equal(0, expects.Lines);

        AssertOneModified(1, 3, 0, 3, 0, this.QuickDiffBlobToStr(nonbin, "foo/bar.textary", changed));
        AssertOneModified(1, 3, 0, 3, 0, this.QuickDiffBlobToStr(nonbin, "foo/bar.alphary", changed));

        void AssertText(GitBlob blob, string path, byte[] content, string expected)
        {
            var patch = GitPatch.FromBlobAndBuffer(blob, path, content, null, this.options);

            Assert.Equal(expected, patch.ToText());
        }

        byte[] changedBytes = Encoding.UTF8.GetBytes(changed);
        const string added = "+More lines\n+And more\n+Go here\n";

        AssertText(nonbin, "zzz.normal", changedBytes, "diff --git a/zzz.normal b/zzz.normal\nindex 45141a7..75b0dbb 100644\n--- a/zzz.normal\n+++ b/zzz.normal\n@@ -1,0 +2,3 @@ Hello from the root\n" + added);
        AssertText(nonbin, "zzz.binary", changedBytes, "diff --git a/zzz.binary b/zzz.binary\nindex 45141a7..75b0dbb 100644\nBinary files a/zzz.binary and b/zzz.binary differ\n");
        AssertText(nonbin, "zzz.alphary", changedBytes, "diff --git a/zzz.alphary b/zzz.alphary\nindex 45141a7..75b0dbb 100644\n--- a/zzz.alphary\n+++ b/zzz.alphary\n@@ -1,0 +2,3 @@ Hello from the root\n" + added);
        AssertText(nonbin, "zzz.numary", changedBytes, "diff --git a/zzz.numary b/zzz.numary\nindex 45141a7..75b0dbb 100644\n--- a/zzz.numary\n+++ b/zzz.numary\n@@ -1,0 +2,3 @@\n" + added);

        // 37 bytes of binary
        byte[] changedBinary = Encoding.Latin1.GetBytes("0123456789\n\x01\x02\x03\x04\x05\x06\x07\x08\x09\x00\nreplace a line\n");
        Assert.Equal(37, changedBinary.Length);

        const string replaced = "-0123456789\n+replace a line\n";

        AssertText(bin, "zzz.normal", changedBinary, "diff --git a/zzz.normal b/zzz.normal\nindex b435cd5..1604519 100644\nBinary files a/zzz.normal and b/zzz.normal differ\n");
        AssertText(bin, "zzz.textary", changedBinary, "diff --git a/zzz.textary b/zzz.textary\nindex b435cd5..1604519 100644\n--- a/zzz.textary\n+++ b/zzz.textary\n@@ -3 +3 @@\n" + replaced);
        AssertText(bin, "zzz.textalphary", changedBinary, "diff --git a/zzz.textalphary b/zzz.textalphary\nindex b435cd5..1604519 100644\n--- a/zzz.textalphary\n+++ b/zzz.textalphary\n@@ -3 +3 @@\n" + replaced);
        AssertText(bin, "zzz.textnumary", changedBinary, "diff --git a/zzz.textnumary b/zzz.textnumary\nindex b435cd5..1604519 100644\n--- a/zzz.textnumary\n+++ b/zzz.textnumary\n@@ -3 +3 @@ 0123456789\n" + replaced);
    }

    [Fact]
    public void CanCompareBufferToBuffer()
    {
        const string a = "a\nb\nc\nd\ne\nf\ng\nh\ni\nj\n";
        const string b = "a\nB\nc\nd\nE\nF\nh\nj\nk\n";

        this.options.InterhunkLines = 0;
        this.options.ContextLines = 0;

        AssertOneModified(4, 9, 0, 4, 5, this.DiffBuffers(a, b));

        this.options.Flags ^= GitDiffOptionFlags.Reverse;

        AssertOneModified(4, 9, 0, 5, 4, this.DiffBuffers(a, b));
    }
}
