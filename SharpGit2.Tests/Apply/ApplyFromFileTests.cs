using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.Apply;
using SharpGit2.Managed.Diff;

using static SharpGit2.Managed.Tests.Diff.PatchCommon;

namespace SharpGit2.Managed.Tests.Apply;

/// <summary>
/// Tests parsed patches applied to buffers.
/// </summary>
/// <remarks>
/// The "renames" sandbox is set up, but nothing uses it.
/// </remarks>
public class ApplyFromFileTests
{
    private static readonly GitDiffOptions NoContext = new() { ContextLines = 0 };

    // The cast matters: an untyped null would convert to an empty buffer (through byte[]), not to null
    private static ReadOnlyMemory<byte>? Bytes(string? text) => text is null ? (ReadOnlyMemory<byte>?)null : Encoding.UTF8.GetBytes(text);

    private static GitPatch Parse(string patchfile) => GitPatch.Parse(Encoding.UTF8.GetBytes(patchfile));

    // Parses a patch file and applies it to a buffer
    private static void ApplyPatchfile(
        ReadOnlyMemory<byte>? old,
        ReadOnlyMemory<byte>? expected,
        string patchfile,
        string? filenameExpected,
        GitFileMode modeExpected)
    {
        var patch = Parse(patchfile);

        using var result = new ArrayPoolBufferWriter<byte>();

        Assert.True(GitApply.ApplyPatch(result, out string? filename, out var mode, old ?? default, patch, null));

        Assert.Equal((expected ?? default).ToArray(), result.WrittenSpan.ToArray());
        Assert.Equal(filenameExpected, filename);
        Assert.Equal(modeExpected, mode);
    }

    private static void ApplyPatchfile(string? old, string? expected, string patchfile, string? filenameExpected, GitFileMode modeExpected)
    {
        ApplyPatchfile(Bytes(old), Bytes(expected), patchfile, filenameExpected, modeExpected);
    }

    // Checks a patch file, then applies it to a buffer
    private static void ValidateAndApplyPatchfile(
        string? old,
        string? expected,
        string patchfile,
        GitDiffOptions? diffOptions,
        string? filenameExpected,
        GitFileMode modeExpected)
    {
        var patchFromDiff = GitPatch.FromBuffers(Bytes(old), "file.txt", Bytes(expected), "file.txt", diffOptions);

        Assert.Equal(patchfile, patchFromDiff.ToText());

        ApplyPatchfile(old, expected, patchfile, filenameExpected, modeExpected);
    }

