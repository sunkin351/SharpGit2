using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.Apply;
using SharpGit2.Managed.Diff;

using static SharpGit2.Managed.Tests.Diff.PatchCommon;

namespace SharpGit2.Managed.Tests.Apply;

/// <summary>
/// Tests patches generated from buffers and applied back to the old buffer.
/// </summary>
/// <remarks>
/// The "renames" sandbox is set up, but nothing uses it. The results are compared in full, including the bytes after
/// a NUL, so binary files are compared completely.
/// </remarks>
public class ApplyFromDiffTests
{
    private static readonly GitDiffOptions NoContext = new() { ContextLines = 0 };

    private static readonly GitDiffOptions BinaryOptions = new() { Flags = GitDiffOptionFlags.ShowBinary };

    // The cast matters: an untyped null would convert to an empty buffer (through byte[]), not to null
    private static ReadOnlyMemory<byte>? Bytes(string? text) => text is null ? (ReadOnlyMemory<byte>?)null : Encoding.UTF8.GetBytes(text);

    // Applies a git-format diff to a buffer, and checks the result
    private static void ApplyGitBuf(
        ReadOnlyMemory<byte>? old,
        string? oldName,
        ReadOnlyMemory<byte>? expected,
        string? newName,
        string? patchExpected,
        GitDiffOptions? diffOptions)
    {
        var patch = GitPatch.FromBuffers(old, oldName, expected, newName, diffOptions);

        if (patchExpected != null)
        {
            Assert.Equal(patchExpected, patch.ToText());
        }

        using var result = new ArrayPoolBufferWriter<byte>();

        Assert.True(GitApply.ApplyPatch(result, out string? filename, out var mode, old ?? default, patch, null));

        if (expected is not { } newContents)
        {
            Assert.Equal(0, result.WrittenCount);
            Assert.Null(filename);
            Assert.Equal((GitFileMode)0, mode);
        }
        else
        {
            Assert.Equal(newContents.ToArray(), result.WrittenSpan.ToArray());
            Assert.Equal(newName ?? oldName, filename);
            Assert.Equal(GitFileMode.Blob, mode);
        }
    }

    // Generates a diff between two buffers, applies it, and checks the result
    private static void ApplyBuf(string? old, string? oldName, string? expected, string? newName, string? patchExpected, GitDiffOptions? diffOptions)
    {
        ApplyGitBuf(Bytes(old), oldName, Bytes(expected), newName, patchExpected, diffOptions);
    }

    [Fact]
    public void ChangeMiddle()
    {
        ApplyBuf(FileOriginal, "file.txt", FileChangeMiddle, "file.txt", PatchOriginalToChangeMiddle, null);
    }

    [Fact]
    public void ChangeMiddleNoContext()
    {
        ApplyBuf(FileOriginal, "file.txt", FileChangeMiddle, "file.txt", PatchOriginalToChangeMiddleNocontext, NoContext);
    }

    [Fact]
    public void ChangeFirstLine()
    {
        ApplyBuf(FileOriginal, "file.txt", FileChangeFirstline, "file.txt", PatchOriginalToChangeFirstline, null);
    }

    [Fact]
    public void LastLine()
    {
        ApplyBuf(FileOriginal, "file.txt", FileChangeLastline, "file.txt", PatchOriginalToChangeLastline, null);
    }

    [Fact]
    public void ChangeMiddleAndLastLineNoContext()
    {
        ApplyBuf(FileOriginal, "file.txt", FileChangeMiddleAndLastline, "file.txt", PatchOriginalToChangeMiddleAndLastlineNocontext, NoContext);
    }

    [Fact]
    public void Prepend()
    {
        ApplyBuf(FileOriginal, "file.txt", FilePrepend, "file.txt", PatchOriginalToPrepend, null);
    }

    [Fact]
    public void PrependNoContext()
    {
        ApplyBuf(FileOriginal, "file.txt", FilePrepend, "file.txt", PatchOriginalToPrependNocontext, NoContext);
    }

    [Fact]
    public void PrependAndChange()
    {
        ApplyBuf(FileOriginal, "file.txt", FilePrependAndChange, "file.txt", PatchOriginalToPrependAndChange, null);
    }

