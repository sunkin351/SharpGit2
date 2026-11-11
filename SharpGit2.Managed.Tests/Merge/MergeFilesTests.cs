using System.Text;

using SharpGit2.Managed.Index;
using SharpGit2.Managed.Merge;

namespace SharpGit2.Managed.Tests.Merge;

/// <summary>
/// Tests of merging files.
/// </summary>
public class MergeFilesTests : SharpGit2RepositoryTestBase
{
    private const string AutomergeableMergedFile =
        "this file is changed in master\n"
        + "this file is automergeable\n"
        + "this file is automergeable\n"
        + "this file is automergeable\n"
        + "this file is automergeable\n"
        + "this file is automergeable\n"
        + "this file is automergeable\n"
        + "this file is automergeable\n"
        + "this file is changed in branch\n";

    public MergeFilesTests()
    {
        this.InitSandbox(nameof(MergeFilesTests), null, "merge-resolve");

        // The user's merge.conflictstyle must not interfere
        this.Repository.Config.Set("merge.conflictstyle", "merge");
    }

    private static GitMergeFileInput Input(string content, string? path, GitFileMode mode)
    {
        return new GitMergeFileInput { Content = Encoding.UTF8.GetBytes(content), Path = path, Mode = mode };
    }

    private static GitMergeFileInput Input(byte[] content, string? path, GitFileMode mode)
    {
        return new GitMergeFileInput { Content = content, Path = path, Mode = mode };
    }

    private static string Text(GitMergeFileResult result) => Encoding.UTF8.GetString(result.Content.Span);

    private static GitIndexEntry Entry(string oid, string path, GitFileMode mode)
    {
        return new GitIndexEntry { Id = GitObjectID.Parse(oid), Path = path, Mode = (uint)mode };
    }

    [Fact]
    public void AutomergeFromBufs()
    {
        var ancestor = Input("0\n1\n2\n3\n4\n5\n6\n7\n8\n9\n10\n", "testfile.txt", GitFileMode.BlobExecutable);
        var ours = Input("Zero\n1\n2\n3\n4\n5\n6\n7\n8\n9\n10\n", "testfile.txt", GitFileMode.BlobExecutable);
        var theirs = Input("0\n1\n2\n3\n4\n5\n6\n7\n8\n9\nTen\n", "testfile.txt", GitFileMode.BlobExecutable);

        var result = GitMergeFile.Merge(ancestor, ours, theirs);

        Assert.True(result.Automergeable);
        Assert.Equal("testfile.txt", result.Path);
        Assert.Equal(GitFileMode.BlobExecutable, result.Mode);
        Assert.Equal("Zero\n1\n2\n3\n4\n5\n6\n7\n8\n9\nTen\n", Text(result));
    }

    [Fact]
    public void AutomergeUseBestPathAndMode()
    {
        var ancestor = Input("0\n1\n2\n3\n4\n5\n6\n7\n8\n9\n10\n", "testfile.txt", GitFileMode.BlobExecutable);
        var ours = Input("Zero\n1\n2\n3\n4\n5\n6\n7\n8\n9\n10\n", "testfile.txt", GitFileMode.Blob);
        var theirs = Input("0\n1\n2\n3\n4\n5\n6\n7\n8\n9\nTen\n", "theirs.txt", GitFileMode.BlobExecutable);

        var result = GitMergeFile.Merge(ancestor, ours, theirs);

        Assert.True(result.Automergeable);
        Assert.Equal("theirs.txt", result.Path);
        Assert.Equal(GitFileMode.Blob, result.Mode);
        Assert.Equal("Zero\n1\n2\n3\n4\n5\n6\n7\n8\n9\nTen\n", Text(result));
    }

    [Fact]
    public void ConflictFromBufs()
    {
        var ancestor = Input("Hello!\nAncestor!\n", "testfile.txt", GitFileMode.BlobExecutable);
        var ours = Input("Aloha!\nOurs.\n", "testfile.txt", GitFileMode.Blob);
        var theirs = Input("Hi!\nTheirs.\n", "theirs.txt", GitFileMode.BlobExecutable);

        var result = GitMergeFile.Merge(ancestor, ours, theirs);

        Assert.False(result.Automergeable);
        Assert.Equal("theirs.txt", result.Path);
        Assert.Equal(GitFileMode.Blob, result.Mode);
        Assert.Equal(
            "<<<<<<< testfile.txt\nAloha!\nOurs.\n=======\nHi!\nTheirs.\n>>>>>>> theirs.txt\n",
            Text(result));
    }

