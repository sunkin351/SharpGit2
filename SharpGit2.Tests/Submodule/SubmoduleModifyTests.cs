using SharpGit2.Managed.Submodule;

namespace SharpGit2.Managed.Tests.Submodule;

/// <summary>
/// Init, sync and the setters, on the "submod2" fixture.
/// </summary>
public class SubmoduleModifyTests : SubmoduleTestBase
{
    private const string SmLibgit2Url = "https://github.com/libgit2/libgit2.git";
    private const string SmLibgit2Branch = "github-branch";

    private const string Sm1 = "sm_unchanged";
    private const string Sm2 = "sm_changed_head";
    private const string Sm3 = "sm_added_and_uncommited";

    public SubmoduleModifyTests()
    {
        this.SetupFixtureSubmod2();
    }

    // Checks the value of a config entry
    private static void AssertConfigEntryValue(GitRepository repo, string name, string? expected)
    {
        Assert.Equal(expected, repo.Config.CreateSnapshot().GetString(name));
    }

    [Fact]
    public void Init()
    {
        // erase submodule data from .git/config
        var config = this.Repo.Config;

        foreach (var entry in config.EnumerateRegex("submodule\\..*").ToList())
        {
            config.DeleteEntry(entry.Name);
        }

        // confirm no submodule data in config
        var snapshot = this.Repo.Config.CreateSnapshot();
        Assert.Null(snapshot.GetString("submodule.sm_unchanged.url"));
        Assert.Null(snapshot.GetString("submodule.sm_changed_head.url"));
        Assert.Null(snapshot.GetString("submodule.sm_added_and_uncommited.url"));

        // call init and see that settings are copied
        foreach (var sm in this.Repo.Submodules)
        {
            sm.Init(false);
        }

        // confirm submodule data in config
        snapshot = this.Repo.Config.CreateSnapshot();
        Assert.EndsWith("/submod2_target", snapshot.GetString("submodule.sm_unchanged.url"));
        Assert.EndsWith("/submod2_target", snapshot.GetString("submodule.sm_changed_head.url"));
        Assert.EndsWith("/submod2_target", snapshot.GetString("submodule.sm_added_and_uncommited.url"));
    }

    // Checks that the submodule URL is synced
    private void AssertSubmoduleUrlIsSynced(GitSubmodule sm, string parentKey, string childKey)
    {
        AssertConfigEntryValue(this.Repo, parentKey, sm.Url);

        using var smrepo = sm.Open();
        AssertConfigEntryValue(smrepo, childKey, sm.Url);
    }

    [Fact]
    public void Sync()
    {
        // look up some submodules
        var sm1 = this.Repo.Submodules.Lookup(Sm1);
        var sm2 = this.Repo.Submodules.Lookup(Sm2);
        var sm3 = this.Repo.Submodules.Lookup(Sm3);

        // The .git/config URLs of the submodules have not been rewritten to absolute paths yet, although .gitmodules has.
        // Confirm they do not match yet, then sync so that they do.

        // check submodule info does not match before sync
        var snapshot = this.Repo.Config.CreateSnapshot();
        Assert.NotEqual(sm1.Url, snapshot.GetString($"submodule.{Sm1}.url"));
        Assert.NotEqual(sm2.Url, snapshot.GetString($"submodule.{Sm2}.url"));
        Assert.NotEqual(sm3.Url, snapshot.GetString($"submodule.{Sm3}.url"));

        // sync all the submodules
        foreach (var sm in this.Repo.Submodules)
        {
            sm.Sync();
        }

        // check that submodule config is updated
        this.AssertSubmoduleUrlIsSynced(sm1, $"submodule.{Sm1}.url", "remote.origin.url");
        this.AssertSubmoduleUrlIsSynced(sm2, $"submodule.{Sm2}.url", "remote.origin.url");
        this.AssertSubmoduleUrlIsSynced(sm3, $"submodule.{Sm3}.url", "remote.origin.url");
    }

    // Checks the ignore setting change
    private void AssertIgnoreChange(GitSubmoduleIgnoreType ignore)
    {
        this.Repo.Submodules.SetIgnore("sm_changed_head", ignore);

        Assert.Equal(ignore, this.Repo.Submodules.Lookup("sm_changed_head").Ignore);
    }

