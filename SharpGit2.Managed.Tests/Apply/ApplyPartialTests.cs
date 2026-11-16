using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.Apply;
using SharpGit2.Managed.Diff;

using static SharpGit2.Managed.Tests.Diff.PatchCommon;

namespace SharpGit2.Managed.Tests.Apply;

/// <summary>
/// Tests hunks that the hunk callback skips or aborts. An abort is <see cref="GitApplyCallbackResult.Abort"/>, the same
/// as a <see langword="false"/> result.
/// </summary>
/// <remarks>
/// The "renames" sandbox is set up, but nothing uses it.
/// </remarks>
public class ApplyPartialTests
{
    private static readonly GitDiffOptions NoContext = new() { ContextLines = 0 };

    private static GitApplyCallbackResult SkipAddition(GitDiffHunk hunk)
        => hunk.NewLines > hunk.OldLines ? GitApplyCallbackResult.Skip : GitApplyCallbackResult.Apply;

    private static GitApplyCallbackResult SkipDeletion(GitDiffHunk hunk)
        => hunk.NewLines < hunk.OldLines ? GitApplyCallbackResult.Skip : GitApplyCallbackResult.Apply;

    private static GitApplyCallbackResult SkipChange(GitDiffHunk hunk)
        => hunk.NewLines == hunk.OldLines ? GitApplyCallbackResult.Skip : GitApplyCallbackResult.Apply;

    private static GitApplyCallbackResult AbortAddition(GitDiffHunk hunk)
        => hunk.NewLines > hunk.OldLines ? GitApplyCallbackResult.Abort : GitApplyCallbackResult.Apply;

    private static GitApplyCallbackResult AbortDeletion(GitDiffHunk hunk)
        => hunk.NewLines < hunk.OldLines ? GitApplyCallbackResult.Abort : GitApplyCallbackResult.Apply;

    private static GitApplyCallbackResult AbortChange(GitDiffHunk hunk)
        => hunk.NewLines == hunk.OldLines ? GitApplyCallbackResult.Abort : GitApplyCallbackResult.Apply;

    // Applies to a buffer, and returns false when the callback aborted
    private static bool ApplyBuf(
        string old,
        string oldName,
        string @new,
        string newName,
        string expected,
        GitDiffOptions? diffOptions,
        GitApplyHunkCallback hunkCallback)
    {
        byte[] oldBytes = Encoding.UTF8.GetBytes(old);
        var patch = GitPatch.FromBuffers(oldBytes, oldName, Encoding.UTF8.GetBytes(@new), newName, diffOptions);

        using var result = new ArrayPoolBufferWriter<byte>();

        if (!GitApply.ApplyPatch(result, out string? filename, out var mode, oldBytes, patch, new GitApplyOptions { HunkCallback = hunkCallback }))
        {
            return false;
        }

        Assert.Equal(expected, Encoding.UTF8.GetString(result.WrittenSpan));
        Assert.Equal(newName, filename);
        Assert.Equal(GitFileMode.Blob, mode);
        return true;
    }

    [Fact]
    public void PrependAndChangeSkipAddition()
    {
        Assert.True(ApplyBuf(FileOriginal, "file.txt", FilePrependAndChange, "file.txt", FileOriginal, null, SkipAddition));
    }

    [Fact]
    public void PrependAndChangeNoContextSkipAddition()
    {
        Assert.True(ApplyBuf(FileOriginal, "file.txt", FilePrependAndChange, "file.txt", FileChangeMiddle, NoContext, SkipAddition));
    }

    [Fact]
    public void PrependAndChangeNoContextAbortAddition()
    {
        Assert.False(ApplyBuf(FileOriginal, "file.txt", FilePrependAndChange, "file.txt", FileOriginal, NoContext, AbortAddition));
    }

    [Fact]
    public void PrependAndChangeSkipChange()
    {
        Assert.True(ApplyBuf(FileOriginal, "file.txt", FilePrependAndChange, "file.txt", FilePrependAndChange, null, SkipChange));
    }

    [Fact]
    public void PrependAndChangeNoContextSkipChange()
    {
        Assert.True(ApplyBuf(FileOriginal, "file.txt", FilePrependAndChange, "file.txt", FilePrepend, NoContext, SkipChange));
    }

    [Fact]
    public void PrependAndChangeNoContextAbortChange()
    {
        Assert.False(ApplyBuf(FileOriginal, "file.txt", FilePrependAndChange, "file.txt", FilePrepend, NoContext, AbortChange));
    }

    [Fact]
    public void DeleteAndChangeSkipDeletion()
    {
        Assert.True(ApplyBuf(FileOriginal, "file.txt", FileDeleteAndChange, "file.txt", FileOriginal, null, SkipDeletion));
    }

    [Fact]
    public void DeleteAndChangeNoContextSkipDeletion()
    {
        Assert.True(ApplyBuf(FileOriginal, "file.txt", FileDeleteAndChange, "file.txt", FileChangeMiddle, NoContext, SkipDeletion));
    }

    [Fact]
    public void DeleteAndChangeNoContextAbortDeletion()
    {
        Assert.False(ApplyBuf(FileOriginal, "file.txt", FileDeleteAndChange, "file.txt", FileOriginal, NoContext, AbortDeletion));
    }

    [Fact]
    public void DeleteAndChangeSkipChange()
    {
        Assert.True(ApplyBuf(FileOriginal, "file.txt", FileDeleteAndChange, "file.txt", FileDeleteAndChange, null, SkipChange));
    }

    [Fact]
    public void DeleteAndChangeNoContextSkipChange()
    {
        Assert.True(ApplyBuf(FileOriginal, "file.txt", FileDeleteAndChange, "file.txt", FileDeleteFirstline, NoContext, SkipChange));
    }

    [Fact]
    public void DeleteAndChangeNoContextAbortChange()
    {
        Assert.False(ApplyBuf(FileOriginal, "file.txt", FileDeleteAndChange, "file.txt", FileDeleteFirstline, NoContext, AbortChange));
    }
}
