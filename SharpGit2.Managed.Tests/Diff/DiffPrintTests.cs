using System.Text;

using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Tree;

using static SharpGit2.Managed.Tests.Diff.DiffHelpers;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// The printing of diffs: the headers, the quoting of paths, and checks of the other formats and of patch
/// ids against git.
/// </summary>
/// <remarks>
/// The expectations for the raw, name-only and name-status formats, and for patch ids of generated diffs,
/// come from the diff_format_email repository's output. They agree with git 2.56 (<c>git diff-tree
/// --no-renames</c>, <c>git patch-id --stable</c>) except in a few details: the raw format always puts
/// "..." after the ids, name-status shows a mode change as two paths, and patch ids hash the ---/+++
/// lines of an added empty file and the "Binary files" line of a binary file.
/// </remarks>
public class DiffPrintTests : SharpGit2RepositoryTestBase
{
    private GitRepository Sandbox(string fixture)
    {
        this.InitSandbox(nameof(DiffPrintTests), null, fixture);
        return this.Repository;
    }

    private GitDiff CommitDiff(string id, GitDiffOptions? options = null)
    {
        var repo = this.Repository!;
        var prefix = GitObjectID.Parse(id.PadRight(GitObjectID.SHA1HexSize, '0'), GitObjectIDType.SHA1);
        var commit = (GitCommit)repo.Objects.LookupPrefix(in prefix, (ushort)id.Length);

        return GitDiff.FromCommit(repo, commit, options);
    }

    [Fact]
    public void CanPrintJustHeaders()
    {
        var repo = this.Sandbox("status");
        var one = ResolveCommitToTree(repo, "26a125e");

        var diff = GitDiff.TreeToIndex(repo, one);

        // Only the file headers, without hunks
        int counter = 0;

        foreach (var printed in diff.Print(GitDiffFormat.PatchHeader))
        {
            Assert.Equal(GitDiffLineType.FileHDR, printed.Line.Origin);
            Assert.Null(printed.Hunk);
            counter++;
        }

        Assert.Equal(8, counter);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("foo", "foo")]
    [InlineData("foo/bar/baz.c", "foo/bar/baz.c")]
    [InlineData("foo bar", "foo bar")]
    [InlineData("\"\\\"leading quote\"", "\"leading quote")]
    [InlineData("\"slash\\\\y\"", "slash\\y")]
    [InlineData("\"foo\\r\\nbar\"", "foo\r\nbar")]
    [InlineData("\"foo\\177bar\"", "foo\u007fbar")]
    [InlineData("\"foo\\001bar\"", "foo\u0001bar")]
    [InlineData("\"foo\\377bar\"", "fooÿbar")]
    [InlineData("\"!bang\"", "!bang")]
    public void QuoteSucceeds(string expected, string input)
    {
        // The input is bytes (Latin-1 here, for \377)
        byte[] quoted = DiffPrinter.Quote(Encoding.Latin1.GetBytes(input));

        Assert.Equal(expected, Encoding.Latin1.GetString(quoted));
    }

    [Fact]
    public void QuotesPathsInHeaders()
    {
        // Like git (with core.quotepath): the bytes of non-ASCII characters in octal, inside quotes with the prefix
        const string expected =
            "diff --git \"a/tab\\there\" \"b/tab\\there\"\n"
            + "new file mode 100644\n"
            + "index 0000000..257cc56\n"
            + "--- /dev/null\n"
            + "+++ \"b/tab\\there\"\n"
            + "@@ -0,0 +1 @@\n"
            + "+foo\n"
            + "diff --git \"a/\\346\\227\\245\" \"b/\\346\\227\\245\"\n"
            + "new file mode 100644\n"
            + "index 0000000..257cc56\n"
            + "--- /dev/null\n"
            + "+++ \"b/\\346\\227\\245\"\n"
            + "@@ -0,0 +1 @@\n"
            + "+foo\n";

        var repo = this.Sandbox("empty_standard_repo");

        var blob = repo.CreateBlob("foo\n"u8);
        var builder = new GitTree.Builder(repo);
        builder.Insert("tab\there", in blob, GitFileMode.Blob);
        builder.Insert("日", in blob, GitFileMode.Blob);
        var treeId = builder.Write();

        var diff = GitDiff.TreeToTree(repo, null, repo.Objects.LookupTree(in treeId));

        Assert.Equal(expected, diff.ToText());
    }

    [Theory]
    [InlineData(GitDeltaType.Unmodified, ' ')]
    [InlineData(GitDeltaType.Added, 'A')]
    [InlineData(GitDeltaType.Deleted, 'D')]
    [InlineData(GitDeltaType.Modified, 'M')]
    [InlineData(GitDeltaType.Renamed, 'R')]
    [InlineData(GitDeltaType.Copied, 'C')]
    [InlineData(GitDeltaType.Ignored, 'I')]
    [InlineData(GitDeltaType.Untracked, '?')]
    [InlineData(GitDeltaType.TypeChange, 'T')]
    [InlineData(GitDeltaType.Unreadable, 'X')]
    [InlineData(GitDeltaType.Conflicted, ' ')]
    public void StatusChar(GitDeltaType status, char expected)
    {
        Assert.Equal(expected, GitDiff.StatusChar(status));
    }