    [Fact]
    public void AutomergeFromIndex()
    {
        var ancestor = Entry("6212c31dab5e482247d7977e4f0dd3601decf13b", "automergeable.txt", GitFileMode.Blob);
        var ours = Entry("ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", "automergeable.txt", GitFileMode.BlobExecutable);
        var theirs = Entry("058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe", "newname.txt", GitFileMode.Blob);

        var result = this.Repository.MergeFileFromIndex(ancestor, ours, theirs);

        Assert.True(result.Automergeable);
        Assert.Equal("newname.txt", result.Path);
        Assert.Equal(GitFileMode.BlobExecutable, result.Mode);
        Assert.Equal(AutomergeableMergedFile, Text(result));
    }

    [Fact]
    public void AutomergeZeroByte()
    {
        var ancestor = Entry("d427e0b2e138501a3d15cc376077a3631e15bd46", "automergeable.txt", GitFileMode.Blob);
        var ours = Entry("e69de29bb2d1d6434b8b29ae775ad8c2e48c5391", "empty.txt", GitFileMode.Blob);
        var theirs = Entry("d427e0b2e138501a3d15cc376077a3631e15bd46", "automergeable.txt", GitFileMode.Blob);

        var result = this.Repository.MergeFileFromIndex(ancestor, ours, theirs);

        Assert.True(result.Automergeable);
        Assert.Equal("empty.txt", result.Path);
        Assert.Equal(GitFileMode.Blob, result.Mode);
        Assert.Equal(0, result.Content.Length);
    }

    [Fact]
    public void AutomergeFromIndexDeleteFile()
    {
        var ancestor = Entry("d427e0b2e138501a3d15cc376077a3631e15bd46", "automergeable.txt", GitFileMode.Blob);
        var theirs = Entry("d427e0b2e138501a3d15cc376077a3631e15bd46", "automergeable.txt", GitFileMode.Blob);

        var result = this.Repository.MergeFileFromIndex(ancestor, null, theirs);

        Assert.True(result.Automergeable);
        Assert.Null(result.Path);
        Assert.Equal(GitFileMode.Unreadable, result.Mode);
        Assert.Equal(0, result.Content.Length);
    }

    [Fact]
    public void AutomergeFromIndexAddFile()
    {
        var ours = Entry("d427e0b2e138501a3d15cc376077a3631e15bd46", "automergeable.txt", GitFileMode.Blob);

        var result = this.Repository.MergeFileFromIndex(null, ours, null);

        Assert.True(result.Automergeable);
        Assert.Equal("automergeable.txt", result.Path);
        Assert.Equal(GitFileMode.Blob, result.Mode);
    }

    [Fact]
    public void AutomergeWhitespaceEol()
    {
        var ancestor = Input("0 \n1\n2\n3\n4\n5\n6\n7\n8\n9\n10 \n", "testfile.txt", GitFileMode.BlobExecutable);
        var ours = Input("Zero\n1\n2\n3\n4\n5\n6\n7\n8\n9\n10\n", "testfile.txt", GitFileMode.BlobExecutable);
        var theirs = Input("0\n1\n2\n3\n4\n5\n6\n7\n8\n9\nTen\n", "testfile.txt", GitFileMode.BlobExecutable);

        var options = new GitMergeFileOptions { Flags = GitMergeFileFlags.IgnoreWhitespaceEol };
        var result = GitMergeFile.Merge(ancestor, ours, theirs, options);

        Assert.True(result.Automergeable);
        Assert.Equal("testfile.txt", result.Path);
        Assert.Equal(GitFileMode.BlobExecutable, result.Mode);
        Assert.Equal("Zero\n1\n2\n3\n4\n5\n6\n7\n8\n9\nTen\n", Text(result));
    }

    [Fact]
    public void AutomergeWhitespaceChange()
    {
        var ancestor = Input("0\n1\n2\n3\n4\n5 XXX\n6YYY\n7\n8\n9\n10\n", "testfile.txt", GitFileMode.BlobExecutable);
        var ours = Input("Zero\n1\n2\n3\n4\n5 XXX\n6 YYY\n7\n8\n9\n10\n", "testfile.txt", GitFileMode.BlobExecutable);
        var theirs = Input("0\n1\n2\n3\n4\n5 XXX\n6  YYY\n7\n8\n9\nTen\n", "testfile.txt", GitFileMode.BlobExecutable);

        var options = new GitMergeFileOptions { Flags = GitMergeFileFlags.IgnoreWhitespaceChange };
        var result = GitMergeFile.Merge(ancestor, ours, theirs, options);

        Assert.True(result.Automergeable);
        Assert.Equal("testfile.txt", result.Path);
        Assert.Equal(GitFileMode.BlobExecutable, result.Mode);
        Assert.Equal("Zero\n1\n2\n3\n4\n5 XXX\n6 YYY\n7\n8\n9\nTen\n", Text(result));
    }

