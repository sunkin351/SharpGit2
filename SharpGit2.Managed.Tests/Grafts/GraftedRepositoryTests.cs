namespace SharpGit2.Managed.Tests.Grafts;

/// <summary>
/// Tests of the grafted repository (the grafted.git fixture). Besides the revwalk test, the grafted
/// history is also checked as reachability through <see cref="GitCommit.Parents"/>.
/// </summary>
public class GraftedRepositoryTests : SharpGit2RepositoryTestBase
{
    public GraftedRepositoryTests()
    {
        this.InitSandbox(nameof(GraftedRepositoryTests), null, "grafted.git");
    }

    internal static HashSet<string> Reachable(GitRepository repository, in GitObjectID tip)
    {
        var seen = new HashSet<string>();
        var pending = new Stack<GitObjectID>();
        pending.Push(tip);

        while (pending.TryPop(out var id))
        {
            if (!seen.Add(id.ToString()))
            {
                continue;
            }

            foreach (var parent in repository.Objects.LookupCommit(in id).Parents)
            {
                pending.Push(parent);
            }
        }

        return seen;
    }

    private GitCommit Lookup(string id)
    {
        var oid = GitObjectID.Parse(id, GitObjectIDType.SHA1);
        return this.Repository!.Objects.LookupCommit(in oid);
    }

    private HashSet<string> ReachableFrom(string referenceName)
    {
        var reference = this.Repository!.References.LookupResolved(referenceName, 10);
        Assert.NotNull(reference);

        return Reachable(this.Repository, in reference.DirectTarget);
    }

    [Fact(DisplayName = "Grafts: grafted commits report their grafted parents")]
    public void GraftedObjects()
    {
        Assert.Equal(["2f3053cbff8a4ca2f0666de364ddb734a28a31a9"],
            this.Lookup("f503807ffa920e407a600cfaee96b7152259acc7").Parents.Select(static p => p.ToString()));

        Assert.Single(this.Lookup("0512adebd3782157f0d5c9b22b043f87b4aaff9e").Parents);

        Assert.Equal(
            [
                "e414f42f4e6bc6934563a2349a8600f0ab68618e",
                "8a00e91619098618be97c0d2ceabb05a2c58edd9",
                "1c18e80a276611bb9b146590616bbc5aebdf2945",
                "2f3053cbff8a4ca2f0666de364ddb734a28a31a9",
            ],
            this.Lookup("66cc22a015f6ca75b34c82d28f78ba663876bade").Parents.Select(static p => p.ToString()));
    }

    [Fact(DisplayName = "Grafts: a revision walk follows the grafts")]
    public void GraftedRevWalk()
    {
        // The revwalk over the grafted history, from refs/heads/branch
        var walk = new GitRevWalk(this.Repository!);
        walk.PushReference("refs/heads/branch");

        Assert.True(walk.Next(out var oid0));
        Assert.Equal("8a00e91619098618be97c0d2ceabb05a2c58edd9", oid0.ToString());
        Assert.True(walk.Next(out var oid1));
        Assert.Equal("f503807ffa920e407a600cfaee96b7152259acc7", oid1.ToString());
        Assert.True(walk.Next(out var oid2));
        Assert.Equal("2f3053cbff8a4ca2f0666de364ddb734a28a31a9", oid2.ToString());

        Assert.False(walk.Next(out _));

        Assert.Single(this.Repository!.Objects.LookupCommit(in oid0).Parents);
    }

    [Fact(DisplayName = "Grafts: history reachable from a branch follows the grafts")]
    public void GraftedHistory()
    {
        Assert.Equal(
            [
                "8a00e91619098618be97c0d2ceabb05a2c58edd9",
                "f503807ffa920e407a600cfaee96b7152259acc7",
                "2f3053cbff8a4ca2f0666de364ddb734a28a31a9",
            ],
            this.ReachableFrom("refs/heads/branch"));

        Assert.Single(this.Lookup("8a00e91619098618be97c0d2ceabb05a2c58edd9").Parents);
    }

    [Fact(DisplayName = "Grafts: history reachable through a grafted merge")]
    public void GraftedMergeHistory()
    {
        Assert.Equal(
            [
                "66cc22a015f6ca75b34c82d28f78ba663876bade",
                "e414f42f4e6bc6934563a2349a8600f0ab68618e",
                "8a00e91619098618be97c0d2ceabb05a2c58edd9",
                "1c18e80a276611bb9b146590616bbc5aebdf2945",
                "d7224d49d6d5aff6ade596ed74f4bcd4f77b29e2",
                "0512adebd3782157f0d5c9b22b043f87b4aaff9e",
                "f503807ffa920e407a600cfaee96b7152259acc7",
                "2f3053cbff8a4ca2f0666de364ddb734a28a31a9",
            ],
            this.ReachableFrom("refs/heads/bottom"));
    }

    [Fact(DisplayName = "Grafts: prefix lookups apply grafts too")]
    public void PrefixLookupAppliesGrafts()
    {
        var oid = GitObjectID.Parse("66cc22a015f6ca75b34c82d28f78ba663876bade", GitObjectIDType.SHA1);

        var commit = this.Repository!.Objects.LookupCommitPrefix(in oid, 10);

        Assert.Equal(4, commit.Parents.Length);
    }
}
