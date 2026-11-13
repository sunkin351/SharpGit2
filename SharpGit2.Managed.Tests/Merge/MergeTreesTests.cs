using System.Text;

using SharpGit2.Managed.Merge;

using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Merge;

/// <summary>
/// The merge driver tests change the process-wide driver registry, so they don't run in parallel with others.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MergeDriverCollection
{
    public const string Name = "Merge drivers";
}

/// <summary>
/// Tests of <see cref="GitRepository.MergeTrees"/> and the merge drivers.
/// </summary>
[Collection(MergeDriverCollection.Name)]
public class MergeTreesTests : SharpGit2RepositoryTestBase
{
    private const string DriverName = "sharpgit2-test-driver";

    public MergeTreesTests()
    {
        this.InitSandbox(nameof(MergeTreesTests), null, "merge-resolve");
    }

    private sealed class TestDriver(Func<string, GitMergeDriverSource, GitMergeDriverResult> apply) : GitMergeDriver
    {
        public int Initialized;
        public int Shutdowns;
        public readonly List<string> Names = [];

        protected internal override void Initialize() => this.Initialized++;

        protected internal override void Shutdown() => this.Shutdowns++;

        public override GitMergeDriverResult Apply(string driverName, GitMergeDriverSource source)
        {
            this.Names.Add(driverName);
            return apply(driverName, source);
        }
    }

    private void SetAttributes(string line)
    {
        File.WriteAllText(Path.Combine(this.Repository!.WorkingDirectory!, ".gitattributes"), line + "\n");
    }

    private string BlobText(in GitObjectID id) => Encoding.UTF8.GetString(this.Repository!.Objects.LookupBlob(in id).GetRawContent().Span);

    [Fact]
    public void FailOnConflictThrows()
    {
        var opts = new GitMergeOptions();
        opts.Flags |= GitMergeFlags.FailOnConflict;

        Assert.Throws<GitMergeConflictException>(() => MergeTreesFromBranches(this.Repository!, "master", "branch", opts));
    }

    [Fact]
    public void SkipReucTakesTheOtherSideWhenOneSideIsTreesame()
    {
        var repo = this.Repository!;
        var ours = repo.References.Lookup("refs/heads/master").Peel(GitObjectType.Commit).Oid;
        var theirCommit = repo.Objects.LookupCommit(repo.References.Lookup("refs/heads/branch").Peel(GitObjectType.Commit).Oid);

        Assert.True(repo.TryFindMergeBase(in ours, theirCommit.Oid, out var ancestorId));

        var ancestor = repo.Objects.LookupCommit(in ancestorId).GetTree();
        var theirs = theirCommit.GetTree();

        var opts = new GitMergeOptions { Flags = GitMergeFlags.FindRenames | GitMergeFlags.SkipReuc };

        var index = repo.MergeTrees(ancestor, ancestor, theirs, opts);

        Assert.Equal(theirs.Oid, index.WriteTree(repo));
        Assert.Equal(0, index.ReucEntryCount);
    }

    [Fact]
    public void NoTreesIsAnEmptyIndex()
    {
        var index = this.Repository!.MergeTrees(null, null, null);

        Assert.Equal(0, index.EntryCount);
    }

    [Fact]
    public void NoAncestorAddsBothSides()
    {
        var repo = this.Repository!;
        var ours = repo.Objects.LookupCommit(repo.References.Lookup("refs/heads/master").Peel(GitObjectType.Commit).Oid).GetTree();

        var index = repo.MergeTrees(null, ours, ours);

        // Both added the same files: 5ALT, no conflicts
        Assert.Equal(0, ConflictEntryCount(index));
        Assert.Equal(ours.Oid, index.WriteTree(repo));
    }

    [Fact]
    public void BuiltinDriversAreRegistered()
    {
        Assert.True(GitMergeDriverRegistry.TryLookup(GitMergeDriverRegistry.Text, out _));
        Assert.True(GitMergeDriverRegistry.TryLookup(GitMergeDriverRegistry.Union, out _));
        Assert.True(GitMergeDriverRegistry.TryLookup(GitMergeDriverRegistry.Binary, out _));
        Assert.False(GitMergeDriverRegistry.TryLookup(DriverName, out _));
    }

    [Fact]
    public void RegisterTwiceThrows()
    {
        var driver = new TestDriver((_, _) => GitMergeDriverResult.Conflict);

        GitMergeDriverRegistry.Register(DriverName, driver);

        try
        {
            Assert.Throws<InvalidOperationException>(() => GitMergeDriverRegistry.Register(DriverName, driver));
        }
        finally
        {
            GitMergeDriverRegistry.Unregister(DriverName);
        }

        Assert.Throws<KeyNotFoundException>(() => GitMergeDriverRegistry.Unregister(DriverName));
    }

    [Fact]
    public void CustomDriverFromAttribute()
    {
        var driver = new TestDriver((name, _) =>
            GitMergeDriverResult.Merged("applied.txt", GitFileMode.Blob, Encoding.UTF8.GetBytes($"This is the `{name}` driver.\n")));

        GitMergeDriverRegistry.Register(DriverName, driver);

        try
        {
            this.SetAttributes($"automergeable.txt merge={DriverName}");

            var index = MergeTreesFromBranches(this.Repository!, "master", "branch", null);

            Assert.False(index.TryGetByPath("automergeable.txt", 0, out _));
            Assert.True(index.TryGetByPath("applied.txt", 0, out var entry));
            Assert.Equal($"This is the `{DriverName}` driver.\n", this.BlobText(in entry.Id));
            Assert.Equal([DriverName], driver.Names);
            Assert.Equal(1, driver.Initialized);
        }
        finally
        {
            GitMergeDriverRegistry.Unregister(DriverName);
        }

        Assert.Equal(1, driver.Shutdowns);
    }

