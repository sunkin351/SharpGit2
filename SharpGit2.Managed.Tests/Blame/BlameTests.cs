using System.Text;

using SharpGit2.Managed.Blame;

namespace SharpGit2.Managed.Tests.Blame;

/// <summary>Helpers for the blame tests.</summary>
internal static class BlameHelpers
{
    // Checks a hunk: "0000..." is the zero id, and any other id is resolved with revparse
    public static void CheckHunk(GitRepository repo, GitBlame blame, int index, int startLine, int length, bool boundary, string commitId, string origPath)
    {
        var hunk = blame.GetHunk(index);
        Assert.NotNull(hunk);

        var expected = commitId.StartsWith("0000", StringComparison.Ordinal)
            ? new GitObjectID(GitObjectIDType.SHA1)
            : repo.RevParseSingle(commitId)!.Oid;

        Assert.True(startLine == hunk.FinalStartLineNumber, $"hunk {index}: start line {hunk.FinalStartLineNumber}, expected {startLine}");
        Assert.True(length == hunk.LinesInHunk, $"hunk {index}: {hunk.LinesInHunk} lines, expected {length}");
        Assert.Equal(expected, hunk.FinalCommitId);
        Assert.Equal(hunk.FinalCommitId, hunk.OrigCommitId);
        Assert.Equal(origPath, hunk.OrigPath);
        Assert.True(boundary == hunk.IsBoundary, $"hunk {index}: boundary {hunk.IsBoundary}, expected {boundary}");
    }
}

/// <summary>
/// Simple blame tests. The tests that blame a full clone come from <c>SHARPGIT2_LIBGIT2_REPO</c>, and they skip
/// without it.
/// </summary>
public sealed class BlameSimpleTests
{
    private static void CheckHunk(GitRepository repo, GitBlame blame, int index, int startLine, int length, bool boundary, string commitId, string origPath) =>
        BlameHelpers.CheckHunk(repo, blame, index, startLine, length, boundary, commitId, origPath);

    [Fact]
    public void TrivialTestrepo()
    {
        using var repo = GitRepository.Open(SharpGit2BasicTests.Fixture("testrepo/.gitted"));
        var blame = repo.BlameFile("branch_file.txt");

        Assert.Equal(2, blame.Hunks.Count);
        CheckHunk(repo, blame, 0, 1, 1, false, "c47800c7", "branch_file.txt");
        CheckHunk(repo, blame, 1, 2, 1, false, "a65fedf3", "branch_file.txt");
    }

    [Fact]
    public void TrivialBlamerepo()
    {
        using var repo = GitRepository.Open(SharpGit2BasicTests.Fixture("blametest.git"));
        var blame = repo.BlameFile("b.txt");

        Assert.Equal(4, blame.Hunks.Count);
        CheckHunk(repo, blame, 0, 1, 4, false, "da237394", "b.txt");
        CheckHunk(repo, blame, 1, 5, 1, true, "b99f7ac0", "b.txt");
        CheckHunk(repo, blame, 2, 6, 5, false, "63d671eb", "b.txt");
        CheckHunk(repo, blame, 3, 11, 5, false, "aa06ecca", "b.txt");
    }

