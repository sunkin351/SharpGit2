namespace SharpGit2.Managed.Tests.Grafts;

/// <summary>
/// Shallow repositories, whose history is cut off by the <c>shallow</c> file.
/// </summary>
public class ShallowRepositoryTests : SharpGit2RepositoryTestBase
{
    private const string ShallowOid = "be3563ae3f795b2b4353bcce3a527ad0a4f7f644";
    private const string HeadOid = "a65fedf39aefe402d3bb6e24df4d4f5fe4547750";

    private static GitObjectID Oid(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    private string ShallowFile => Path.Combine(this.SandboxPath, "shallow");

    [Fact(DisplayName = "Shallow: a repository without a shallow file is not shallow")]
    public void NoShallowFile()
    {
        this.InitSandbox(nameof(ShallowRepositoryTests), null, "testrepo.git");

        Assert.False(this.Repository.IsShallow());
        Assert.Empty(this.Repository.GetShallowRoots());
    }

    [Fact(DisplayName = "Shallow: an empty shallow file does not make a repository shallow")]
    public void EmptyShallowFile()
    {
        this.InitSandbox(nameof(ShallowRepositoryTests), null, "testrepo.git");
        File.WriteAllText(this.ShallowFile, "");

        Assert.False(this.Repository.IsShallow());
    }

    [Fact(DisplayName = "Shallow: the shallow.git fixture is shallow")]
    public void ShallowRepo()
    {
        this.InitSandbox(nameof(ShallowRepositoryTests), null, "shallow.git");

        Assert.True(this.Repository.IsShallow());
    }

    [Fact(DisplayName = "Shallow: the shallow file is loaded as grafts")]
    public void ShallowOids()
    {
        this.InitSandbox(nameof(ShallowRepositoryTests), null, "shallow.git");

        var grafts = this.Repository.shallowGrafts;
        Assert.NotNull(grafts);
        Assert.Equal(1, grafts.Count);
        Assert.True(grafts.TryGetParents(Oid(ShallowOid), out _));
        Assert.Equal([ShallowOid], this.Repository.GetShallowRoots().Select(static id => id.ToString()));
    }

    [Fact(DisplayName = "Shallow: refreshing picks up changes to the shallow file")]
    public void CacheClearing()
    {
        this.InitSandbox(nameof(ShallowRepositoryTests), null, "shallow.git");

        var grafts = this.Repository.shallowGrafts!;
        Assert.Equal(1, grafts.Count);

        File.WriteAllText(this.ShallowFile, ShallowOid + "\n" + new string('0', 40) + "\n");

        Assert.True(grafts.Refresh());
        Assert.Equal(2, grafts.Count);
        Assert.True(grafts.TryGetParents(Oid(ShallowOid), out _));
        Assert.True(grafts.TryGetParents(Oid(new string('0', 40)), out _));

        File.Delete(this.ShallowFile);

        Assert.True(grafts.Refresh());
        Assert.Equal(0, grafts.Count);
    }

    [Fact(DisplayName = "Shallow: a shallow file that reappears with its old contents is loaded again")]
    public void ReappearingFileIsReloaded()
    {
        this.InitSandbox(nameof(ShallowRepositoryTests), null, "shallow.git");

        var grafts = this.Repository.shallowGrafts!;
        string original = File.ReadAllText(this.ShallowFile);

        File.Delete(this.ShallowFile);
        grafts.Refresh();
        Assert.Equal(0, grafts.Count);

        File.WriteAllText(this.ShallowFile, original);
        Assert.True(grafts.Refresh());
        Assert.Equal(1, grafts.Count);
    }

    [Theory(DisplayName = "Shallow: a malformed shallow file fails to load and leaves no grafts")]
    [InlineData("lolno")]
    [InlineData("lolno\n")]
    public void ErrorsOnBorked(string contents)
    {
        this.InitSandbox(nameof(ShallowRepositoryTests), null, "shallow.git");

        File.WriteAllText(this.ShallowFile, contents);

        var grafts = this.Repository.shallowGrafts!;
        Assert.Throws<InvalidDataException>(() => grafts.Refresh());
        Assert.Equal(0, grafts.Count);
    }

    [Fact(DisplayName = "Shallow: history stops at the shallow boundary")]
    public void HistoryStopsAtBoundary()
    {
        this.InitSandbox(nameof(ShallowRepositoryTests), null, "shallow.git");

        var head = this.Repository.References.LookupResolved("HEAD", 10);
        Assert.NotNull(head);

        Assert.Equal([HeadOid, ShallowOid], GraftedRepositoryTests.Reachable(this.Repository, in head.DirectTarget));
    }

    [Fact(DisplayName = "Shallow: a revision walk stops at the shallow boundary")]
    public void RevWalkBehavior()
    {
        // The revwalk behavior of a shallow repository
        this.InitSandbox(nameof(ShallowRepositoryTests), null, "shallow.git");

        var walk = new GitRevWalk(this.Repository);
        walk.PushHead();

        Assert.True(walk.Next(out var oid1));
        Assert.True(walk.Next(out var oid2));
        Assert.False(walk.Next(out _));

        Assert.Equal(HeadOid, oid1.ToString());
        Assert.Equal(ShallowOid, oid2.ToString());
    }

    [Fact(DisplayName = "Shallow: a shallow boundary commit has no parents")]
    public void GraftedObject()
    {
        this.InitSandbox(nameof(ShallowRepositoryTests), null, "shallow.git");

        Assert.Empty(this.Repository.Objects.LookupCommit(Oid(ShallowOid)).Parents);
    }

    [Fact(DisplayName = "Shallow: writing shallow roots updates the file, the grafts and already-cached commits")]
    public void WriteShallowRoots()
    {
        this.InitSandbox(nameof(ShallowRepositoryTests), null, "testrepo.git");
        var repo = this.Repository;

        // Cache the commit with its real parents first.
        var original = repo.Objects.LookupCommit(Oid(HeadOid)).Parents;
        Assert.NotEmpty(original);

        repo.WriteShallowRoots([Oid(HeadOid)]);

        Assert.True(repo.IsShallow());
        Assert.Equal(HeadOid + "\n", File.ReadAllText(this.ShallowFile));
        Assert.Equal([HeadOid], repo.GetShallowRoots().Select(static id => id.ToString()));
        Assert.Empty(repo.Objects.LookupCommit(Oid(HeadOid)).Parents);

        repo.WriteShallowRoots([]);

        Assert.False(repo.IsShallow());
        Assert.False(File.Exists(this.ShallowFile));
        Assert.Empty(repo.GetShallowRoots());
        Assert.Equal(original, repo.Objects.LookupCommit(Oid(HeadOid)).Parents);
    }

    [Fact(DisplayName = "Shallow: commits are read correctly while the grafts are refreshed concurrently")]
    public void ConcurrentRefreshAndLookup()
    {
        this.InitSandbox(nameof(ShallowRepositoryTests), null, "shallow.git");
        var repo = this.Repository;
        var grafts = repo.shallowGrafts!;
        string contents = File.ReadAllText(this.ShallowFile);
        var shallowId = Oid(ShallowOid);

        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        // Two different files that both make `shallowId` a boundary, so every refresh actually reparses.
        string[] variants = [contents, contents + new string('0', 40) + "\n"];
        string temporary = this.ShallowFile + ".tmp";

        var writer = Task.Run(() =>
        {
            for (int i = 0; !cancel.IsCancellationRequested; ++i)
            {
                // Replace the file atomically, as git does (lockfile + rename).
                File.WriteAllText(temporary, variants[i % 2]);
                File.Move(temporary, this.ShallowFile, overwrite: true);
                grafts.Refresh();
            }
        });

        while (!cancel.IsCancellationRequested)
        {
            Assert.True(grafts.TryGetParents(in shallowId, out var parents));
            Assert.Empty(parents);
        }

        writer.Wait();
    }
}