    [Fact]
    public void UnusedDriverIsNotInitializedOrShutDown()
    {
        var driver = new TestDriver((_, _) => GitMergeDriverResult.Conflict);

        GitMergeDriverRegistry.Register(DriverName, driver);
        MergeTreesFromBranches(this.Repository!, "master", "branch", null);
        GitMergeDriverRegistry.Unregister(DriverName);

        Assert.Equal(0, driver.Initialized);
        Assert.Equal(0, driver.Shutdowns);
    }

    [Fact]
    public void DriverConflictLeavesTheFileConflicted()
    {
        GitMergeDriverRegistry.Register(DriverName, new TestDriver((_, _) => GitMergeDriverResult.Conflict));

        try
        {
            this.SetAttributes($"automergeable.txt merge={DriverName}");

            var index = MergeTreesFromBranches(this.Repository!, "master", "branch", null);

            Assert.True(index.TryGetByPath("automergeable.txt", 1, out _));
            Assert.True(index.TryGetByPath("automergeable.txt", 2, out _));
            Assert.True(index.TryGetByPath("automergeable.txt", 3, out _));
        }
        finally
        {
            GitMergeDriverRegistry.Unregister(DriverName);
        }
    }

    [Fact]
    public void DriverPassthroughFallsBackToText()
    {
        GitMergeDriverRegistry.Register(DriverName, new TestDriver((_, _) => GitMergeDriverResult.Passthrough));

        try
        {
            this.SetAttributes($"automergeable.txt merge={DriverName}");

            var index = MergeTreesFromBranches(this.Repository!, "master", "branch", null);

            Assert.True(index.TryGetByPath("automergeable.txt", 0, out var entry));
            Assert.Equal(ConflictData.AutomergeableMergedFile, this.BlobText(in entry.Id));
        }
        finally
        {
            GitMergeDriverRegistry.Unregister(DriverName);
        }
    }

    [Fact]
    public void UnknownDriverFallsBackToText()
    {
        this.SetAttributes("automergeable.txt merge=not-registered");

        var index = MergeTreesFromBranches(this.Repository!, "master", "branch", null);

        Assert.True(index.TryGetByPath("automergeable.txt", 0, out var entry));
        Assert.Equal(ConflictData.AutomergeableMergedFile, this.BlobText(in entry.Id));
    }

    [Fact]
    public void UnsetMergeAttributeIsBinary()
    {
        this.SetAttributes("automergeable.txt -merge");

        var index = MergeTreesFromBranches(this.Repository!, "master", "branch", null);

        Assert.False(index.TryGetByPath("automergeable.txt", 0, out _));
        Assert.True(index.TryGetByPath("automergeable.txt", 2, out _));
    }

    [Fact]
    public void FavorOverridesTheAttribute()
    {
        this.SetAttributes("automergeable.txt -merge");

        var opts = new GitMergeOptions { FileFavor = GitMergeFileFavor.Ours };

        var index = MergeTreesFromBranches(this.Repository!, "master", "branch", opts);

        Assert.True(index.TryGetByPath("automergeable.txt", 0, out _));
    }

    [Fact]
    public void DefaultDriverOption()
    {
        var opts = new GitMergeOptions { DefaultDriver = GitMergeDriverRegistry.Union };

        var index = MergeTreesFromBranches(this.Repository!, "master", "branch", opts);

        Assert.True(index.TryGetByPath("conflicting.txt", 0, out var entry));
        Assert.Equal(ConflictData.ConflictingUnionFile, this.BlobText(in entry.Id));
    }

    [Fact]
    public void MergeDefaultConfiguration()
    {
        this.Repository!.Config.Set("merge.default", "binary");

        var index = MergeTreesFromBranches(this.Repository, "master", "branch", null);

        Assert.False(index.TryGetByPath("automergeable.txt", 0, out _));
        Assert.True(index.TryGetByPath("automergeable.txt", 2, out _));
    }

    [Fact]
    public void DriverSourceHasTheSides()
    {
        GitMergeDriverSource? seen = null;

        GitMergeDriverRegistry.Register(DriverName, new TestDriver((_, source) =>
        {
            seen = source;
            return GitMergeDriverResult.Conflict;
        }));

        try
        {
            this.SetAttributes($"automergeable.txt merge={DriverName}");

            MergeTreesFromBranches(this.Repository!, "master", "branch", null);

            Assert.NotNull(seen);
            Assert.Same(this.Repository, seen.Repository);
            Assert.Equal("automergeable.txt", seen.Ancestor?.Path);
            Assert.Equal(GitObjectID.Parse("ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", GitObjectIDType.SHA1), seen.Ours?.Id);
            Assert.Equal(GitObjectID.Parse("058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe", GitObjectIDType.SHA1), seen.Theirs?.Id);
        }
        finally
        {
            GitMergeDriverRegistry.Unregister(DriverName);
        }
    }
}
