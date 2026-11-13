namespace SharpGit2.Managed.Tests;

/// <summary>
/// Tests of the graph queries: descendant-of, reachable-from-any and ahead/behind.
/// </summary>
public class GraphTests : SharpGit2RepositoryTestBase
{
    private static GitObjectID Oid(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    [Fact]
    public void DescendantOf_ReturnsCorrectResult()
    {
        this.InitSandbox(nameof(GraphTests), null, "testrepo.git");
        var repo = this.Repository;

        var commit = repo.Objects.LookupCommit(Oid("be3563ae3f795b2b4353bcce3a527ad0a4f7f644"));

        Assert.False(repo.IsDescendantOf(commit.Oid, commit.Oid));

        var other = commit.NthGenerationAncestor(1);

        Assert.True(repo.IsDescendantOf(commit.Oid, other.Oid));
        Assert.False(repo.IsDescendantOf(other.Oid, commit.Oid));

        other = commit.NthGenerationAncestor(3);

        Assert.True(repo.IsDescendantOf(commit.Oid, other.Oid));
        Assert.False(repo.IsDescendantOf(other.Oid, commit.Oid));
    }

    [Fact]
    public void DescendantOf_NoPath()
    {
        this.InitSandbox(nameof(GraphTests), null, "testrepo.git");

        Assert.False(this.Repository.IsDescendantOf(Oid("be3563ae3f795b2b4353bcce3a527ad0a4f7f644"), Oid("e90810b8df3e80c413d903f631643c716887138d")));
    }

    private GitObjectID Rev(string spec) => GitRevParse.RevParseSingle(this.Repository!, spec).Oid;

    [Fact]
    public void ReachableFromAny_ReturnsCorrectResult()
    {
        this.InitSandbox(nameof(GraphTests), null, "merge-recursive");

        var branchA1 = this.Rev("branchA-1");
        var branchA2 = this.Rev("branchA-2");
        var branchB1 = this.Rev("branchB-1");
        var branchB2 = this.Rev("branchB-2");
        var branchC1 = this.Rev("branchC-1");
        var branchC2 = this.Rev("branchC-2");
        var branchH1 = this.Rev("branchH-1");
        var branchH2 = this.Rev("branchH-2");

        Assert.False(this.Repository!.IsReachableFromAny(in branchH1, [branchA1]));
        Assert.False(this.Repository!.IsReachableFromAny(in branchH1, [branchA2]));

        GitObjectID[] descendants = [branchA1, branchA2, branchB1, branchB2, branchC1, branchC2, branchH2];

        Assert.False(this.Repository!.IsReachableFromAny(in branchH2, descendants.AsSpan(0, 6)));
        Assert.True(this.Repository!.IsReachableFromAny(in branchH2, descendants));
    }

    [Fact]
    public void ReachableFromAny_Exhaustive()
    {
        this.InitSandbox(nameof(GraphTests), null, "merge-recursive");
        var repo = this.Repository;

        // Checks every commit of the database; every commit of this fixture is reachable from a reference
        var commits = new SortedSet<GitObjectID>();
        var pending = new Stack<GitObjectID>(repo.References.EnumerateReferenceNames()
            .Select(name => repo.References.NameToId(name))
            .Where(id => repo.Objects.TryLookup(in id, out var obj) && obj is GitCommit));

        while (pending.TryPop(out var id))
        {
            if (commits.Add(id))
            {
                foreach (var parent in repo.Objects.LookupCommit(in id).Parents)
                {
                    pending.Push(parent);
                }
            }
        }

        var list = commits.ToList();
        int count = list.Count;
        var index = list.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);

        // reachable[parent, child]: parent is reachable from child. Each commit counts as reaching itself.
        var reachable = new bool[count, count];

        for (int child = 0; child < count; ++child)
        {
            reachable[child, child] = true;

            foreach (var parent in repo.Objects.LookupCommit(list[child]).Parents)
            {
                reachable[index[parent], child] = true;
            }
        }

        // Floyd-Warshall
        for (int k = 0; k < count; ++k)
        {
            for (int i = 0; i < count; ++i)
            {
                if (!reachable[i, k])
                {
                    continue;
                }

                for (int j = 0; j < count; ++j)
                {
                    if (reachable[k, j])
                    {
                        reachable[i, j] = true;
                    }
                }
            }
        }

        // Try 1000 subsets of 1 through 9 entries each
        var random = new Random(0x223ddc4b);
        var descendants = new GitObjectID[10];

        for (int n = 1; n < 10; ++n)
        {
            for (int iteration = 0; iteration < 1000; ++iteration)
            {
                int parent = random.Next(count);
                bool expected = false;

                for (int d = 0; d < n; ++d)
                {
                    int child = random.Next(count);
                    expected |= reachable[parent, child];
                    descendants[d] = list[child];
                }

                bool actual = repo.IsReachableFromAny(list[parent], descendants.AsSpan(0, n));

                Assert.True(expected == actual,
                    $"IsReachableFromAny({list[parent]}, {{{string.Join(" ", descendants.Take(n))}}}) was {actual}, expected {expected}");
            }
        }
    }

    [Fact]
    public void AheadBehind_ReturnsCorrectResult()
    {
        this.InitSandbox(nameof(GraphTests), null, "testrepo.git");
        var repo = this.Repository;

        var commit = repo.Objects.LookupCommit(Oid("be3563ae3f795b2b4353bcce3a527ad0a4f7f644"));

        repo.GetAheadBehind(Oid("e90810b8df3e80c413d903f631643c716887138d"), Oid("be3563ae3f795b2b4353bcce3a527ad0a4f7f644"),
            out int ahead, out int behind);
        Assert.Equal(2, ahead);
        Assert.Equal(6, behind);

        repo.GetAheadBehind(commit.Oid, commit.Oid, out ahead, out behind);
        Assert.Equal(ahead, behind);

        var other = commit.NthGenerationAncestor(1);

        repo.GetAheadBehind(commit.Oid, other.Oid, out ahead, out behind);
        Assert.Equal(ahead, behind + 2);
        repo.GetAheadBehind(other.Oid, commit.Oid, out ahead, out behind);
        Assert.Equal(ahead + 2, behind);

        other = commit.NthGenerationAncestor(3);

        repo.GetAheadBehind(commit.Oid, other.Oid, out ahead, out behind);
        Assert.Equal(ahead, behind + 4);
        repo.GetAheadBehind(other.Oid, commit.Oid, out ahead, out behind);
        Assert.Equal(ahead + 4, behind);
    }
}