    [Fact]
    public void DoesntAddNewline()
    {
        var ancestor = Input("0\n1\n2\n3\n4\n5 XXX\n6YYY\n7\n8\n9\n10", "testfile.txt", GitFileMode.BlobExecutable);
        var ours = Input("Zero\n1\n2\n3\n4\n5 XXX\n6 YYY\n7\n8\n9\n10", "testfile.txt", GitFileMode.BlobExecutable);
        var theirs = Input("0\n1\n2\n3\n4\n5 XXX\n6  YYY\n7\n8\n9\nTen", "testfile.txt", GitFileMode.BlobExecutable);

        var options = new GitMergeFileOptions { Flags = GitMergeFileFlags.IgnoreWhitespaceChange };
        var result = GitMergeFile.Merge(ancestor, ours, theirs, options);

        Assert.True(result.Automergeable);
        Assert.Equal("testfile.txt", result.Path);
        Assert.Equal(GitFileMode.BlobExecutable, result.Mode);
        Assert.Equal("Zero\n1\n2\n3\n4\n5 XXX\n6 YYY\n7\n8\n9\nTen", Text(result));
    }

    [Fact(Skip = "Needs inputs over 1023 MiB (native passes a size without data)")]
    public void SkipsLargeFiles()
    {
    }

    [Fact]
    public void SkipsBinaries()
    {
        var ancestor = Input("ance\0stor\0", "ancestor.txt", GitFileMode.BlobExecutable);
        var ours = Input("foo\0bar\0", "ours.txt", GitFileMode.BlobExecutable);
        var theirs = Input("bar\0foo\0", "theirs.txt", GitFileMode.Blob);

        var result = GitMergeFile.Merge(ancestor, ours, theirs);

        Assert.False(result.Automergeable);
    }

    [Fact]
    public void HandlesBinariesWhenFavored()
    {
        var ancestor = Input("ance\0stor\0", "ancestor.txt", GitFileMode.BlobExecutable);
        var ours = Input("foo\0bar\0", "ours.txt", GitFileMode.BlobExecutable);
        var theirs = Input("bar\0foo\0", "theirs.txt", GitFileMode.Blob);

        var options = new GitMergeFileOptions { Favor = GitMergeFileFavor.Ours };
        var result = GitMergeFile.Merge(ancestor, ours, theirs, options);

        Assert.True(result.Automergeable);
        Assert.Equal("ours.txt", result.Path);
        Assert.Equal(GitFileMode.BlobExecutable, result.Mode);
        Assert.Equal(ours.Content.ToArray(), result.Content.ToArray());
    }

    [Fact]
    public void CrlfConflictMarkersForCrlfFiles()
    {
        var ancestor = Input("This file has\r\nCRLF line endings.\r\n", "file.txt", GitFileMode.Blob);
        var ours = Input("This file\r\ndoes, too.\r\n", "file.txt", GitFileMode.Blob);
        var theirs = Input("And so does\r\nthis one.\r\n", "file.txt", GitFileMode.Blob);

        var options = new GitMergeFileOptions();
        var result = GitMergeFile.Merge(ancestor, ours, theirs, options);

        Assert.False(result.Automergeable);
        Assert.Equal(
            "<<<<<<< file.txt\r\nThis file\r\ndoes, too.\r\n"
            + "=======\r\nAnd so does\r\nthis one.\r\n>>>>>>> file.txt\r\n",
            Text(result));

        options.Flags |= GitMergeFileFlags.StyleDiff3;
        result = GitMergeFile.Merge(ancestor, ours, theirs, options);

        Assert.False(result.Automergeable);
        Assert.Equal(
            "<<<<<<< file.txt\r\nThis file\r\ndoes, too.\r\n"
            + "||||||| file.txt\r\nThis file has\r\nCRLF line endings.\r\n"
            + "=======\r\nAnd so does\r\nthis one.\r\n>>>>>>> file.txt\r\n",
            Text(result));
    }

    [Fact]
    public void ConflictsInZdiff3()
    {
        var ancestor = Input("1,\n# add more here\n3,\n", "file.txt", GitFileMode.Blob);
        var ours = Input("1,\nfoo,\nbar,\nbaz,\n3,\n", "file.txt", GitFileMode.Blob);
        var theirs = Input("1,\nfoo,\nbar,\nquux,\nwoot,\nbaz,\n3,\n", "file.txt", GitFileMode.Blob);

        var options = new GitMergeFileOptions { Flags = GitMergeFileFlags.StyleZDiff3 };
        var result = GitMergeFile.Merge(ancestor, ours, theirs, options);

        Assert.False(result.Automergeable);
        Assert.Equal(
            "1,\nfoo,\nbar,\n"
            + "<<<<<<< file.txt\n"
            + "||||||| file.txt\n# add more here\n"
            + "=======\nquux,\nwoot,\n"
            + ">>>>>>> file.txt\nbaz,\n3,\n",
            Text(result));
    }
}