    private static readonly (int Start, int Length, string Commit, string Path)[] Libgit2Hunks =
    [
        (1, 1, "d12299fe", "src/git.h"), (2, 1, "359fc2d2", "include/git2.h"), (3, 1, "d12299fe", "src/git.h"),
        (4, 2, "bb742ede", "include/git2.h"), (6, 5, "d12299fe", "src/git.h"), (11, 1, "96fab093", "include/git2.h"),
        (12, 1, "9d1dcca2", "src/git2.h"), (13, 1, "44908fe7", "src/git2.h"), (14, 1, "a15c550d", "include/git2.h"),
        (15, 1, "44908fe7", "src/git2.h"), (16, 1, "d12299fe", "src/git.h"), (17, 1, "44908fe7", "src/git2.h"),
        (18, 1, "d12299fe", "src/git.h"), (19, 1, "44908fe7", "src/git2.h"), (20, 1, "638c2ca4", "src/git2.h"),
        (21, 1, "44908fe7", "src/git2.h"), (22, 1, "d12299fe", "src/git.h"), (23, 2, "44908fe7", "src/git2.h"),
        (25, 1, "bf787bd8", "include/git2.h"), (26, 1, "0984c876", "include/git2.h"), (27, 1, "2f8a8ab2", "src/git2.h"),
        (28, 1, "27df4275", "include/git2.h"), (29, 1, "a346992f", "include/git2.h"), (30, 1, "d12299fe", "src/git.h"),
        (31, 5, "44908fe7", "src/git2.h"), (36, 1, "65b09b1d", "include/git2.h"), (37, 1, "d12299fe", "src/git.h"),
        (38, 1, "44908fe7", "src/git2.h"), (39, 1, "5d4cd003", "include/git2.h"), (40, 1, "41fb1ca0", "include/git2.h"),
        (41, 1, "2dc31040", "include/git2.h"), (42, 1, "764df57e", "include/git2.h"), (43, 1, "5280f4e6", "include/git2.h"),
        (44, 1, "613d5eb9", "include/git2.h"), (45, 1, "d12299fe", "src/git.h"), (46, 1, "111ee3fe", "include/git2.h"),
        (47, 1, "f004c4a8", "include/git2.h"), (48, 1, "111ee3fe", "include/git2.h"), (49, 1, "9c82357b", "include/git2.h"),
        (50, 1, "d6258deb", "include/git2.h"), (51, 1, "b311e313", "include/git2.h"), (52, 1, "3412391d", "include/git2.h"),
        (53, 1, "bfc9ca59", "include/git2.h"), (54, 1, "bf477ed4", "include/git2.h"), (55, 1, "edebceff", "include/git2.h"),
        (56, 1, "743a4b3b", "include/git2.h"), (57, 1, "0a32dca5", "include/git2.h"), (58, 1, "590fb68b", "include/git2.h"),
        (59, 1, "bf477ed4", "include/git2.h"), (60, 1, "d12299fe", "src/git.h"),
    ];

    [Fact]
    public void TrivialLibgit2()
    {
        // If the repo named by SHARPGIT2_LIBGIT2_REPO can't be opened, or isn't a full repo with proper history, skip this test
        string? path = Environment.GetEnvironmentVariable("SHARPGIT2_LIBGIT2_REPO");
        Assert.SkipWhen(string.IsNullOrEmpty(path) || !Directory.Exists(path), "SHARPGIT2_LIBGIT2_REPO isn't a libgit2 clone");

        using var repo = GitRepository.Open(path!);
        Assert.SkipWhen(repo.IsShallow(), "the libgit2 clone is shallow");

        var start = repo.RevParseSingle("359fc2d");
        Assert.SkipWhen(start == null, "the libgit2 clone doesn't have 359fc2d");

        var blame = repo.BlameFile("include/git2.h", new GitBlameOptions { NewestCommit = start!.Oid });

        for (int i = 0; i < Libgit2Hunks.Length; i++)
        {
            var (s, l, c, p) = Libgit2Hunks[i];
            CheckHunk(repo, blame, i, s, l, false, c, p);
        }
    }

    [Fact(Skip = "Tests native's object cache eviction (git_cache__max_storage), which has no managed counterpart")]
    public void TrivialLibgit2UnderCachePressure()
    {
    }

    [Fact]
    public void CanRestrictLinesMin()
    {
        using var repo = GitRepository.Open(SharpGit2BasicTests.Fixture("blametest.git"));
        var blame = repo.BlameFile("b.txt", new GitBlameOptions { MinLine = 8 });

        Assert.Equal(2, blame.Hunks.Count);
        CheckHunk(repo, blame, 0, 8, 3, false, "63d671eb", "b.txt");
        CheckHunk(repo, blame, 1, 11, 5, false, "aa06ecca", "b.txt");
    }

    [Fact]
    public void CanIgnoreWhitespaceChange()
    {
        using var repo = GitRepository.Open(SharpGit2BasicTests.Fixture("blametest.git"));
        var blame = repo.BlameFile("c.txt", new GitBlameOptions { Flags = GitBlameFlags.IgnoreWhitespace });

        Assert.Equal(1, blame.Hunks.Count);
        CheckHunk(repo, blame, 0, 1, 4, false, "702c7aa5", "c.txt");
    }

    [Fact]
    public void CanRestrictLinesMax()
    {
        using var repo = GitRepository.Open(SharpGit2BasicTests.Fixture("blametest.git"));
        var blame = repo.BlameFile("b.txt", new GitBlameOptions { MaxLine = 6 });

        Assert.Equal(3, blame.Hunks.Count);
        CheckHunk(repo, blame, 0, 1, 4, false, "da237394", "b.txt");
        CheckHunk(repo, blame, 1, 5, 1, true, "b99f7ac0", "b.txt");
        CheckHunk(repo, blame, 2, 6, 1, false, "63d671eb", "b.txt");
    }

