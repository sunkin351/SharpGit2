using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.RefSpec;
using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Submodule;
using SharpGit2.Managed.Tests.Network.Remote;

namespace SharpGit2.Managed.Tests.Submodule;

/// <summary>
/// Submodule update, and the pointer to a submodule during its creation.
/// </summary>
/// <remarks>
/// The other reserved-name tests check the reserved names themselves; they aren't part of the submodule tests.
/// The submodule pointer check is Windows-only, with 8.3 short names.
/// </remarks>
public class SubmoduleUpdateTests : SubmoduleTestBase
{
    private const string Initial = "be3563ae3f795b2b4353bcce3a527ad0a4f7f644";
    private const string Alternate = "a65fedf39aefe402d3bb6e24df4d4f5fe4547750";

    private const GitSubmoduleStatus InAll = GitSubmoduleStatus.InHead | GitSubmoduleStatus.InIndex
                                             | GitSubmoduleStatus.InConfig;

    // The callback payload is passed on to the update callbacks
    private sealed class Payload
    {
        public bool UpdateRefsCalled;
        public bool CheckoutProgressCalled;
        public bool CheckoutNotifyCalled;
    }

    private GitSubmoduleStatus Status(string name) => this.Repo.Submodules.GetStatus(name);

    private static void AssertIds(GitSubmodule sm, string head, string workDir, string index)
    {
        Assert.Equal(head, sm.HeadId?.ToString());
        Assert.Equal(workDir, sm.WorkDirId?.ToString());
        Assert.Equal(index, sm.IndexId?.ToString());
    }

    // The options with a checkout progress callback and update refs
    private static GitSubmoduleUpdateOptions OptionsWithCallbacks(Payload payload) => new()
    {
        CheckoutOptions = new GitCheckoutOptions { Progress = (_, _, _) => payload.CheckoutProgressCalled = true },
        FetchOptions = new GitFetchOptions
        {
            Callbacks = new RemoteCallbacks
            {
                updateReference = (string _, in GitObjectID _, in GitObjectID _, GitRefSpec? _) => payload.UpdateRefsCalled = true
            }
        }
    };

    [Fact]
    public async Task UninitializedSubmoduleNoInit()
    {
        this.SetupFixtureSubmoduleSimple();

        // get the submodule
        var sm = this.Repo.Submodules.Lookup("testrepo");

        // updating an uninitialized repository throws
        await Assert.ThrowsAsync<GitSubmoduleException>(() => sm.UpdateAsync(false, new GitSubmoduleUpdateOptions()));
    }

    private async Task UpdateSubmoduleTest(string expected)
    {
        var payload = new Payload();
        var options = OptionsWithCallbacks(payload);

        // get the submodule
        var sm = this.Repo.Submodules.Lookup("testrepo");

        // verify the initial state of the submodule
        Assert.Equal(InAll | GitSubmoduleStatus.WorkDirUninitialized, this.Status("testrepo"));

        // initialize and update the submodule
        sm.Init(false);
        await sm.UpdateAsync(false, options);

        // verify state
        Assert.Equal(InAll | GitSubmoduleStatus.InWorkDir, this.Status("testrepo"));

        AssertIds(sm, expected, expected, expected);

        // Check that the expected callbacks were called
        Assert.True(payload.CheckoutProgressCalled);
        Assert.True(payload.UpdateRefsCalled);
    }

    [Fact]
    public async Task UpdateSubmodule()
    {
        this.SetupFixtureSubmoduleSimple();

        await this.UpdateSubmoduleTest(Initial);
    }

    [Fact]
    public async Task UpdateSubmoduleWithPath()
    {
        this.SetupFixtureSubmoduleWithPath();

        await this.UpdateSubmoduleTest(Alternate);
    }

    [Fact]
    public async Task UpdateAndInitSubmodule()
    {
        this.SetupFixtureSubmoduleSimple();

        // get the submodule
        var sm = this.Repo.Submodules.Lookup("testrepo");

        Assert.Equal(InAll | GitSubmoduleStatus.WorkDirUninitialized, this.Status("testrepo"));

        // update (with option to initialize sub repo)
        await sm.UpdateAsync(true, new GitSubmoduleUpdateOptions());

        // verify expected state
        AssertIds(sm, Initial, Initial, Initial);
    }

    [Fact]
    public async Task UpdateSkipConfiguredMissingSubmodule()
    {
        this.SetupFixtureSubmod2();

        // get the submodule
        var sm = this.Repo.Submodules.Lookup("sm_gitmodules_only");

        Assert.Equal(GitSubmoduleStatus.InConfig, this.Status("sm_gitmodules_only"));

        // update (with option to initialize sub repo)
        await sm.UpdateAsync(true, new GitSubmoduleUpdateOptions());
    }

