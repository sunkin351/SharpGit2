using SharpGit2.Managed.Tests.RefTable;

namespace SharpGit2.Managed.Tests.RevWalk;

/// <summary>
/// <see cref="GitRevWalk.PushRange"/> with symmetric differences ("a...b"), compared with <c>git rev-list a...b</c>.
/// </summary>
public sealed class SymmetricRangeTests(PathspecTests.SimplificationRepository simplificationRepository)
    : SharpGit2RepositoryTestBase, IClassFixture<PathspecTests.SimplificationRepository>
{
    public static TheoryData<string, string> Cases()
    {
        string[] ranges =
        [
            // Diverged branches, one or several commits on each side
            "side1...side2", "side3...side5", "side6...side7", "side5...side4",
            // One side is an ancestor of the other: the same as "a..b" (or "b..a")
            "base...HEAD", "HEAD...base", "merge-side2...side2",
            // Empty sides mean HEAD
            "...side3", "side3...",
            // The same commit on both sides: nothing
            "side4...side4",
            // An annotated tag is peeled
            "annotated...side1",
            // No common ancestor: everything reachable from either side
            "orphan...side1", "HEAD...orphan",
        ];

        string[] sorts = ["none", "time", "date-order", "reverse"];

        var data = new TheoryData<string, string>();

        foreach (string range in ranges)
        {
            foreach (string sort in sorts)
            {
                data.Add(range, sort);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void MatchesGit(string range, string sort)
    {
        string directory = simplificationRepository.Path;
        var gitArgs = new List<string> { "rev-list", range };
        var sortType = GitRevWalk.SortType.None;

        switch (sort)
        {
            case "time":
                sortType = GitRevWalk.SortType.Time;
                break;
            case "date-order":
                sortType = GitRevWalk.SortType.Time | GitRevWalk.SortType.Topological;
                gitArgs.Add("--date-order");
                break;
            case "reverse":
                sortType = GitRevWalk.SortType.Time | GitRevWalk.SortType.Reverse;
                gitArgs.Add("--reverse");
                break;
        }

        // "--" so that git takes "side3..." as a revision
        gitArgs.Add("--");

        var (exitCode, output, error) = ReftableTestHelpers.RunGit(directory, [.. gitArgs]);
        Assert.True(exitCode == 0, error);
        var expected = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        using var repo = GitRepository.Open(directory);
        var walk = new GitRevWalk(repo);
        walk.Sorting(sortType);
        walk.PushRange(range);

        var result = new List<string>();
        while (walk.Next(out var id))
        {
            result.Add(id.ToString());
        }

        if (sortType == GitRevWalk.SortType.None)
        {
            // Unspecified order: without a merge base nothing is hidden, the walk isn't limited and the unsorted
            // walk returns the pushed commits in its own order, not git's date order
            Assert.Equal(expected.Order(StringComparer.Ordinal), result.Order(StringComparer.Ordinal));
            return;
        }

        Assert.Equal(expected, result);
    }

    [Fact]
    public void WithPathspecTheMergeBasesAreRelevantParents()
    {
        string directory = simplificationRepository.Path;
        var (exitCode, output, error) = ReftableTestHelpers.RunGit(
            directory, "rev-list", "side1...merge-side2", "--", "a.txt", "src");
        Assert.True(exitCode == 0, error);

        using var repo = GitRepository.Open(directory);
        var walk = new GitRevWalk(repo);
        walk.Sorting(GitRevWalk.SortType.Time);
        walk.SetPathspec(new GitPathspec("a.txt", "src"));
        walk.PushRange("side1...merge-side2");

        var result = new List<string>();
        while (walk.Next(out var id))
        {
            result.Add(id.ToString());
        }

        Assert.Equal(output.Split('\n', StringSplitOptions.RemoveEmptyEntries), result);
    }

    [Fact]
    public void NonCommittishEndThrows()
    {
        using var repo = GitRepository.Open(simplificationRepository.Path);
        var walk = new GitRevWalk(repo);

        Assert.Throws<GitInvalidObjectException>(() => walk.PushRange("base^{tree}...HEAD"));
    }
}