    [Fact]
    public void CanRestrictLinesBoth()
    {
        using var repo = GitRepository.Open(SharpGit2BasicTests.Fixture("blametest.git"));
        var blame = repo.BlameFile("b.txt", new GitBlameOptions { MinLine = 2, MaxLine = 7 });

        Assert.Equal(3, blame.Hunks.Count);
        CheckHunk(repo, blame, 0, 2, 3, false, "da237394", "b.txt");
        CheckHunk(repo, blame, 1, 5, 1, true, "b99f7ac0", "b.txt");
        CheckHunk(repo, blame, 2, 6, 2, false, "63d671eb", "b.txt");
    }

    [Fact]
    public void CanBlameHugeFile()
    {
        using var repo = GitRepository.Open(SharpGit2BasicTests.Fixture("blametest.git"));
        var blame = repo.BlameFile("huge.txt");

        Assert.Equal(2, blame.Hunks.Count);
        CheckHunk(repo, blame, 0, 1, 65536, false, "4eecfea", "huge.txt");
        CheckHunk(repo, blame, 1, 65537, 1, false, "6653ff4", "huge.txt");
    }

    [Fact]
    public void CanRestrictToNewishCommits()
    {
        using var repo = GitRepository.Open(SharpGit2BasicTests.Fixture("testrepo.git"));
        var blame = repo.BlameFile("branch_file.txt", new GitBlameOptions { OldestCommit = repo.RevParseSingle("be3563a")!.Oid });

        Assert.Equal(2, blame.Hunks.Count);
        CheckHunk(repo, blame, 0, 1, 1, true, "be3563a", "branch_file.txt");
        CheckHunk(repo, blame, 1, 2, 1, false, "a65fedf", "branch_file.txt");
    }

    [Fact]
    public void CanRestrictToFirstParentCommits()
    {
        using var repo = GitRepository.Open(SharpGit2BasicTests.Fixture("blametest.git"));
        var blame = repo.BlameFile("b.txt", new GitBlameOptions { Flags = GitBlameFlags.FirstParent });

        Assert.Equal(4, blame.Hunks.Count);
        CheckHunk(repo, blame, 0, 1, 4, false, "da237394", "b.txt");
        CheckHunk(repo, blame, 1, 5, 1, true, "b99f7ac0", "b.txt");
        CheckHunk(repo, blame, 2, 6, 5, false, "63d671eb", "b.txt");
        CheckHunk(repo, blame, 3, 11, 5, false, "bc7c5ac2", "b.txt");
    }

    // Covers the lines of the blamed file, the hunk details, and a line range outside of the file
    [Fact]
    public void LinesHunkDetailsAndRange()
    {
        using var repo = GitRepository.Open(SharpGit2BasicTests.Fixture("testrepo.git"));
        var blame = repo.BlameFile("branch_file.txt");

        Assert.Equal(2, blame.LineCount);
        Assert.Equal("hi"u8.ToArray(), blame.GetLine(1).ToArray());
        Assert.Equal("bye!"u8.ToArray(), blame.GetLine(2).ToArray());
        Assert.Throws<ArgumentOutOfRangeException>(() => blame.GetLine(3));

        var hunk = blame.GetHunkByLine(2)!;
        var commit = repo.Objects.LookupCommit(hunk.FinalCommitId);
        Assert.Equal(commit.Author, hunk.FinalSignature);
        Assert.Equal(commit.Committer, hunk.FinalCommitter);
        Assert.Equal(hunk.FinalSignature, hunk.OrigSignature);
        Assert.Equal(commit.Summary, hunk.Summary);
        Assert.Equal(2, hunk.OrigStartLineNumber);

        Assert.Throws<ArgumentOutOfRangeException>(() => repo.BlameFile("branch_file.txt", new GitBlameOptions { MaxLine = 3 }));
        Assert.ThrowsAny<GitException>(() => repo.BlameFile("does-not-exist.txt"));
    }
}