    // The shared start of the "already checked out" tests: update, then check out alternate_1 in the superproject
    private async Task<GitSubmodule> UpdateThenCheckOutAlternate(GitSubmoduleUpdateOptions options)
    {
        // Initialize and update the sub repository
        var sm = this.Repo.Submodules.Lookup("testrepo");

        Assert.Equal(InAll | GitSubmoduleStatus.WorkDirUninitialized, this.Status("testrepo"));

        await sm.UpdateAsync(true, options);

        // verify expected state
        AssertIds(sm, Initial, Initial, Initial);

        // Checkout the alternate_1 branch
        var branchReference = this.Repo.References.Lookup("refs/heads/alternate_1");
        var branchCommit = branchReference.Peel(GitObjectType.Commit);
        this.Repo.CheckoutTree(branchCommit, new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Safe });
        this.Repo.SetHead(branchReference.ReferenceName);

        // After checking out the parent repository, the submodule ID in HEAD and the index is updated, but not the working
        // directory.
        var status = this.Status("testrepo");

        sm = this.Repo.Submodules.Lookup("testrepo");

        Assert.Equal(InAll | GitSubmoduleStatus.InWorkDir | GitSubmoduleStatus.WorkDirModified, status);

        AssertIds(sm, Alternate, Initial, Alternate);

        return sm;
    }

    [Fact]
    public async Task UpdateAlreadyCheckedOutSubmodule()
    {
        this.SetupFixtureSubmoduleSimple();

        var payload = new Payload();
        var options = new GitSubmoduleUpdateOptions
        {
            CheckoutOptions = new GitCheckoutOptions { Progress = (_, _, _) => payload.CheckoutProgressCalled = true }
        };

        var sm = await this.UpdateThenCheckOutAlternate(options);

        // Update the submodule and check the state: HEAD, index and working directory should all point to the new commit.
        await sm.UpdateAsync(false, options);
        AssertIds(sm, Alternate, Alternate, Alternate);

        // Check that the expected callbacks were called
        Assert.True(payload.CheckoutProgressCalled);
    }

    [Fact]
    public async Task UpdateBlocksOnDirtyWd()
    {
        this.SetupFixtureSubmoduleSimple();

        var payload = new Payload();
        var options = new GitSubmoduleUpdateOptions
        {
            CheckoutOptions = new GitCheckoutOptions
            {
                NotifyFlags = GitCheckoutNotifyFlags.Conflict,
                Notify = (_, _, _, _, _) =>
                {
                    payload.CheckoutNotifyCalled = true;
                    return true;
                }
            }
        };

        var sm = await this.UpdateThenCheckOutAlternate(options);

        // A conflicting edit in the subrepository must block the submodule update.
        this.MakeFile("submodule_simple/testrepo/branch_file.txt", "a conflicting edit");

        await Assert.ThrowsAnyAsync<GitException>(() => sm.UpdateAsync(false, options));

        // Check that the expected callbacks were called
        Assert.True(payload.CheckoutNotifyCalled);

        // Check that the submodule state hasn't changed
        AssertIds(sm, Alternate, Initial, Alternate);
    }

    [Fact]
    public async Task CanForceUpdate()
    {
        this.SetupFixtureSubmoduleSimple();

        var options = new GitSubmoduleUpdateOptions();

        var sm = await this.UpdateThenCheckOutAlternate(options);

        // A conflicting edit in the subrepository must block the submodule update.
        this.MakeFile("submodule_simple/testrepo/branch_file.txt", "a conflicting edit");

        // Force the checkout and check that the submodule state was updated
        options.CheckoutOptions = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };
        await sm.UpdateAsync(false, options);
        AssertIds(sm, Alternate, Alternate, Alternate);
    }

    [Fact]
    public async Task SubmodulePointerDuringCreate()
    {
        // The gitlink to the submodule's repository location isn't followed, and isn't treated as a reserved name,
        // during an initial submodule update, while the submodule's repository is being created.
        this.SetupFixtureSuper();

        this.Repo.Config.Set("submodule.sub.url", Path.Join(this.Root, "sub.git"));

        var sm = this.Repo.Submodules.Lookup("sub");
        await sm.UpdateAsync(true, new GitSubmoduleUpdateOptions());
    }

    [Fact]
    public async Task UpdateWithoutFetchFailsForAMissingCommit()
    {
        // With AllowFetch off, a commit that isn't in the submodule's repository isn't fetched
        this.SetupFixtureSubmoduleSimple();

        var sm = this.Repo.Submodules.Lookup("testrepo");
        await sm.UpdateAsync(true, new GitSubmoduleUpdateOptions());

        // Record a commit the submodule's repository doesn't have
        Assert.True(this.Repo.Index.TryGetByPath("testrepo", 0, out var entry));
        entry.Id = GitObjectID.Parse("0123456789012345678901234567890123456789", GitObjectIDType.SHA1);
        this.Repo.Index.Add(in entry);
        this.Repo.Index.Write();

        sm = this.Repo.Submodules.Lookup("testrepo");

        await Assert.ThrowsAnyAsync<GitException>(() => sm.UpdateAsync(false, new GitSubmoduleUpdateOptions { AllowFetch = false }));

        // With fetching allowed, the fetch doesn't find it either
        await Assert.ThrowsAnyAsync<GitException>(() => sm.UpdateAsync(false, new GitSubmoduleUpdateOptions()));
    }
}