    [Fact]
    public void ChangeMiddle()
    {
        ValidateAndApplyPatchfile(FileOriginal, FileChangeMiddle, PatchOriginalToChangeMiddle, null, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void ChangeMiddleNoContext()
    {
        ValidateAndApplyPatchfile(FileOriginal, FileChangeMiddle, PatchOriginalToChangeMiddleNocontext, NoContext, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void ChangeFirstLine()
    {
        ValidateAndApplyPatchfile(FileOriginal, FileChangeFirstline, PatchOriginalToChangeFirstline, null, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void LastLine()
    {
        ValidateAndApplyPatchfile(FileOriginal, FileChangeLastline, PatchOriginalToChangeLastline, null, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void ChangeMiddleShrink()
    {
        ValidateAndApplyPatchfile(FileOriginal, FileChangeMiddleShrink, PatchOriginalToChangeMiddleShrink, null, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void ChangeMiddleShrinkNoContext()
    {
        ValidateAndApplyPatchfile(FileOriginal, FileChangeMiddleShrink, PatchOriginalToMiddleShrinkNocontext, NoContext, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void ChangeMiddleGrow()
    {
        ValidateAndApplyPatchfile(FileOriginal, FileChangeMiddleGrow, PatchOriginalToChangeMiddleGrow, null, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void ChangeMiddleGrowNoContext()
    {
        ValidateAndApplyPatchfile(FileOriginal, FileChangeMiddleGrow, PatchOriginalToMiddleGrowNocontext, NoContext, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void Prepend()
    {
        ValidateAndApplyPatchfile(FileOriginal, FilePrepend, PatchOriginalToPrepend, null, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void PrependNoContext()
    {
        ValidateAndApplyPatchfile(FileOriginal, FilePrepend, PatchOriginalToPrependNocontext, NoContext, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void Append()
    {
        ValidateAndApplyPatchfile(FileOriginal, FileAppend, PatchOriginalToAppend, null, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void AppendNoContext()
    {
        ValidateAndApplyPatchfile(FileOriginal, FileAppend, PatchOriginalToAppendNocontext, NoContext, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void PrependAndAppend()
    {
        ValidateAndApplyPatchfile(FileOriginal, FilePrependAndAppend, PatchOriginalToPrependAndAppend, null, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void ToEmptyFile()
    {
        ValidateAndApplyPatchfile(FileOriginal, "", PatchOriginalToEmptyFile, null, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void FromEmptyFile()
    {
        ValidateAndApplyPatchfile("", FileOriginal, PatchEmptyFileToOriginal, null, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void Add()
    {
        ValidateAndApplyPatchfile(null, FileOriginal, PatchAddOriginal, null, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void Delete()
    {
        ValidateAndApplyPatchfile(FileOriginal, null, PatchDeleteOriginal, null, null, 0);
    }

    [Fact]
    public void RenameExact()
    {
        ApplyPatchfile(FileOriginal, FileOriginal, PatchRenameExact, "newfile.txt", GitFileMode.Blob);
    }

    [Fact]
    public void RenameSimilar()
    {
        ApplyPatchfile(FileOriginal, FileChangeMiddle, PatchRenameSimilar, "newfile.txt", GitFileMode.Blob);
    }

    [Fact]
    public void RenameSimilarQuotedName()
    {
        ApplyPatchfile(FileOriginal, FileChangeMiddle, PatchRenameSimilarQuotedname, "foo\"bar.txt", GitFileMode.Blob);
    }

    [Fact]
    public void ModeChange()
    {
        ApplyPatchfile(FileOriginal, FileOriginal, PatchModechangeUnchanged, "file.txt", GitFileMode.BlobExecutable);
    }

    [Fact]
    public void ModeChangeWithModification()
    {
        ApplyPatchfile(FileOriginal, FileChangeMiddle, PatchModechangeModified, "file.txt", GitFileMode.BlobExecutable);
    }

    [Fact]
    public void Noisy()
    {
        ApplyPatchfile(FileOriginal, FileChangeMiddle, PatchNoisy, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void NoisyNoContext()
    {
        ApplyPatchfile(FileOriginal, FileChangeMiddle, PatchNoisyNocontext, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void FailTruncated1()
    {
        Assert.ThrowsAny<GitPatchException>(() => Parse(PatchTruncated1));
    }

    [Fact]
    public void FailTruncated2()
    {
        Assert.ThrowsAny<GitPatchException>(() => Parse(PatchTruncated2));
    }

    [Fact]
    public void FailTruncated3()
    {
        Assert.ThrowsAny<GitPatchException>(() => Parse(PatchTruncated3));
    }

    [Fact]
    public void FailCorruptGitHeader()
    {
        Assert.ThrowsAny<GitPatchException>(() => Parse(PatchCorruptGitHeader));
    }

    [Fact]
    public void EmptyContext()
    {
        ApplyPatchfile(FileEmptyContextOriginal, FileEmptyContextModified, PatchEmptyContext, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void AppendNoNewline()
    {
        ValidateAndApplyPatchfile(FileOriginal, FileAppendNoNl, PatchAppendNoNl, null, "file.txt", GitFileMode.Blob);
    }

    [Fact]
    public void FailMissingNewFile()
    {
        Assert.ThrowsAny<GitPatchException>(() => Parse(PatchCorruptMissingNewFile));
    }

    [Fact]
    public void FailMissingOldFile()
    {
        Assert.ThrowsAny<GitPatchException>(() => Parse(PatchCorruptMissingOldFile));
    }

    [Fact]
    public void FailNoChanges()
    {
        Assert.ThrowsAny<GitPatchException>(() => Parse(PatchCorruptNoChanges));
    }

    [Fact]
    public void FailMissingHunkHeader()
    {
        Assert.ThrowsAny<GitPatchException>(() => Parse(PatchCorruptMissingHunkHeader));
    }

    [Fact]
    public void FailNotAPatch()
    {
        Assert.ThrowsAny<GitPatchException>(() => Parse(PatchNotAPatch));
    }

    [Fact]
    public void BinaryAdd()
    {
        ApplyPatchfile(null, FileBinaryDeltaModified, PatchBinaryAdd, "binary.bin", GitFileMode.Blob);
    }

    [Fact]
    public void BinaryChangeDelta()
    {
        ApplyPatchfile(FileBinaryDeltaOriginal, FileBinaryDeltaModified, PatchBinaryDelta, "binary.bin", GitFileMode.Blob);
    }

    [Fact]
    public void BinaryChangeLiteral()
    {
        ApplyPatchfile(FileBinaryLiteralOriginal, FileBinaryLiteralModified, PatchBinaryLiteral, "binary.bin", GitFileMode.Blob);
    }

    [Fact]
    public void BinaryDelete()
    {
        ApplyPatchfile(FileBinaryDeltaModified, null, PatchBinaryDelete, null, 0);
    }

    [Fact]
    public void BinaryChangeDoesNotApply()
    {
        // Try to apply the patch backwards, ensure it does not apply
        Assert.Throws<GitApplyFailedException>(() => ApplyPatchfile(
            FileBinaryDeltaModified, FileBinaryDeltaOriginal, PatchBinaryDelta, "binary.bin", GitFileMode.Blob));
    }

    [Fact]
    public void BinaryChangeMustBeReversible()
    {
        Assert.Throws<GitApplyFailedException>(() => ApplyPatchfile(
            FileBinaryDeltaModified, null, PatchBinaryNotReversible, null, 0));
    }

    [Fact]
    public void EmptyFileNotAllowed()
    {
        // Passing null is the same as an empty buffer here
        Assert.ThrowsAny<GitPatchException>(() => Parse(""));
    }
}