/// <summary>Tests the getters of blame results.</summary>
public sealed class BlameGettersTests
{
    private readonly GitBlame blame = GitBlame.FromHunks("",
    [
        new GitBlameHunk(1, 3, 0, "a", GitObjectIDType.SHA1),
        new GitBlameHunk(4, 3, 0, "b", GitObjectIDType.SHA1),
        new GitBlameHunk(7, 3, 0, "c", GitObjectIDType.SHA1),
        new GitBlameHunk(10, 3, 0, "d", GitObjectIDType.SHA1),
        new GitBlameHunk(13, 3, 0, "e", GitObjectIDType.SHA1),
    ]);

    [Fact]
    public void ByIndex()
    {
        Assert.Equal("c", this.blame.GetHunk(2)!.OrigPath);
        Assert.Null(this.blame.GetHunk(95));
    }

    [Fact]
    public void ByLine()
    {
        Assert.Equal("b", this.blame.GetHunkByLine(5)!.OrigPath);
        Assert.Null(this.blame.GetHunkByLine(95));
    }
}

/// <summary>
/// Copy and move tracking in blame. It is not implemented yet, so these tests are placeholders.
/// </summary>
public sealed class BlameHarderTests
{
    private const string NotImplemented = "Copy and move tracking (GitBlameFlags.TrackCopies*) isn't implemented, like native (its tests are empty TODOs)";

    [Fact(Skip = NotImplemented)]
    public void M()
    {
    }

    [Fact(Skip = NotImplemented)]
    public void C()
    {
    }

    [Fact(Skip = NotImplemented)]
    public void Cc()
    {
    }

    [Fact(Skip = NotImplemented)]
    public void Ccc()
    {
    }
}

/// <summary>Tests blame on an in-memory buffer.</summary>
public sealed class BlameBufferTests : IDisposable
{
    private readonly GitRepository repo = GitRepository.Open(SharpGit2BasicTests.Fixture("blametest.git"));
    private readonly GitBlame fileBlame;

    public BlameBufferTests()
    {
        this.fileBlame = this.repo.BlameFile("b.txt");
    }

    public void Dispose() => this.repo.Dispose();

    private void CheckHunk(GitBlame blame, int index, int startLine, int length, bool boundary, string commitId, string origPath) =>
        BlameHelpers.CheckHunk(this.repo, blame, index, startLine, length, boundary, commitId, origPath);

    [Fact]
    public void FourEdits()
    {
        const string Buffer =
            "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "xEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "x\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "xBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "xBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "\n";

        var blame = this.fileBlame.BlameBuffer(Encoding.UTF8.GetBytes(Buffer));

        this.CheckHunk(blame, 0, 1, 2, false, "da237394", "b.txt");
        this.CheckHunk(blame, 1, 3, 1, false, "000000", "b.txt");
        this.CheckHunk(blame, 2, 4, 1, false, "da237394", "b.txt");
        this.CheckHunk(blame, 3, 5, 1, false, "000000", "b.txt");
        this.CheckHunk(blame, 4, 6, 1, false, "63d671eb", "b.txt");
        this.CheckHunk(blame, 5, 7, 1, false, "000000", "b.txt");
        this.CheckHunk(blame, 6, 8, 1, false, "63d671eb", "b.txt");
        this.CheckHunk(blame, 7, 9, 1, false, "000000", "b.txt");
        this.CheckHunk(blame, 8, 10, 1, false, "63d671eb", "b.txt");
        this.CheckHunk(blame, 9, 11, 5, false, "aa06ecca", "b.txt");
    }

    [Fact]
    public void TwoAddedLinesAndOneModified()
    {
        const string Buffer =
            "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "x\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "x\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "xBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "\n";

        var blame = this.fileBlame.BlameBuffer(Encoding.UTF8.GetBytes(Buffer));

        this.CheckHunk(blame, 0, 1, 3, false, "da237394", "b.txt");
        this.CheckHunk(blame, 1, 4, 1, false, "000000", "b.txt");
        this.CheckHunk(blame, 2, 5, 1, false, "da237394", "b.txt");
        this.CheckHunk(blame, 3, 6, 1, false, "000000", "b.txt");
        this.CheckHunk(blame, 4, 7, 1, false, "63d671eb", "b.txt");
        this.CheckHunk(blame, 5, 8, 1, false, "000000", "b.txt");
        this.CheckHunk(blame, 6, 9, 3, false, "63d671eb", "b.txt");
        this.CheckHunk(blame, 7, 12, 5, false, "aa06ecca", "b.txt");
    }