    [Fact]
    public void SetIgnore()
    {
        this.AssertIgnoreChange(GitSubmoduleIgnoreType.Untracked);
        this.AssertIgnoreChange(GitSubmoduleIgnoreType.None);
        this.AssertIgnoreChange(GitSubmoduleIgnoreType.All);
    }

    // Checks the update setting change
    private void AssertUpdateChange(GitSubmoduleUpdateType update)
    {
        this.Repo.Submodules.SetUpdate("sm_changed_head", update);

        Assert.Equal(update, this.Repo.Submodules.Lookup("sm_changed_head").UpdateStrategy);
    }

    [Fact]
    public void SetUpdate()
    {
        this.AssertUpdateChange(GitSubmoduleUpdateType.Rebase);
        this.AssertUpdateChange(GitSubmoduleUpdateType.None);
        this.AssertUpdateChange(GitSubmoduleUpdateType.Checkout);
    }

    // Checks the recurse setting change
    private void AssertRecurseChange(GitSubmoduleRecurseType recurse)
    {
        this.Repo.Submodules.SetFetchRecurseSubmodules("sm_changed_head", recurse);

        Assert.Equal(recurse, this.Repo.Submodules.Lookup("sm_changed_head").FetchRecurseSubmodules);
    }

    [Fact]
    public void SetFetchRecurseSubmodules()
    {
        this.AssertRecurseChange(GitSubmoduleRecurseType.Yes);
        this.AssertRecurseChange(GitSubmoduleRecurseType.No);
        this.AssertRecurseChange(GitSubmoduleRecurseType.OnDemand);
    }

    [Fact]
    public void SetBranch()
    {
        Assert.Null(this.Repo.Submodules.Lookup("sm_changed_head").Branch);

        this.Repo.Submodules.SetBranch("sm_changed_head", SmLibgit2Branch);
        Assert.Equal(SmLibgit2Branch, this.Repo.Submodules.Lookup("sm_changed_head").Branch);

        this.Repo.Submodules.SetBranch("sm_changed_head", null);
        Assert.Null(this.Repo.Submodules.Lookup("sm_changed_head").Branch);
    }

    [Fact]
    public void SetUrl()
    {
        this.Repo.Submodules.SetUrl("sm_changed_head", SmLibgit2Url);

        Assert.Equal(SmLibgit2Url, this.Repo.Submodules.Lookup("sm_changed_head").Url);
    }

    [Fact]
    public void SetRelativeUrl()
    {
        this.Repo.Submodules.SetUrl(Sm1, "../relative-url");

        var sm = this.Repo.Submodules.Lookup(Sm1);
        sm.Sync();

        using var repo = sm.Open();

        string path = Path.Join(this.Root, "relative-url");

        AssertConfigEntryValue(this.Repo, $"submodule.{Sm1}.url", path);
        AssertConfigEntryValue(repo, "remote.origin.url", path);
    }

    [Fact]
    public void SettersDontChangeLoadedSubmodules()
    {
        // The setters only write .gitmodules; live objects keep their values until reloaded
        var sm = this.Repo.Submodules.Lookup("sm_changed_head");

        this.Repo.Submodules.SetUrl("sm_changed_head", SmLibgit2Url);
        Assert.NotEqual(SmLibgit2Url, sm.Url);

        sm.Reload();
        Assert.Equal(SmLibgit2Url, sm.Url);
    }

    [Fact]
    public void InvalidSetterValues()
    {
        // Values that aren't valid for the setting are rejected ("invalid value for ...")
        Assert.Throws<ArgumentOutOfRangeException>(() => this.Repo.Submodules.SetIgnore(Sm2, GitSubmoduleIgnoreType.Unspecified));
        Assert.Throws<ArgumentOutOfRangeException>(() => this.Repo.Submodules.SetUpdate(Sm2, GitSubmoduleUpdateType.Default));
        Assert.Throws<ArgumentOutOfRangeException>(() => this.Repo.Submodules.SetFetchRecurseSubmodules(Sm2, (GitSubmoduleRecurseType)42));

        // Removing a setting that isn't there is the error of the configuration backend
        Assert.Throws<GitConfigNotFoundException>(() => this.Repo.Submodules.SetBranch(Sm2, null));
    }
}
