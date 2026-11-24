namespace SharpGit2.Managed.Tests.RevWalk;

/// <summary>
/// Revision walk tests on the testrepo.git fixture.
/// </summary>
public class BasicTests : SharpGit2RepositoryTestBase
{
    // The branch history of testrepo.git, as git log --graph shows it:
    // *   a4a7dce [0] Merge branch 'master' into br2
    // |\
    // | * 9fd738e [1] a fourth commit
    // | * 4a202b3 [2] a third commit
    // * | c47800c [3] branch commit one
    // |/
    // * 5b5b025 [5] another commit
    // * 8496071 [4] testing
    private const string CommitHead = "a4a7dce85cf63874e984719f4fdd239f5145052f";

    private static readonly string[] CommitIds =
    [
        "a4a7dce85cf63874e984719f4fdd239f5145052f", // 0
        "9fd738e8f7967c078dceed8190330fc8648ee56a", // 1
        "4a202b346bb0fb0db7eff3cffeb3c70babbd2045", // 2
        "c47800c7266a2be04c571c04d5a6614691ea99bd", // 3
        "8496071c1b46c854b31185ea97743be6a8774479", // 4
        "5b5b025afb0b4c913b4c338a42934a3863bf3644", // 5
    ];

    // Careful: there are two possible topological sorts
    private static readonly int[][] CommitSortingTopo = [[0, 1, 2, 3, 5, 4], [0, 3, 1, 2, 5, 4]];
    private static readonly int[][] CommitSortingTime = [[0, 3, 1, 2, 5, 4]];
    private static readonly int[][] CommitSortingTopoReverse = [[4, 5, 3, 2, 1, 0], [4, 5, 2, 1, 3, 0]];
    private static readonly int[][] CommitSortingTimeReverse = [[4, 5, 2, 1, 3, 0]];

    // Listed unsorted, so either order is valid
    private static readonly int[][] CommitSortingSegment = [[1, 2, -1, -1, -1, -1], [2, 1, -1, -1, -1, -1]];

    private GitRevWalk walk = null!;

