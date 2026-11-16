using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.Apply;
using SharpGit2.Managed.Diff;

using static SharpGit2.Managed.Tests.Diff.PatchCommon;

namespace SharpGit2.Managed.Tests.Apply;

/// <summary>
/// Tests of <see cref="GitApply.ApplyPatch"/>: the hunk callback, and the behavior that differs from git apply.
/// </summary>
public class ApplyPatchTests
{
    private static readonly string Lines20 = string.Concat(Enumerable.Range(1, 20).Select(static i => $"line {i}\n"));

    // Line 2 gets a line after it, line 18 changes: two hunks with one line of context
    private static readonly string Lines20Changed = Lines20
        .Replace("line 2\n", "line 2\nline 2.5\n")
        .Replace("line 18\n", "LINE 18\n");

    private static GitPatch TwoHunkPatch()
    {
        var patch = GitPatch.FromBuffers(
            Encoding.UTF8.GetBytes(Lines20), "file.txt",
            Encoding.UTF8.GetBytes(Lines20Changed), "file.txt",
            new GitDiffOptions { ContextLines = 1 });

        Assert.Equal(2, patch.Hunks.Count);
        return patch;
    }

    private static string Apply(string source, GitPatch patch, GitApplyOptions? options = null)
    {
        using var result = new ArrayPoolBufferWriter<byte>();

        Assert.True(GitApply.ApplyPatch(result, out _, out _, Encoding.UTF8.GetBytes(source), patch, options));

        return Encoding.UTF8.GetString(result.WrittenSpan);
    }

    [Fact]
    public void HunkCallbackSeesEveryHunk()
    {
        var patch = TwoHunkPatch();
        var seen = new List<GitDiffHunk>();

        var options = new GitApplyOptions
        {
            HunkCallback = hunk =>
            {
                seen.Add(hunk);
                return GitApplyCallbackResult.Apply;
            }
        };

        Assert.Equal(Lines20Changed, Apply(Lines20, patch, options));
        Assert.Equal(patch.Hunks, seen);
    }

    [Fact]
    public void HunkCallbackSkipShiftsLaterHunks()
    {
        var patch = TwoHunkPatch();

        // The second hunk starts at new line 18; without the skipped line it's found at line 17 of the source
        var options = new GitApplyOptions
        {
            HunkCallback = hunk => hunk == patch.Hunks[0] ? GitApplyCallbackResult.Skip : GitApplyCallbackResult.Apply
        };

        Assert.Equal(Lines20.Replace("line 18\n", "LINE 18\n"), Apply(Lines20, patch, options));
    }

    [Fact]
    public void HunkCallbackSkipAll()
    {
        var options = new GitApplyOptions { HunkCallback = _ => GitApplyCallbackResult.Skip };

        Assert.Equal(Lines20, Apply(Lines20, TwoHunkPatch(), options));
    }

    [Fact]
    public void HunkCallbackAbort()
    {
        var patch = TwoHunkPatch();
        int calls = 0;

        var options = new GitApplyOptions
        {
            HunkCallback = _ => ++calls == 2 ? GitApplyCallbackResult.Abort : GitApplyCallbackResult.Apply
        };

        using var result = new ArrayPoolBufferWriter<byte>();

        Assert.False(GitApply.ApplyPatch(result, out _, out _, Encoding.UTF8.GetBytes(Lines20), patch, options));
        Assert.Equal(2, calls);
    }

    [Fact]
    public void HunkIsOnlyLookedForAtItsLine()
    {
        // Unlike git apply, a hunk is not searched for when the file has moved: one more line at the top makes the patch
        // fail
        var patch = GitPatch.Parse(Encoding.UTF8.GetBytes(PatchOriginalToChangeMiddle));

        var e = Assert.Throws<GitApplyFailedException>(() => Apply("one more line\n" + FileOriginal, patch));
        Assert.Equal("hunk at line 3 did not apply", e.Message);
    }

    [Fact]
    public void NoNewlineAtEndOfFileDoesNotChangeThePatch()
    {
        // The patch's own line before "\ No newline at end of file" is kept as it is, so the patch prints the same and
        // applies the same way again
        var patch = GitPatch.Parse(Encoding.UTF8.GetBytes(PatchAppendNoNl));

        Assert.Equal(FileAppendNoNl, Apply(FileOriginal, patch));
        Assert.Equal(PatchAppendNoNl, patch.ToText());
        Assert.Equal(FileAppendNoNl, Apply(FileOriginal, patch));
    }

    [Fact]
    public void BinaryPatchWithoutDataKeepsTheContents()
    {
        // Identical binary buffers give an unmodified binary delta with empty data on both sides. The apply must keep the
        // file, not empty it.
        var patch = GitPatch.FromBuffers(
            FileBinaryDeltaOriginal, "binary.bin",
            FileBinaryDeltaOriginal, "binary.bin",
            new GitDiffOptions { Flags = GitDiffOptionFlags.ShowBinary });

        Assert.Equal(GitDeltaType.Unmodified, patch.Delta.Status);
        Assert.True((patch.Delta.Flags & GitDiffFlags.Binary) != 0);
        Assert.True(patch.Binary.ContainsData);

        using var result = new ArrayPoolBufferWriter<byte>();

        Assert.True(GitApply.ApplyPatch(result, out _, out _, FileBinaryDeltaOriginal, patch, null));
        Assert.Equal(FileBinaryDeltaOriginal, result.WrittenSpan.ToArray());
    }

    [Fact]
    public void BinaryPatchWithoutContents()
    {
        // "Binary files a/... and b/... differ" can't be applied
        var patch = GitPatch.Parse(Encoding.UTF8.GetBytes(PatchBinaryNotPrinted));

        using var result = new ArrayPoolBufferWriter<byte>();

        var e = Assert.Throws<GitApplyFailedException>(
            () => GitApply.ApplyPatch(result, out _, out _, FileBinaryDeltaOriginal, patch, null));
        Assert.Equal("patch does not contain binary data", e.Message);
    }

    [Fact]
    public void RemovalPatchLeavesFileContents()
    {
        var patch = GitPatch.Parse(Encoding.UTF8.GetBytes(PatchDeleteOriginal));

        var e = Assert.Throws<GitApplyFailedException>(() => Apply(FileOriginal + "more\n", patch));
        Assert.Equal("removal patch leaves file contents", e.Message);
    }
}
