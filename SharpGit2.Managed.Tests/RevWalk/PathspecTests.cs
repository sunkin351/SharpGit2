using SharpGit2.Managed.Tests.RefTable;

namespace SharpGit2.Managed.Tests.RevWalk;

/// <summary>
/// Pathspec tests of a walk, plus comparisons with <c>git rev-list -- &lt;paths&gt;</c>:
/// the walk follows git's default history simplification, not a plain filter of the commits.
/// </summary>
public sealed class PathspecTests(PathspecTests.SimplificationRepository simplificationRepository)
    : SharpGit2RepositoryTestBase, IClassFixture<PathspecTests.SimplificationRepository>
{
    [Fact]
    public void ExactFile()
    {
        // $ git log -- README
        string[] expected =
        [
            "4a202b346bb0fb0db7eff3cffeb3c70babbd2045",
            "8496071c1b46c854b31185ea97743be6a8774479",
        ];

        this.InitSandbox(nameof(PathspecTests), null, "testrepo.git");

        Assert.Equal(expected, WalkHead(this.Repository!, new GitPathspec("README")));
    }

    [Fact]
    public void Wildcard()
    {
        // $ git log -- *.txt
        string[] expected =
        [
            "a65fedf39aefe402d3bb6e24df4d4f5fe4547750",
            "be3563ae3f795b2b4353bcce3a527ad0a4f7f644",
            "c47800c7266a2be04c571c04d5a6614691ea99bd",
            "9fd738e8f7967c078dceed8190330fc8648ee56a",
            "5b5b025afb0b4c913b4c338a42934a3863bf3644",
        ];

        this.InitSandbox(nameof(PathspecTests), null, "testrepo.git");

        Assert.Equal(expected, WalkHead(this.Repository!, new GitPathspec("*.txt")));
    }

    [Fact]
    public void ClearingThePathspecWalksEverything()
    {
        this.InitSandbox(nameof(PathspecTests), null, "testrepo.git");

        var walk = new GitRevWalk(this.Repository!);
        walk.SetPathspec(new GitPathspec("README"));
        walk.SetPathspec(null);
        walk.PushHead();

        int count = 0;
        while (walk.Next(out _))
        {
            count++;
        }

        Assert.Equal(GitRevList(this.Repository!.RepositoryPath!, "HEAD").Count, count);
    }

    [Fact]
    public void PathspecSurvivesReset()
    {
        this.InitSandbox(nameof(PathspecTests), null, "testrepo.git");

        var walk = new GitRevWalk(this.Repository!);
        walk.SetPathspec(new GitPathspec("README"));
        walk.PushHead();
        walk.Reset();
        walk.PushHead();

        var result = new List<string>();
        while (walk.Next(out var id))
        {
            result.Add(id.ToString());
        }

        // A reset keeps the pathspec, so the walk must stay limited by it
        Assert.Equal(GitRevList(this.Repository!.RepositoryPath!, "HEAD", "--", "README"), result);

        // The walk ending resets it too; a new walk is still filtered and the simplified parents are cleared
        walk.PushHead();
        result.Clear();
        while (walk.Next(out var id))
        {
            result.Add(id.ToString());
        }

        Assert.Equal(GitRevList(this.Repository!.RepositoryPath!, "HEAD", "--", "README"), result);
    }

    public static TheoryData<string, string, string> SimplificationCases()
    {
        string[] pathspecs =
        [
            "a.txt", "b.txt", "src", "src/x.c", "src/z.c", "src/y.h", "*.txt", "src/*.c", "*.h", "doc", "doc/",
            "doc/readme", "missing", "a.txt b.txt", "src/x.c doc",
        ];

        string[] revs = ["HEAD", "side3..HEAD", "HEAD ^side1", "side5"];
        string[] sorts = ["none", "time", "date-order", "reverse", "first-parent"];

        var data = new TheoryData<string, string, string>();

        foreach (string pathspec in pathspecs)
        {
            foreach (string rev in revs)
            {
                foreach (string sort in sorts)
                {
                    data.Add(pathspec, rev, sort);
                }
            }
        }

        return data;
    }

    /// <summary>
    /// Compares the walk with <c>git rev-list</c> on a history with the merges where git's simplification matters:
    /// a side branch whose change was reverted, a cherry-picked fix, <c>-s ours</c>, a merge that only takes the
    /// second parent's change, an evil merge, an octopus, mode changes, deletions and renames.
    /// </summary>
    [Theory]
    [MemberData(nameof(SimplificationCases))]
    public void MatchesGit(string pathspec, string revisions, string sort)
    {
        string directory = simplificationRepository.Path;
        string[] paths = pathspec.Split(' ');
        string[] revs = revisions.Split(' ');

        var gitArgs = new List<string>(revs);
        var sortType = GitRevWalk.SortType.None;
        bool firstParent = false;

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
            case "first-parent":
                sortType = GitRevWalk.SortType.Time;
                firstParent = true;
                gitArgs.Add("--first-parent");
                break;
        }

        gitArgs.Add("--");
        gitArgs.AddRange(paths);

        var expected = GitRevList(directory, [.. gitArgs]);

        using var repo = GitRepository.Open(directory);
        var walk = new GitRevWalk(repo);
        walk.Sorting(sortType);
        walk.SetPathspec(new GitPathspec(paths));

        if (firstParent)
        {
            walk.SimplifyFirstParent();
        }

        foreach (string rev in revs)
        {
            if (rev.Contains(".."))
            {
                walk.PushRange(rev);
            }
            else if (rev.StartsWith('^'))
            {
                walk.Hide(repo.RevParseSingle(rev[1..])!.Oid);
            }
            else
            {
                walk.Push(repo.RevParseSingle(rev)!.Oid);
            }
        }

        var result = new List<string>();
        while (walk.Next(out var id))
        {
            result.Add(id.ToString());
        }

        Assert.Equal(expected, result);
    }

    [Fact]
    public void SideBranchRevertedChangeIsSimplifiedAway()
    {
        using var repo = GitRepository.Open(simplificationRepository.Path);
        var walk = new GitRevWalk(repo);
        walk.SetPathspec(new GitPathspec("a.txt"));
        walk.Push(repo.RevParseSingle("merge-side1")!.Oid);

        var result = new List<string>();
        while (walk.Next(out var id))
        {
            result.Add(id.ToString());
        }

        // Side1's change and its revert must both be left out
        Assert.Equal([repo.RevParseSingle("base")!.Oid.ToString()], result);
    }

    private static List<string> WalkHead(GitRepository repository, GitPathspec pathspec)
    {
        var walk = new GitRevWalk(repository);
        walk.SetPathspec(pathspec);
        walk.PushHead();

        var result = new List<string>();
        while (walk.Next(out var id))
        {
            result.Add(id.ToString());
        }

        return result;
    }

    private static List<string> GitRevList(string directory, params string[] arguments)
    {
        var (exitCode, output, error) = ReftableTestHelpers.RunGit(directory, ["rev-list", .. arguments]);
        Assert.True(exitCode == 0, error);

        return [.. output.Split('\n', StringSplitOptions.RemoveEmptyEntries)];
    }

    /// <summary>
    /// The history for <see cref="MatchesGit"/>, built once with the git CLI (each commit one second after the last).
    /// </summary>
    public sealed class SimplificationRepository : IDisposable
    {
        public SimplificationRepository()
        {
            this.Path = System.IO.Path.Combine(
                TemporaryDirectory, $"{nameof(PathspecTests)}__simplification_{Random.Shared.GetHexString(6, true)}");
            Directory.CreateDirectory(this.Path);
            BuildSimplificationRepository(this.Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(this.Path, true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static void BuildSimplificationRepository(string directory)
    {
        long time = 1_700_000_000;

        void Git(params string[] arguments)
        {
            var environment = new Dictionary<string, string>
            {
                ["GIT_AUTHOR_DATE"] = $"@{time} +0000",
                ["GIT_COMMITTER_DATE"] = $"@{time} +0000",
            };

            var (exitCode, _, error) = ReftableTestHelpers.RunGitWithEnvironment(directory, environment, arguments);
            Assert.True(exitCode == 0, $"git {string.Join(' ', arguments)}: {error}");
        }

        void Write(string path, string content)
        {
            string fullPath = Path.Combine(directory, path);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, content + "\n");
        }

        void Commit(string message, string? tag = null)
        {
            time++;
            Git("add", "-A");
            Git("commit", "-q", "-m", message);

            if (tag != null)
            {
                Git("tag", tag);
            }
        }

        void Merge(string message, string tag, params string[] arguments)
        {
            time++;
            Git(["merge", "-q", "--no-ff", "-m", message, .. arguments]);
            Git("tag", tag);
        }

        Git("init", "-q", "-b", "main", ".");

        Write("a.txt", "a");
        Write("b.txt", "b");
        Write("src/x.c", "x");
        Write("src/y.h", "y");
        Write("doc/readme", "readme");
        Commit("base", "base");

        // Change and revert on a side branch: the merge has main's a.txt
        Git("switch", "-q", "-c", "side1");
        Write("a.txt", "a changed");
        Commit("side1 change a");
        Write("a.txt", "a");
        Commit("side1 revert a");
        Git("switch", "-q", "main");
        Write("b.txt", "b main");
        Commit("main change b");
        Merge("merge side1", "merge-side1", "side1");

        // The same fix on both branches
        Git("switch", "-q", "-c", "side2");
        Write("src/x.c", "x fixed");
        Commit("side2 fix x");
        Git("switch", "-q", "main");
        Write("src/x.c", "x fixed");
        Commit("main fix x (cherry-pick)");
        Write("docs/new.md", "new");
        Commit("main add docs");
        Merge("merge side2", "merge-side2", "side2");

        // The side branch's change is thrown away by -s ours
        Git("switch", "-q", "-c", "side3");
        Write("b.txt", "b side3");
        Commit("side3 change b");
        Git("switch", "-q", "main");
        Write("doc/readme", "readme main");
        Commit("main change readme");
        Merge("merge side3 (ours)", "merge-side3", "-s", "ours", "side3");

        // The merge only brings the second parent's change (git follows that parent)
        Git("switch", "-q", "-c", "side4");
        Write("src/z.c", "z");
        Commit("side4 add z");
        Git("switch", "-q", "main");
        time++;
        Git("update-index", "--chmod=+x", "src/y.h");
        Git("commit", "-q", "-m", "main chmod y");
        Merge("merge side4", "merge-side4", "side4");

        // An evil merge, different from both parents
        Git("switch", "-q", "-c", "side5");
        Write("a.txt", "a side5");
        Commit("side5 change a");
        Git("switch", "-q", "main");
        Write("a.txt", "a main");
        Commit("main change a");
        time++;
        Git("merge", "-q", "--no-ff", "--no-commit", "-s", "ours", "side5");
        Write("a.txt", "a evil");
        Git("add", "a.txt");
        Git("commit", "-q", "-m", "evil merge side5");
        Git("tag", "merge-side5");

        // An octopus
        Git("switch", "-q", "-c", "side6");
        Write("src/x.c", "x side6");
        Commit("side6 change x");
        Git("switch", "-q", "main");
        Git("switch", "-q", "-c", "side7");
        Write("doc/readme", "readme side7");
        Commit("side7 change readme");
        Git("switch", "-q", "main");
        Write("b.txt", "b octopus");
        Commit("main change b again");
        Merge("octopus", "octopus", "side6", "side7");

        // Deletion and rename
        File.Delete(Path.Combine(directory, "src/y.h"));
        Commit("delete y");
        File.Move(Path.Combine(directory, "doc/readme"), Path.Combine(directory, "doc/README.md"));
        Commit("rename readme");

        // For SymmetricRangeTests: an annotated tag, and a root commit unrelated to the rest of the history
        time++;
        Git("tag", "-a", "-m", "annotated", "annotated", "side2");
        var (exitCode, orphan, error) = ReftableTestHelpers.RunGitWithEnvironment(
            directory,
            new Dictionary<string, string>
            {
                ["GIT_AUTHOR_DATE"] = $"@{time} +0000",
                ["GIT_COMMITTER_DATE"] = $"@{time} +0000",
            },
            "commit-tree", "base^{tree}", "-m", "orphan");
        Assert.True(exitCode == 0, error);
        Git("tag", "orphan", orphan.Trim());
    }
}
