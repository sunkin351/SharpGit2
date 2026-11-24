using System.Text;

using SharpGit2.Managed.Diff;

using static SharpGit2.Managed.Tests.Diff.PatchCommon;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Tests of parsing patches.
/// </summary>
public class PatchParseTests
{
    private static GitPatch Parse(string content) => GitPatch.Parse(Encoding.UTF8.GetBytes(content));

    private static void EnsurePatchValidity(GitPatch patch)
    {
        var delta = patch.Delta;
        Assert.Equal(2, delta.FileCount);

        Assert.Equal("file.txt", delta.OldFile.Path);
        Assert.Equal(GitFileMode.Blob, delta.OldFile.Mode);
        Assert.Equal(7, delta.OldFile.IdAbbreviation);
        Assert.Equal("9432026", delta.OldFile.Id.ToString()[..delta.OldFile.IdAbbreviation]);
        Assert.Equal(0, delta.OldFile.Size);

        Assert.Equal("file.txt", delta.NewFile.Path);
        Assert.Equal(GitFileMode.Blob, delta.NewFile.Mode);
        Assert.Equal(7, delta.NewFile.IdAbbreviation);
        Assert.Equal("cd8fd12", delta.NewFile.Id.ToString()[..delta.NewFile.IdAbbreviation]);
        Assert.Equal(0, delta.NewFile.Size);
    }

    private static void EnsureIdenticalPatchInOut(string content)
    {
        Assert.Equal(content, Parse(content).ToText());
    }

    [Fact]
    public void OriginalToChangeMiddle()
    {
        EnsurePatchValidity(Parse(PatchOriginalToChangeMiddle));
    }

    [Fact]
    public void LeadingAndTrailingGarbage()
    {
        const string leading = "This is some leading garbage.\n"
            + "Maybe it's email headers?\n"
            + "\n"
            + PatchOriginalToChangeMiddle;
        const string trailing = PatchOriginalToChangeMiddle
            + "\n"
            + "This is some trailing garbage.\n"
            + "Maybe it's an email signature?\n";
        const string both = "Here's some leading garbage\n"
            + PatchOriginalToChangeMiddle
            + "And here's some trailing.\n";

        EnsurePatchValidity(Parse(leading));
        EnsurePatchValidity(Parse(trailing));
        EnsurePatchValidity(Parse(both));
    }

    [Fact]
    public void NonpatchesFailWithNotFound()
    {
        Assert.Throws<GitPatchNotFoundException>(() => Parse(PatchNotAPatch));
    }

    [Fact]
    public void InvalidPatchesFails()
    {
        Assert.Throws<GitPatchException>(() => Parse(PatchCorruptGitHeader));
        Assert.Throws<GitPatchException>(() => Parse(PatchCorruptMissingNewFile));
        Assert.Throws<GitPatchException>(() => Parse(PatchCorruptMissingOldFile));
        Assert.Throws<GitPatchException>(() => Parse(PatchCorruptNoChanges));
        Assert.Throws<GitPatchException>(() => Parse(PatchCorruptMissingHunkHeader));
    }

    [Fact]
    public void NoNewlineAtEndOfNewFile()
    {
        EnsureIdenticalPatchInOut(PatchAppendNoNl);
    }

    [Fact]
    public void NoNewlineAtEndOfOldFile()
    {
        EnsureIdenticalPatchInOut(PatchAppendNoNlInOldFile);
    }

    [Fact]
    public void FilesWithWhitespacesSucceeds()
    {
        EnsureIdenticalPatchInOut(PatchNameWhitespace);
    }

    [Fact]
    public void LifetimeOfPatchDoesNotDependOnBuffer()
    {
        byte[] buffer = Encoding.UTF8.GetBytes(PatchOriginalToChangeMiddle);
        var patch = GitPatch.Parse(buffer);
        Array.Clear(buffer);

        Assert.Equal(PatchOriginalToChangeMiddle, patch.ToText());
        Assert.Equal(PatchOriginalToChangeMiddle, patch.ToText());
    }

    [Fact]
    public void BinaryFileWithMissingPaths()
    {
        Assert.ThrowsAny<GitPatchException>(() => Parse(PatchBinaryFileWithMissingPaths));
    }

    [Fact]
    public void BinaryFileWithWhitespacePaths()
    {
        Assert.ThrowsAny<GitPatchException>(() => Parse(PatchBinaryFileWithWhitespacePaths));
    }

    [Fact]
    public void BinaryFileWithEmptyQuotedPaths()
    {
        Assert.ThrowsAny<GitPatchException>(() => Parse(PatchBinaryFileWithQuotedEmptyPaths));
    }