    private static GitObjectID Oid(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    private void SetupWalk(string fixture = "testrepo.git")
    {
        this.InitSandbox(nameof(BasicTests), null, fixture);
        this.walk = new GitRevWalk(this.Repository);
    }

    private int CountWalk()
    {
        int i = 0;
        while (this.walk.Next(out _))
        {
            i++;
        }

        return i;
    }

    private void AssertWalkOnly(int[][] possibleResults)
    {
        var result = new int[CommitIds.Length];
        Array.Fill(result, -1);

        int i = 0;
        while (this.walk.Next(out var oid))
        {
            Assert.True(i < result.Length, "The walk returned more commits than expected!");
            result[i++] = Array.IndexOf(CommitIds, oid.ToString());
        }

        Assert.Contains(
            string.Join(",", result),
            possibleResults.Select(possible => string.Join(",", possible)));
    }

    private void AssertWalk(in GitObjectID root, GitRevWalk.SortType flags, int[][] possibleResults)
    {
        this.walk.Sorting(flags);
        this.walk.Push(in root);

        this.AssertWalkOnly(possibleResults);
    }

    [Fact]
    public void SortingModes()
    {
        this.SetupWalk();

        var id = Oid(CommitHead);

        this.AssertWalk(in id, GitRevWalk.SortType.Time, CommitSortingTime);
        this.AssertWalk(in id, GitRevWalk.SortType.Topological, CommitSortingTopo);
        this.AssertWalk(in id, GitRevWalk.SortType.Time | GitRevWalk.SortType.Reverse, CommitSortingTimeReverse);
        this.AssertWalk(in id, GitRevWalk.SortType.Topological | GitRevWalk.SortType.Reverse, CommitSortingTopoReverse);
    }

    [Fact]
    public void GlobHeads()
    {
        this.SetupWalk();

        this.walk.PushGlob("heads");

        // git log --branches --oneline | wc -l => 14
        Assert.Equal(14, this.CountWalk());
    }

    [Fact]
    public void GlobHeadsWithInvalid()
    {
        this.SetupWalk("testrepo");

        // A garbage loose reference file is only meaningful to the files backend
        Assert.SkipUnless(RepositoryHasRefFormat(this.Repository!, "files"), "only the files backend has loose references");

        File.WriteAllText(Path.Combine(this.Repository!.RepositoryPath!, "refs/heads/garbage"), "not-a-ref");

        this.walk.PushGlob("heads");

        // git log --branches --oneline | wc -l => 16
        Assert.Equal(20, this.CountWalk());
    }

    [Fact]
    public void GlobInvalidSymbolicRef()
    {
        this.SetupWalk("testrepo");

        this.Repository!.References.Create("refs/heads/broken-sym-ref", "refs/heads/does-not-exist", true);

        this.walk.PushGlob("heads");

        // git log --branches --oneline | wc -l => 16
        Assert.Equal(20, this.CountWalk());
    }

    [Fact]
    public void PushHead()
    {
        this.SetupWalk();

        this.walk.PushHead();

        // git log HEAD --oneline | wc -l => 7
        Assert.Equal(7, this.CountWalk());
    }

    [Fact]
    public void SortedAfterReset()
    {
        this.SetupWalk();

        var oid = Oid(CommitHead);

        // Push, sort, and test the walk
        this.walk.Push(in oid);
        this.walk.Sorting(GitRevWalk.SortType.Time);

        this.AssertWalkOnly(CommitSortingTime);

        // Reset and push again, then check that every entry is returned
        this.walk.Reset();
        this.walk.Push(in oid);

        Assert.Equal(CommitIds.Length, this.CountWalk());
    }

    [Fact]
    public void PushHeadHideRef()
    {
        this.SetupWalk();

        this.walk.PushHead();
        this.walk.HideReference("refs/heads/packed-test");

        // 4 is the expected output of: git log HEAD --oneline --not refs/heads/packed-test | wc -l
        Assert.Equal(4, this.CountWalk());
    }

    [Fact]
    public void PushHeadHideRefNoBase()
    {
        this.SetupWalk();

        this.walk.PushHead();
        this.walk.HideReference("refs/heads/packed");

        // 7 is the expected output of: git log HEAD --oneline --not refs/heads/packed | wc -l
        Assert.Equal(7, this.CountWalk());
    }

    // Expected: git rev-list HEAD 5b5b02 ^refs/heads/packed-test lists:
    // a65fedf39aefe402d3bb6e24df4d4f5fe4547750
    // be3563ae3f795b2b4353bcce3a527ad0a4f7f644
    // c47800c7266a2be04c571c04d5a6614691ea99bd
    // 9fd738e8f7967c078dceed8190330fc8648ee56a
    [Fact]
    public void MultiplePush1()
    {
        this.SetupWalk();

        this.walk.PushHead();
        this.walk.HideReference("refs/heads/packed-test");

        var oid = Oid("5b5b025afb0b4c913b4c338a42934a3863bf3644");
        this.walk.Push(in oid);

        Assert.Equal(4, this.CountWalk());
    }

    // The two multiple-push tests differ only in the order that refs/heads/packed-test and commit 5b5b02 are pushed.
    // The walk must return the same commits in both.
    [Fact]
    public void MultiplePush2()
    {
        this.SetupWalk();

        var oid = Oid("5b5b025afb0b4c913b4c338a42934a3863bf3644");
        this.walk.Push(in oid);

        this.walk.HideReference("refs/heads/packed-test");

        this.walk.PushHead();

        Assert.Equal(4, this.CountWalk());
    }

    [Fact]
    public void DisallowNonCommit()
    {
        this.SetupWalk();

        var oid = Oid("521d87c1ec3aef9824daf6d96cc0ae3710766d91");

        Assert.Throws<GitInvalidObjectException>(() => this.walk.Push(in oid));
    }

    [Fact]
    public void HideThenPush()
    {
        this.SetupWalk();

        var oid = Oid("5b5b025afb0b4c913b4c338a42934a3863bf3644");

        this.walk.Hide(in oid);
        this.walk.Push(in oid);

        Assert.Equal(0, this.CountWalk());
    }

    [Fact]
    public void TopoCrash()
    {
        this.SetupWalk();

        var oid = Oid("5b5b025afb0b4c913b4c338a42934a3863bf3644");

        this.walk.Sorting(GitRevWalk.SortType.Topological);
        this.walk.Push(in oid);
        this.walk.Hide(in oid);

        this.walk.Next(out _);
    }

    [Fact]
    public void FromNewToOld()
    {
        this.SetupWalk();

        this.walk.Sorting(GitRevWalk.SortType.Time);

        var toOid = Oid("5b5b025afb0b4c913b4c338a42934a3863bf3644");
        var fromOid = Oid("a4a7dce85cf63874e984719f4fdd239f5145052f");

        this.walk.Push(in toOid);
        this.walk.Hide(in fromOid);

        Assert.Equal(0, this.CountWalk());
    }

    [Fact]
    public void PushRange()
    {
        this.SetupWalk();

        this.walk.Reset();
        this.walk.Sorting(GitRevWalk.SortType.None);
        this.walk.PushRange("9fd738e~2..9fd738e");

        this.AssertWalkOnly(CommitSortingSegment);
    }

    // Symmetric differences (A...B) aren't implemented here; the expected result follows git.
    [Fact]
    public void PushRangeMergeBase()
    {
        this.SetupWalk();

        this.walk.Reset();
        this.walk.Sorting(GitRevWalk.SortType.Time);
        this.walk.PushRange("HEAD...HEAD~2");

        // $ git rev-list HEAD...HEAD~2
        string[] expected =
        [
            "a65fedf39aefe402d3bb6e24df4d4f5fe4547750",
            "be3563ae3f795b2b4353bcce3a527ad0a4f7f644",
            "c47800c7266a2be04c571c04d5a6614691ea99bd",
        ];

        var result = new List<string>();
        while (this.walk.Next(out var id))
        {
            result.Add(id.ToString());
        }

        Assert.Equal(expected, result);
    }

    [Fact]
    public void PushRangeNoRange()
    {
        this.SetupWalk();

        this.walk.Reset();
        this.walk.Sorting(GitRevWalk.SortType.None);

        Assert.Throws<GitInvalidRevSpecException>(() => this.walk.PushRange("HEAD"));
    }

    [Fact]
    public void PushMixed()
    {
        this.SetupWalk();

        this.walk.Reset();
        this.walk.Sorting(GitRevWalk.SortType.None);
        this.walk.PushGlob("tags");

        // git rev-list --count --glob=tags #=> 9
        Assert.Equal(9, this.CountWalk());
    }

    [Fact]
    public void PushAll()
    {
        this.SetupWalk();

        this.walk.Reset();
        this.walk.Sorting(GitRevWalk.SortType.None);
        this.walk.PushGlob("*");

        // git rev-list --count --all #=> 15
        Assert.Equal(15, this.CountWalk());
    }

    // Expected: git rev-list br2 master e908
    [Fact]
    public void MimicGitRevList()
    {
        this.SetupWalk();

        this.walk.Sorting(GitRevWalk.SortType.Time);

        this.walk.PushReference("refs/heads/br2");
        this.walk.PushReference("refs/heads/master");

        var oid = Oid("e90810b8df3e80c413d903f631643c716887138d");
        this.walk.Push(in oid);

        string[] expected =
        [
            "a65fedf39aefe402d3bb6e24df4d4f5fe4547750",
            "e90810b8df3e80c413d903f631643c716887138d",
            "6dcf9bf7541ee10456529833502442f385010c3d",
            "a4a7dce85cf63874e984719f4fdd239f5145052f",
            "be3563ae3f795b2b4353bcce3a527ad0a4f7f644",
            "c47800c7266a2be04c571c04d5a6614691ea99bd",
            "9fd738e8f7967c078dceed8190330fc8648ee56a",
            "4a202b346bb0fb0db7eff3cffeb3c70babbd2045",
            "5b5b025afb0b4c913b4c338a42934a3863bf3644",
            "8496071c1b46c854b31185ea97743be6a8774479",
        ];

        foreach (string id in expected)
        {
            Assert.True(this.walk.Next(out oid));
            Assert.Equal(id, oid.ToString());
        }

        Assert.False(this.walk.Next(out _));
    }

    [Fact]
    public void BigTimestamp()
    {
        this.SetupWalk();

        var repo = this.Repository!;
        var headId = repo.References.NameToId(Constants.GitHeadFile);
        var tip = repo.Objects.LookupCommit(in headId);

        // A commit with a timestamp far in the future must still parse in the walk
        var sig = new GitSignature("Joe", "joe@example.com", DateTimeOffset.FromUnixTimeSeconds(2399662595));

        repo.CreateCommitInternal(Constants.GitHeadFile, sig, sig, "some message", null, in tip.TreeId, [tip.ObjectID], true);

        this.walk.PushHead();

        Assert.True(this.CountWalk() > 0);
    }

    // A commit that is older (by timestamp) than the commits shown must still be hidden.
    // Expected: git rev-list 8e73b76..bd75801 gives bd758010071961f28336333bc41e9c64c9a64866
    [Fact]
    public void OldHiddenCommitOne()
    {
        this.SetupWalk();

        var newId = Oid("bd758010071961f28336333bc41e9c64c9a64866");
        this.walk.Push(in newId);

        var oldId = Oid("8e73b769e97678d684b809b163bebdae2911720f");
        this.walk.Hide(in oldId);

        Assert.True(this.walk.Next(out var oid));
        Assert.Equal("bd758010071961f28336333bc41e9c64c9a64866", oid.ToString());

        Assert.False(this.walk.Next(out _));
    }

    // A commit that is older (by timestamp) than the commits shown must still be hidden.
    // Expected: git rev-list bd75801 ^b91e763 gives bd758010071961f28336333bc41e9c64c9a64866
    [Fact]
    public void OldHiddenCommitTwo()
    {
        this.SetupWalk();

        var newId = Oid("bd758010071961f28336333bc41e9c64c9a64866");
        this.walk.Push(in newId);

        var oldId = Oid("b91e763008b10db366442469339f90a2b8400d0a");
        this.walk.Hide(in oldId);

        Assert.True(this.walk.Next(out var oid));
        Assert.Equal("bd758010071961f28336333bc41e9c64c9a64866", oid.ToString());

        Assert.False(this.walk.Next(out _));
    }

    // Hiding older commits first must still hide all parents of a newer commit.
    // Expected: git rev-list D ^B ^A ^E gives 790ba0facf6fd103699a5c40cd19dad277ff49cd
    // and b82cee5004151ae0c4f82b69fb71b87477664b6f
    [Fact]
    public void NewerHiddenCommitHidesOldCommits()
    {
        this.SetupWalk("revwalk.git");

        this.walk.PushReference("refs/heads/D");
        this.walk.HideReference("refs/heads/B");
        this.walk.HideReference("refs/heads/A");
        this.walk.HideReference("refs/heads/E");

        // The ids are checked against the git rev-list output, not just the count.
        var ids = new List<string>();
        while (this.walk.Next(out var oid))
        {
            ids.Add(oid.ToString());
        }

        Assert.Equal(
            ["790ba0facf6fd103699a5c40cd19dad277ff49cd", "b82cee5004151ae0c4f82b69fb71b87477664b6f"],
            ids.Order(StringComparer.Ordinal));
    }

    private static (List<string> Ids, uint HeadGeneration) WalkAll(GitRepository repository)
    {
        var walk = new GitRevWalk(repository);
        walk.Sorting(GitRevWalk.SortType.Topological | GitRevWalk.SortType.Time);
        walk.PushGlob("*");

        var ids = new List<string>();
        while (walk.Next(out var oid))
        {
            ids.Add(oid.ToString());
        }

        var headId = repository.References.NameToId(Constants.GitHeadFile);

        return (ids, walk.CommitLookup(in headId).Generation);
    }

    [Fact]
    public void CommitGraphAndObjectDatabaseAgree()
    {
        // testrepo.git has a commit-graph, so walks read it; without one they read the objects.
        // Both must give the same history.
        this.SetupWalk();

        string graphPath = Path.Combine(this.Repository!.RepositoryPath!, "objects/info/commit-graph");
        Assert.True(File.Exists(graphPath));

        var withGraph = WalkAll(this.Repository);
        Assert.NotEqual(0u, withGraph.HeadGeneration); // generation numbers only come from the commit-graph

        File.Delete(graphPath);
        using var withoutGraphRepo = GitRepository.Open(this.Repository.RepositoryPath);

        var withoutGraph = WalkAll(withoutGraphRepo);
        Assert.Equal(0u, withoutGraph.HeadGeneration);

        Assert.Equal(15, withGraph.Ids.Count);
        Assert.Equal(withGraph.Ids, withoutGraph.Ids);
    }

    [Fact]
    public void NextWithoutPushIsOver()
    {
        // A walk with nothing pushed ends right away
        this.SetupWalk();

        Assert.False(this.walk.Next(out var oid));
        Assert.True(oid.IsZero);
    }

    [Fact]
    public void NegotiationStyleWalkIsNewestFirst()
    {
        // Fetch negotiation pushes every ref by date, unsorted
        this.SetupWalk();

        this.walk.PushGlob("refs/*", false, false, true);

        var times = new List<long>();
        while (this.walk.Next(out var oid))
        {
            times.Add(this.Repository!.Objects.LookupCommit(in oid).Committer.When.ToUnixTimeSeconds());
        }

        Assert.Equal(15, times.Count);
        Assert.Equal(times.OrderDescending(), times);
    }
}