    [Theory]
    // Added files, a modification, a mode change, and a deletion with an addition
    [InlineData("10808fe", ":000000 100644 0000000... e909123... A\tfile2.txt\n:000000 100644 0000000... 9435022... A\tfile3.txt\n")]
    [InlineData("9264b96", ":100644 100644 94aaae8... af8f41d... M\tfile1.txt\n")]
    [InlineData("7ade76d", ":100644 100755 a97157a... a97157a... M\tfile1.txt.renamed\n")]
    [InlineData("6e05acc", ":100644 000000 af8f41d... 0000000... D\tfile1.txt\n:000000 100644 0000000... a97157a... A\tfile1.txt.renamed\n")]
    public void Raw(string commit, string expected)
    {
        this.Sandbox("diff_format_email");

        Assert.Equal(expected, this.CommitDiff(commit).ToText(GitDiffFormat.Raw));
    }

    [Fact]
    public void RawWithFullIds()
    {
        this.Sandbox("diff_format_email");

        var diff = this.CommitDiff("9264b96", new GitDiffOptions { IdAbbreviation = 40 });

        // The "..." also comes after the full ids
        Assert.Equal(
            ":100644 100644 94aaae8954e8bb613de636071da663a621695911... af8f41d0cb7a3079a8f8e231ea2ab8b97837ce13... M\tfile1.txt\n",
            diff.ToText(GitDiffFormat.Raw));
    }

    [Theory]
    [InlineData("10808fe", "file2.txt\nfile3.txt\n", "A\tfile2.txt\nA\tfile3.txt\n")]
    [InlineData("9264b96", "file1.txt\n", "M\tfile1.txt\n")]
    [InlineData("7ade76d", "file1.txt.renamed\n", "M\tfile1.txt.renamed  file1.txt.renamed*\n")]
    [InlineData("6e05acc", "file1.txt\nfile1.txt.renamed\n", "D\tfile1.txt\nA\tfile1.txt.renamed\n")]
    public void NameOnlyAndNameStatus(string commit, string nameOnly, string nameStatus)
    {
        this.Sandbox("diff_format_email");

        var diff = this.CommitDiff(commit);

        Assert.Equal(nameOnly, diff.ToText(GitDiffFormat.NameOnly));
        Assert.Equal(nameStatus, diff.ToText(GitDiffFormat.NameStatus));
    }

    [Fact]
    public void UnknownFormatThrows()
    {
        this.Sandbox("diff_format_email");

        Assert.Throws<ArgumentOutOfRangeException>(() => this.CommitDiff("9264b96").Print((GitDiffFormat)7));
    }

    [Theory]
    [InlineData("f3d35bd", "3b0ad18d55bffa18bd221ceb24b67eaec05253f2")] // an empty file added (git: c377cf0)
    [InlineData("fca0c10", "436b85aca72789d28940b19bf5164e8e401cf681")]
    [InlineData("9264b96", "32c6581190219c969ec6ca7b25a65620d192f277")]
    [InlineData("6e05acc", "0eddf1ca40ec08b42f255e33f755d49b224bc65a")]
    [InlineData("7ade76d", "62af3fd7b85fe181400bd4cf531d51be093ec49e")] // a mode change
    [InlineData("10808fe", "98cf64248971dd2abd06fba6ef5a88da005d4c59")]
    [InlineData("873806f", "00e9f316656b107a140d14c47f964afeafae0931")]
    [InlineData("77d0a3e", "6eef3af20f3a730a934234e0a34ad38fb748e13f")]
    [InlineData("cd471f0", "d9b620d0db2924908c1ca78c25884eaa555c1a66")] // several hunks
    [InlineData("8947a46", "a3ede81ac4b96814d30fabe7aed6187c12ac2d76")]
    [InlineData("3991dce", "da2b7aae1d32c807d79fb0d8807a000bf001de0c")]
    [InlineData("4ca1008", "6cfc311cfb4a38b1a43057da6853e66e4086271e")]
    [InlineData("627e7e1", "2f5d847d4e53dd37ed1fb614b0d39b1e95c45fd1")]
    [InlineData("06b7b69", "a1ea6850b95392e4e1920409e7ea1ea6b27d54f5")]
    [InlineData("5219b97", "509e7920f2d110f1af5d562a5e12a429aa0c0fc1")]
    [InlineData("bb07a00", "6c1f9b4db299b2b93975bcd76cea8962fac1c1ca")]
    [InlineData("0db2a26", "7542c90d231bfdb454e403d74a36da53b45c677c")]
    public void PatchId(string commit, string expected)
    {
        this.Sandbox("diff_format_email");

        Assert.Equal(GitObjectID.Parse(expected, GitObjectIDType.SHA1), this.CommitDiff(commit).GetPatchId());
    }

    [Theory]
    // git hashes binary patches differently
    [InlineData("897d3af", "38c4cf8a4951ba3d76f23f153bb1aec9a3a640a7")]
    [InlineData("8d7523f", "c0cf81a7f3451f18836c364b164a14e92ee1ab44")]
    [InlineData("a3ac918", "c0cf81a7f3451f18836c364b164a14e92ee1ab44")] // the same as the previous one: no contents
    public void PatchIdOfBinaryFiles(string commit, string expected)
    {
        this.Sandbox("diff_format_email");

        Assert.Equal(GitObjectID.Parse(expected, GitObjectIDType.SHA1), this.CommitDiff(commit).GetPatchId());
    }

    [Fact]
    public void PatchIdOfAnEmptyDiffIsTheHashOfNothing()
    {
        var repo = this.Sandbox("diff_format_email");
        var tree = ResolveCommitToTree(repo, "9264b96");

        // The SHA-1 of no data
        Assert.Equal(
            GitObjectID.Parse("da39a3ee5e6b4b0d3255bfef95601890afd80709", GitObjectIDType.SHA1),
            GitDiff.TreeToTree(repo, tree, tree).GetPatchId());
    }
}