    [Fact]
    public void BinaryFilePathWithSpaces()
    {
        Assert.ThrowsAny<GitPatchException>(() => Parse(PatchBinaryFilePathWithSpaces));
    }

    [Fact]
    public void BinaryFilePathWithoutBodyPaths()
    {
        Assert.ThrowsAny<GitPatchException>(() => Parse(PatchBinaryFilePathWithoutBodyPaths));
    }

    [Fact]
    public void BinaryFileWithTruncatedDelta()
    {
        var exception = Assert.ThrowsAny<GitPatchException>(() => Parse(PatchBinaryFileWithTruncatedDelta));
        Assert.Equal("truncated binary data at line 5", exception.Message);
    }

    [Fact]
    public void MemoryLeakOnMultiplePaths()
    {
        Assert.ThrowsAny<GitPatchException>(() => Parse(PatchMultipleOldPaths));
    }

    [Fact]
    public void TruncatedNoNewlineAtEndOfFile()
    {
        byte[] content = Encoding.UTF8.GetBytes(PatchAppendNoNl);
        int length = content.Length - "at end of file\n".Length;

        var patch = GitPatch.Parse(content.AsSpan(0, length));

        Assert.Equal("\\ No newline ", patch.Hunks[0].Lines[4].ToString());
    }

    [Fact]
    public void LineNumberOverflow()
    {
        Assert.ThrowsAny<GitPatchException>(() => Parse(PatchIntmaxNewLines));
    }

    /// <summary>
    /// Adding a zero-byte file produces only the <c>diff --git</c>, <c>new file mode</c>, and <c>index</c> headers,
    /// because there is no content to display.
    /// </summary>
    [Fact]
    public void Issue6778AddedEmptyFile()
    {
        var patch = Parse(PatchAddEmptyFile);
        var delta = patch.Delta;

        Assert.Equal(GitDeltaType.Added, delta.Status);
        Assert.Equal("file", delta.NewFile.Path);
        Assert.Equal(GitFileMode.Blob, delta.NewFile.Mode);
        Assert.Empty(patch.Hunks);
    }

    /// <summary>
    /// An empty file added right before the <c>diff --git</c> header of another file (without ---/+++ lines or
    /// hunks in between) isn't an invalid header (#6778).
    /// </summary>
    [Fact]
    public void Issue6778AddedEmptyFileMultiple()
    {
        var patch = Parse(PatchAddEmptyFileMultiple);
        var delta = patch.Delta;

        Assert.Equal(GitDeltaType.Added, delta.Status);
        Assert.Equal("file", delta.NewFile.Path);
        Assert.Empty(patch.Hunks);
    }
}

/// <summary>
/// Tests of patches parsed and printed back.
/// </summary>
public class PatchPrintTests
{
    [Theory]
    [InlineData(PatchOriginalToChangeMiddle)]
    [InlineData(PatchOriginalToChangeMiddleNocontext)]
    [InlineData(PatchOriginalToChangeFirstline)]
    [InlineData(PatchOriginalToChangeLastline)]
    [InlineData(PatchOriginalToPrepend)]
    [InlineData(PatchOriginalToPrependNocontext)]
    [InlineData(PatchOriginalToAppend)]
    [InlineData(PatchOriginalToAppendNocontext)]
    [InlineData(PatchOriginalToPrependAndAppend)]
    [InlineData(PatchOriginalToEmptyFile)]
    [InlineData(PatchEmptyFileToOriginal)]
    [InlineData(PatchAddOriginal)]
    [InlineData(PatchDeleteOriginal)]
    [InlineData(PatchRenameExact)]
    [InlineData(PatchRenameExactWithMode)]
    [InlineData(PatchRenameSimilar)]
    [InlineData(PatchRenameExactQuotedname)]
    [InlineData(PatchRenameSimilarQuotedname)]
    [InlineData(PatchModechangeUnchanged)]
    [InlineData(PatchModechangeModified)]
    [InlineData(PatchBinaryLiteral)]
    [InlineData(PatchBinaryDelta)]
    [InlineData(PatchBinaryAdd)]
    [InlineData(PatchBinaryDelete)]
    [InlineData(PatchBinaryNotReversible)]
    [InlineData(PatchBinaryNotPrinted)]
    [InlineData(PatchAddBinaryNotPrinted)]
    public void PrintFromPatchFile(string data)
    {
        Assert.Equal(data, GitPatch.Parse(Encoding.UTF8.GetBytes(data)).ToText());
    }
}