    [Fact]
    public void TwoAddedLines()
    {
        const string Buffer =
            "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "abc\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "def\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "\n";

        var blame = this.fileBlame.BlameBuffer(Encoding.UTF8.GetBytes(Buffer));

        this.CheckHunk(blame, 0, 1, 3, false, "da237394", "b.txt");
        this.CheckHunk(blame, 1, 4, 1, false, "000000", "b.txt");
        this.CheckHunk(blame, 2, 5, 1, false, "da237394", "b.txt");
        this.CheckHunk(blame, 3, 6, 1, false, "000000", "b.txt");
        this.CheckHunk(blame, 4, 7, 5, false, "63d671eb", "b.txt");
        this.CheckHunk(blame, 5, 12, 5, false, "aa06ecca", "b.txt");
    }

    [Fact]
    public void AddedBlocks()
    {
        const string Buffer =
            "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "\n"
            + "abcdefg\n"
            + "hijlmno\n"
            + "pqrstuv\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "abcdefg\n"
            + "hijlmno\n"
            + "pqrstuv\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "\n"
            + "abcdefg\n"
            + "hijlmno\n"
            + "pqrstuv\n";

        var blame = this.fileBlame.BlameBuffer(Encoding.UTF8.GetBytes(Buffer));

        this.CheckHunk(blame, 0, 1, 4, false, "da237394", "b.txt");
        this.CheckHunk(blame, 1, 5, 1, true, "b99f7ac0", "b.txt");
        this.CheckHunk(blame, 2, 6, 3, false, "000000", "b.txt");
        this.CheckHunk(blame, 3, 9, 4, false, "63d671eb", "b.txt");
        this.CheckHunk(blame, 4, 13, 3, false, "000000", "b.txt");
        this.CheckHunk(blame, 5, 16, 5, false, "aa06ecca", "b.txt");
        this.CheckHunk(blame, 6, 21, 3, false, "000000", "b.txt");
    }

    [Fact]
    public void OverlappingBlocks()
    {
        const string Buffer =
            "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "abcdefg\n"
            + "hijlmno\n"
            + "pqrstuv\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "\n";

        var blame = this.fileBlame.BlameBuffer(Encoding.UTF8.GetBytes(Buffer));

        this.CheckHunk(blame, 0, 1, 3, false, "da237394", "b.txt");
        this.CheckHunk(blame, 1, 4, 3, false, "000000", "b.txt");
        this.CheckHunk(blame, 2, 7, 4, false, "63d671eb", "b.txt");
        this.CheckHunk(blame, 3, 11, 5, false, "aa06ecca", "b.txt");
    }

    [Fact]
    public void TwoAddSplitsHunk()
    {
        const string Buffer =
            "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "abc\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "abc\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "\n";

        var blame = this.fileBlame.BlameBuffer(Encoding.UTF8.GetBytes(Buffer));

        this.CheckHunk(blame, 0, 1, 2, false, "da237394", "b.txt");
        this.CheckHunk(blame, 1, 3, 1, false, "00000000", "b.txt");
        this.CheckHunk(blame, 2, 4, 2, false, "da237394", "b.txt");
        this.CheckHunk(blame, 3, 6, 1, true, "b99f7ac0", "b.txt");
        this.CheckHunk(blame, 4, 7, 2, false, "63d671eb", "b.txt");
        this.CheckHunk(blame, 5, 9, 1, false, "00000000", "b.txt");
        this.CheckHunk(blame, 6, 10, 3, false, "63d671eb", "b.txt");
        this.CheckHunk(blame, 7, 13, 5, false, "aa06ecca", "b.txt");
    }

    [Fact]
    public void AddedLine()
    {
        const string Buffer =
            "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "\n"
            + "abcdefg\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "\n";

        var blame = this.fileBlame.BlameBuffer(Encoding.UTF8.GetBytes(Buffer));

        Assert.Equal(5, blame.Hunks.Count);
        this.CheckHunk(blame, 2, 6, 1, false, "000000", "b.txt");
        var hunk = blame.GetHunkByLine(16);
        Assert.NotNull(hunk);
        Assert.Equal("Ben Straub", hunk.FinalSignature!.Value.Name);
    }

