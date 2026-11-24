using System.Text;

using SharpGit2.Managed.Merge;

namespace SharpGit2.Managed.Tests.Merge;

/// <summary>
/// Tests of merge drivers. The drivers are registered process-wide, so these tests don't run in parallel with the
/// others that use the registry.
/// </summary>
[Collection(MergeDriverCollection.Name)]
public class MergeDriverTests : SharpGit2RepositoryTestBase
{
    private const string BranchId = "7cb63eed597130ba4abb87b3e544b85021905520";

    private static readonly GitObjectID AutomergeableId = GitObjectID.Parse("f2e1550a0c9e53d5811175864a29536642ae3821", GitObjectIDType.SHA1);

    private sealed class TestDriver(Func<string, GitMergeDriverResult> apply) : GitMergeDriver
    {
        public bool Initialized;
        public bool ShutDown;

        protected internal override void Initialize() => this.Initialized = true;

        protected internal override void Shutdown() => this.ShutDown = true;

        public override GitMergeDriverResult Apply(string driverName, GitMergeDriverSource source) => apply(driverName);
    }

    private static GitMergeDriverResult ApplyTestDriver(string driverName)
        => GitMergeDriverResult.Merged("applied.txt", GitFileMode.Blob, Encoding.UTF8.GetBytes($"This is the `{driverName}` driver.\n"));

    private readonly TestDriver customDriver = new(ApplyTestDriver);
    private readonly TestDriver wildcardDriver = new(ApplyTestDriver);
    private bool registered;

    public MergeDriverTests()
    {
        this.InitSandbox(nameof(MergeDriverTests), null, "merge-resolve");

        // The user's merge.conflictstyle must not interfere
        this.Repository!.Config.Set("merge.conflictstyle", "merge");
        this.Repository.Config.Set("core.autocrlf", false);

        this.RegisterDrivers();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && this.registered)
        {
            this.UnregisterDrivers();
        }

        base.Dispose(disposing);
    }

    private void RegisterDrivers()
    {
        GitMergeDriverRegistry.Register("custom", this.customDriver);
        GitMergeDriverRegistry.Register("*", this.wildcardDriver);
        this.registered = true;
    }

    private void UnregisterDrivers()
    {
        GitMergeDriverRegistry.Unregister("custom");
        GitMergeDriverRegistry.Unregister("*");
        this.registered = false;
    }

    private void SetGitAttributesTo(string? driver)
    {
        string line = driver switch
        {
            null => "automergeable.txt -merge\n",
            "" => "automergeable.txt merge\n",
            _ => $"automergeable.txt merge={driver}\n"
        };

        File.WriteAllText(Path.Join(this.Repository!.WorkingDirectory!, ".gitattributes"), line);
    }

    private void MergeBranch(GitMergeOptions? options = null)
    {
        var theirHead = this.Repository!.GetAnnotatedCommit(GitObjectID.Parse(BranchId, GitObjectIDType.SHA1));

        this.Repository.Merge([theirHead], options);
    }

    private void AssertWorkdirFile(string expected, string path)
    {
        Assert.Equal(expected, File.ReadAllText(Path.Join(this.Repository!.WorkingDirectory!, path)));
    }

    private void AssertAutomergeableMerged()
    {
        Assert.True(this.Repository!.Index.TryGetByPath("automergeable.txt", 0, out var entry));
        Assert.Equal(AutomergeableId, entry.Id);
    }

    private void AssertAutomergeableConflicted()
    {
        Assert.True(this.Repository!.Index.TryGetConflict("automergeable.txt", out _));
    }

    [Fact]
    public void Custom()
    {
        this.SetGitAttributesTo("custom");
        this.MergeBranch();

        this.AssertWorkdirFile("This is the `custom` driver.\n", "applied.txt");
    }

    [Fact]
    public void Wildcard()
    {
        this.SetGitAttributesTo("foobar");
        this.MergeBranch();

        this.AssertWorkdirFile("This is the `foobar` driver.\n", "applied.txt");
    }

    [Fact]
    public void ShutdownIsCalled()
    {
        // run the merge with the custom driver
        this.SetGitAttributesTo("custom");
        this.MergeBranch();

        // Unregister the drivers, and check that their shutdown is called
        this.UnregisterDrivers();

        // The custom driver was used, so it should have been initialized and shut down. The wildcard driver was not
        // used at all, so it should not have been initialized or shut down.
        Assert.True(this.customDriver.Initialized);
        Assert.True(this.customDriver.ShutDown);
        Assert.False(this.wildcardDriver.Initialized);
        Assert.False(this.wildcardDriver.ShutDown);
    }

    [Fact]
    public void ApplyCanDefer()
    {
        GitMergeDriverRegistry.Register("defer", new TestDriver(_ => GitMergeDriverResult.Passthrough));

        try
        {
            this.SetGitAttributesTo("defer");
            this.MergeBranch();

            this.AssertAutomergeableMerged();
        }
        finally
        {
            GitMergeDriverRegistry.Unregister("defer");
        }
    }

    [Fact]
    public void ApplyCanConflict()
    {
        GitMergeDriverRegistry.Register("conflict", new TestDriver(_ => GitMergeDriverResult.Conflict));

        try
        {
            this.SetGitAttributesTo("conflict");
            this.MergeBranch();

            this.AssertAutomergeableConflicted();
        }
        finally
        {
            GitMergeDriverRegistry.Unregister("conflict");
        }
    }

    [Fact]
    public void DefaultCanBeSpecified()
    {
        this.MergeBranch(new GitMergeOptions { DefaultDriver = "custom" });

        this.AssertWorkdirFile("This is the `custom` driver.\n", "applied.txt");
    }

    [Fact]
    public void HonorsBuiltinMergeDefault()
    {
        this.Repository!.Config.Set("merge.default", "binary");
        this.MergeBranch();

        this.AssertAutomergeableConflicted();
    }

    [Fact]
    public void HonorsCustomMergeDefault()
    {
        this.Repository!.Config.Set("merge.default", "custom");
        this.MergeBranch();

        this.AssertWorkdirFile("This is the `custom` driver.\n", "applied.txt");
    }

    [Fact]
    public void MergeDefaultDeferringFallsBackToText()
    {
        GitMergeDriverRegistry.Register("defer", new TestDriver(_ => GitMergeDriverResult.Passthrough));

        try
        {
            this.Repository!.Config.Set("merge.default", "defer");
            this.MergeBranch();

            this.AssertAutomergeableMerged();
        }
        finally
        {
            GitMergeDriverRegistry.Unregister("defer");
        }
    }

    [Fact]
    public void SetForcesText()
    {
        // `merge` without specifying a driver indicates `text`
        this.SetGitAttributesTo("");
        this.Repository!.Config.Set("merge.default", "custom");

        this.MergeBranch();

        this.AssertAutomergeableMerged();
    }

    [Fact]
    public void UnsetForcesBinary()
    {
        // `-merge` without specifying a driver indicates `binary`
        this.SetGitAttributesTo(null);
        this.Repository!.Config.Set("merge.default", "custom");

        this.MergeBranch();

        this.AssertAutomergeableConflicted();
    }

    [Fact]
    public void NotConfiguredDriverFallsBack()
    {
        this.UnregisterDrivers();

        // `merge` without specifying a driver indicates `text`
        this.SetGitAttributesTo("notfound");

        this.MergeBranch();

        this.AssertAutomergeableMerged();
    }
}