    [Fact]
    public void PrependAndChangeNoContext()
    {
        ApplyBuf(FileOriginal, "file.txt", FilePrependAndChange, "file.txt", PatchOriginalToPrependAndChangeNocontext, NoContext);
    }

    [Fact]
    public void DeleteAndChange()
    {
        ApplyBuf(FileOriginal, "file.txt", FileDeleteAndChange, "file.txt", PatchOriginalToDeleteAndChange, null);
    }

    [Fact]
    public void DeleteAndChangeNoContext()
    {
        ApplyBuf(FileOriginal, "file.txt", FileDeleteAndChange, "file.txt", PatchOriginalToDeleteAndChangeNocontext, NoContext);
    }

    [Fact]
    public void DeleteFirstLine()
    {
        ApplyBuf(FileOriginal, "file.txt", FileDeleteFirstline, "file.txt", PatchOriginalToDeleteFirstline, null);
    }

    [Fact]
    public void Append()
    {
        ApplyBuf(FileOriginal, "file.txt", FileAppend, "file.txt", PatchOriginalToAppend, null);
    }

    [Fact]
    public void AppendNoContext()
    {
        ApplyBuf(FileOriginal, "file.txt", FileAppend, "file.txt", PatchOriginalToAppendNocontext, NoContext);
    }

    [Fact]
    public void PrependAndAppend()
    {
        ApplyBuf(FileOriginal, "file.txt", FilePrependAndAppend, "file.txt", PatchOriginalToPrependAndAppend, null);
    }

    [Fact]
    public void ToEmptyFile()
    {
        ApplyBuf(FileOriginal, "file.txt", "", null, PatchOriginalToEmptyFile, null);
    }

    [Fact]
    public void FromEmptyFile()
    {
        ApplyBuf("", null, FileOriginal, "file.txt", PatchEmptyFileToOriginal, null);
    }

    [Fact]
    public void Add()
    {
        ApplyBuf(null, null, FileOriginal, "file.txt", PatchAddOriginal, null);
    }

    [Fact]
    public void Delete()
    {
        ApplyBuf(FileOriginal, "file.txt", null, null, PatchDeleteOriginal, null);
    }

    [Fact]
    public void NoChange()
    {
        ApplyBuf(FileOriginal, "file.txt", FileOriginal, "file.txt", "", null);
    }

    [Fact]
    public void BinaryAdd()
    {
        ApplyGitBuf(null, null, FileBinaryDeltaModified, "binary.bin", null, BinaryOptions);
    }

    [Fact]
    public void BinaryNoChange()
    {
        ApplyGitBuf(FileBinaryDeltaOriginal, "binary.bin", FileBinaryDeltaOriginal, "binary.bin", "", BinaryOptions);
    }

    [Fact]
    public void BinaryChangeDelta()
    {
        ApplyGitBuf(FileBinaryDeltaOriginal, "binary.bin", FileBinaryDeltaModified, "binary.bin", null, BinaryOptions);
    }

    [Fact]
    public void BinaryChangeLiteral()
    {
        ApplyGitBuf(FileBinaryLiteralOriginal, "binary.bin", FileBinaryLiteralModified, "binary.bin", null, BinaryOptions);
    }

    [Fact]
    public void BinaryDelete()
    {
        ApplyGitBuf(FileBinaryDeltaModified, "binary.bin", null, null, null, BinaryOptions);
    }

    [Fact]
    public void PatchingCorrectlyTruncatesSource()
    {
        var patch = GitPatch.FromBuffers("foo\nbar"u8.ToArray(), "file.txt", "foo\nfoo"u8.ToArray(), "file.txt");
        byte[] source = "foo\nbar\n"u8.ToArray();

        using var patched = new ArrayPoolBufferWriter<byte>();

        // The source is cut in the middle of its second line, so the patch must not apply
        Assert.Throws<GitApplyFailedException>(
            () => GitApply.ApplyPatch(patched, out _, out _, source.AsMemory(0, 5), patch, null));

        // It applies when the source isn't cut
        patched.Clear();
        Assert.True(GitApply.ApplyPatch(patched, out _, out _, source.AsMemory(0, 7), patch, null));
    }
}