    [Fact]
    public void AddedLines()
    {
        const string Buffer =
            "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "\n"
            + "\n"
            + "\n"
            + "\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "\n"
            + "\n"
            + "\n"
            + "\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "\n"
            + "\n"
            + "\n"
            + "\n";

        var blame = this.fileBlame.BlameBuffer(Encoding.UTF8.GetBytes(Buffer));

        Assert.Equal(7, blame.Hunks.Count);
        this.CheckHunk(blame, 2, 6, 3, false, "000000", "b.txt");
        this.CheckHunk(blame, 4, 14, 3, false, "000000", "b.txt");
        this.CheckHunk(blame, 6, 22, 3, false, "000000", "b.txt");
    }

    [Fact]
    public void DeletedLine()
    {
        const string Buffer =
            "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "\n";

        var blame = this.fileBlame.BlameBuffer(Encoding.UTF8.GetBytes(Buffer));

        this.CheckHunk(blame, 2, 6, 3, false, "63d671eb", "b.txt");
        this.CheckHunk(blame, 3, 9, 1, false, "63d671eb", "b.txt");
        this.CheckHunk(blame, 4, 10, 5, false, "aa06ecca", "b.txt");
    }

    [Fact]
    public void AddSplitsHunk()
    {
        const string Buffer =
            "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "abc\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "\n";

        var blame = this.fileBlame.BlameBuffer(Encoding.UTF8.GetBytes(Buffer));

        this.CheckHunk(blame, 2, 6, 2, false, "63d671eb", "b.txt");
        this.CheckHunk(blame, 3, 8, 1, false, "00000000", "b.txt");
        this.CheckHunk(blame, 4, 9, 3, false, "63d671eb", "b.txt");
    }

    [Fact]
    public void DeleteCrossesHunkBoundary()
    {
        const string Buffer =
            "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "\n";

        var blame = this.fileBlame.BlameBuffer(Encoding.UTF8.GetBytes(Buffer));

        this.CheckHunk(blame, 2, 6, 1, false, "63d671eb", "b.txt");
        this.CheckHunk(blame, 3, 7, 2, false, "aa06ecca", "b.txt");
    }

    [Fact]
    public void ReplaceLine()
    {
        const string Buffer =
            "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "abc\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "\n";

        var blame = this.fileBlame.BlameBuffer(Encoding.UTF8.GetBytes(Buffer));

        this.CheckHunk(blame, 2, 6, 1, false, "63d671eb", "b.txt");
        this.CheckHunk(blame, 3, 7, 1, false, "00000000", "b.txt");
        this.CheckHunk(blame, 4, 8, 3, false, "63d671eb", "b.txt");
    }

    [Fact]
    public void AddLinesAtEnd()
    {
        const string Buffer =
            "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\n"
            + "\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\n"
            + "\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC\n"
            + "\n"
            + "abc\n"
            + "def\n";

        var blame = this.fileBlame.BlameBuffer(Encoding.UTF8.GetBytes(Buffer));

        Assert.Equal(5, blame.Hunks.Count);
        this.CheckHunk(blame, 0, 1, 4, false, "da237394", "b.txt");
        this.CheckHunk(blame, 1, 5, 1, true, "b99f7ac0", "b.txt");
        this.CheckHunk(blame, 2, 6, 5, false, "63d671eb", "b.txt");
        this.CheckHunk(blame, 3, 11, 5, false, "aa06ecca", "b.txt");
        this.CheckHunk(blame, 4, 16, 2, false, "00000000", "b.txt");
    }

    [Fact]
    public void Index()
    {
        var fileBlame = this.repo.BlameFile("file.txt");

        var blame = fileBlame.BlameBuffer("Hello\nWorld!"u8.ToArray());
        Assert.Equal(2, blame.Hunks.Count);

        this.CheckHunk(blame, 0, 1, 1, false, "836bc00b", "file.txt");
        var hunk = blame.GetHunkByLine(1);
        Assert.NotNull(hunk);
        Assert.Equal("lhchavez", hunk.FinalSignature!.Value.Name);

        this.CheckHunk(blame, 1, 2, 1, false, "00000000", "file.txt");
        hunk = blame.GetHunkByLine(2);
        Assert.NotNull(hunk);
        Assert.Null(hunk.FinalSignature);
    }

    // The buffer blame's hunks without a commit are copied as they are
    [Fact]
    public void ReblameBufferResult()
    {
        var buffer = "abc\ndef\n"u8.ToArray();

        var bufferBlame = this.fileBlame.BlameBuffer(buffer);
        var reblame = bufferBlame.BlameBuffer(buffer);

        Assert.NotNull(reblame);
    }
}
