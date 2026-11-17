using SharpGit2.Managed.Config;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Submodule;

namespace SharpGit2.Managed.Tests.Submodule;

/// <summary>
/// Submodule lookup, on the "submod2" fixture.
/// </summary>
/// <remarks>
/// There is no duplicate operation: submodule instances are garbage collected. The checks of that test are the ones
/// of <see cref="Accessors"/>.
/// </remarks>
public class SubmoduleLookupTests : SubmoduleTestBase
{
    private const string Oid = "480095882d281ed676fe5b863569520e54a7d5c0";

    public SubmoduleLookupTests()
    {
        this.SetupFixtureSubmod2();
    }

    [Fact]
    public void SimpleLookup()
    {
        AssertSubmoduleExists(this.Repo, "sm_unchanged");

        // Looks up a change in .gitmodules that is not in HEAD
        AssertSubmoduleExists(this.Repo, "sm_added_and_uncommited");

        // Looks up a .gitmodules change that is in neither HEAD nor the index
        AssertSubmoduleExists(this.Repo, "sm_gitmodules_only");

        // Looks up a git repository subdirectory that isn't added as a submodule
        RefuteSubmoduleExists<GitSubmoduleExistsException>(this.Repo, "not-submodule");

        // Looks up an existing directory that isn't a submodule
        RefuteSubmoduleExists<GitSubmoduleNotFoundException>(this.Repo, "just_a_dir");

        // Looks up an existing file that isn't a submodule
        RefuteSubmoduleExists<GitSubmoduleNotFoundException>(this.Repo, "just_a_file");

        // lookup non-existent item
        RefuteSubmoduleExists<GitSubmoduleNotFoundException>(this.Repo, "no_such_file");

        // Looks up a submodule by a path with a trailing slash
        AssertSubmoduleExists(this.Repo, "sm_added_and_uncommited/");
    }

    [Fact]
    public void Accessors()
    {
        var sm = this.Repo.Submodules.Lookup("sm_unchanged");
        Assert.Same(this.Repo, sm.Repository);
        Assert.Equal("sm_unchanged", sm.Name);
        Assert.EndsWith("sm_unchanged", sm.Path);
        Assert.EndsWith("/submod2_target", sm.Url);

        Assert.Equal(Oid, sm.IndexId.ToString());
        Assert.Equal(Oid, sm.HeadId.ToString());
        Assert.Equal(Oid, sm.WorkDirId.ToString());

        Assert.Equal(GitSubmoduleIgnoreType.None, sm.Ignore);
        Assert.Equal(GitSubmoduleUpdateType.Checkout, sm.UpdateStrategy);

        sm = this.Repo.Submodules.Lookup("sm_changed_head");
        Assert.Equal("sm_changed_head", sm.Name);

        Assert.Equal(Oid, sm.IndexId.ToString());
        Assert.Equal(Oid, sm.HeadId.ToString());
        Assert.Equal("3d9386c507f6b093471a3e324085657a3c2b4247", sm.WorkDirId.ToString());

        sm = this.Repo.Submodules.Lookup("sm_added_and_uncommited");
        Assert.Equal("sm_added_and_uncommited", sm.Name);

        Assert.Equal(Oid, sm.IndexId.ToString());
        Assert.Null(sm.HeadId);
        Assert.Equal(Oid, sm.WorkDirId.ToString());

        sm = this.Repo.Submodules.Lookup("sm_missing_commits");
        Assert.Equal("sm_missing_commits", sm.Name);

        Assert.Equal(Oid, sm.IndexId.ToString());
        Assert.Equal(Oid, sm.HeadId.ToString());
        Assert.Equal("5e4963595a9774b90524d35a807169049de8ccad", sm.WorkDirId.ToString());
    }

    [Fact]
    public void Foreach()
    {
        Assert.Equal(8, this.Repo.Submodules.Count());

        // Give a submodule a path that differs from its name
        using (var config = GitConfig.OpenOnDisk(this.R("submod2/.gitmodules")))
        {
            config.Set("submodule.smchangedindex.path", "sm_changed_index");
            config.Set("submodule.smchangedindex.url", "../submod2_target");
            Assert.True(config.DeleteEntry("submodule.sm_changed_index.path"));
            Assert.True(config.DeleteEntry("submodule.sm_changed_index.url"));
        }

        Assert.Equal(8, this.Repo.Submodules.Count());
    }

    [Fact]
    public void ForeachIsSortedByName()
    {
        // The submodule enumeration is sorted by name
        string[] names = [.. this.Repo.Submodules.Select(sm => sm.Name)];

        Assert.Equal(names.Order(StringComparer.Ordinal), names);
    }

    [Fact]
    public void DuplicatedPath()
    {
        this.MakeFile(
            "submod2/.gitmodules",
            "[submodule \"sm1\"]\n" +
            "    path = duplicated-path\n" +
            "    url = sm1\n" +
            "[submodule \"sm2\"]\n" +
            "    path = duplicated-path\n" +
            "    url = sm2\n");

        Assert.Throws<GitSubmoduleException>(() => this.Repo.Submodules.Count());
    }

    [Fact]
    public void LookupEvenWithUnbornHead()
    {
        // put us on an unborn branch
        this.Repo.References.Create("HEAD", "refs/heads/garbage", true);

        this.SimpleLookup(); // baseline should still pass
    }

    [Fact]
    public void LookupEvenWithMissingIndex()
    {
        // give the repo an empty index
        this.Repo.SetIndex(new GitIndex(this.Repo.ObjectIdType));

        this.SimpleLookup(); // baseline should still pass
    }

    [Fact]
    public void Backslashes()
    {
        const string BackslashedPath = "..\\submod2_target";

        this.SetConfig("submod2/.gitmodules", "submodule.sm_unchanged.url", BackslashedPath);

        var sm = this.Repo.Submodules.Lookup("sm_unchanged");
        Assert.Equal(BackslashedPath, sm.Url);

        using (sm.Open())
        {
        }

        this.Repo.Submodules.ResolveUrl(BackslashedPath);
    }

    /// <summary>Test_App and Test_App2 have similar names, so this checks that the correct one is loaded.</summary>
    [Fact]
    public void PrefixName()
    {
        this.MakeFile(
            "submod2/.gitmodules",
            "[submodule \"Test_App\"]\n" +
            "    path = Test_App\n" +
            "    url = ../Test_App\n" +
            "[submodule \"Test_App2\"]\n" +
            "    path = Test_App2\n" +
            "    url = ../Test_App\n");

        Assert.Equal("Test_App", this.Repo.Submodules.Lookup("Test_App").Name);
        Assert.Equal("Test_App2", this.Repo.Submodules.Lookup("Test_App2").Name);
    }

    /// <summary>".path" in name of submodule.</summary>
    [Fact]
    public void DotpathInName()
    {
        this.MakeFile(
            "submod2/.gitmodules",
            "[submodule \"kwb.pathdict\"]\n" +
            "    path = kwb.pathdict\n" +
            "    url = ../Test_App\n" +
            "[submodule \"fakin.path.app\"]\n" +
            "    path = fakin.path.app\n" +
            "    url = ../Test_App\n");

        var submodules = this.Repo.Submodules.ToList();

        Assert.Equal(9, submodules.Count);
        Assert.Contains(submodules, sm => sm.Name == "kwb.pathdict");
        Assert.Contains(submodules, sm => sm.Name == "fakin.path.app");
    }

    [Fact]
    public void Renamed()
    {
        const string NewPath = "sm_actually_changed";
        var index = this.Repo.Index;

        // Replays 'git mv sm_unchanged sm_actually_changed' in this test

        FileSystemRename(this.R("submod2/sm_unchanged"), this.R("submod2/sm_actually_changed"));

        // Change the path in .gitmodules and stage it
        this.SetConfig("submod2/.gitmodules", "submodule.sm_unchanged.path", NewPath);
        index.AddByPath(".gitmodules");

        // Change the worktree info in the submodule's config
        this.SetConfig("submod2/.git/modules/sm_unchanged/config", "core.worktree", "../../../sm_actually_changed");

        // Rename the entry in the index
        Assert.True(index.TryGetByPath("sm_unchanged", 0, out var e));
        Assert.Equal((uint)GitFileMode.Commit, e.Mode);

        var entry = new GitIndexEntry
        {
            Path = NewPath,
            Mode = (uint)GitFileMode.Commit,
            Id = e.Id
        };

        Assert.True(index.Remove("sm_unchanged", 0));
        index.Add(in entry);
        index.Write();

        Assert.Equal(8, this.Repo.Submodules.Count());

        // The renamed submodule keeps its name, at the new path
        var sm = this.Repo.Submodules.Lookup("sm_unchanged");
        Assert.Equal(NewPath, sm.Path);
        Assert.Equal(Oid, sm.IndexId.ToString());
    }

    // A small baseline, which must hold even after changing the index or committing from it
    private void BaselineTests()
    {
        AssertSubmoduleExists(this.Repo, "sm_unchanged");
        AssertSubmoduleExists(this.Repo, "sm_gitmodules_only");
        RefuteSubmoduleExists<GitSubmoduleExistsException>(this.Repo, "not-submodule");
    }

    // Commit from the index (with the default signature, at the current time)
    private static void CommitFromIndex(GitRepository repo, string message)
    {
        var tree = repo.Index.WriteTree();
        repo.Index.Write();

        var sig = new GitSignature("Libgit2 Tester", "libgit2-test@github.com", DateTimeOffset.UtcNow);

        GitObjectID[] parents = repo.GetHead() is { } head ? [head.DirectTarget] : [];

        repo.CreateCommitInternal(Constants.GitHeadFile, sig, sig, message, null, in tree, parents, true);
    }

    // Adds a submodule, with a commit
    private void AddSubmoduleWithCommit(string name)
    {
        var sm = this.Repo.Submodules.AddSetup("https://github.com/libgit2/libgit2.git", name, true);

        AssertSubmoduleExists(this.Repo, name);

        using (var smrepo = sm.Open())
        {
            var idx = smrepo.Index;

            File.WriteAllText(Path.Combine(smrepo.WorkingDirectory!, "file"), "new file");

            idx.AddByPath("file");
            idx.Write();

            CommitFromIndex(smrepo, "initial commit");
        }

        sm.AddFinalize();
    }

    [Fact]
    public void JustAdded()
    {
        RefuteSubmoduleExists<GitSubmoduleNotFoundException>(this.Repo, "sm_just_added");
        RefuteSubmoduleExists<GitSubmoduleNotFoundException>(this.Repo, "sm_just_added_2");
        RefuteSubmoduleExists<GitSubmoduleNotFoundException>(this.Repo, "sm_just_added_idx");
        RefuteSubmoduleExists<GitSubmoduleNotFoundException>(this.Repo, "sm_just_added_head");
        RefuteSubmoduleExists<GitSubmoduleNotFoundException>(this.Repo, "mismatch_name");
        RefuteSubmoduleExists<GitSubmoduleNotFoundException>(this.Repo, "mismatch_path");
        this.BaselineTests();

        string snap1 = File.ReadAllText(this.R("submod2/.gitmodules"));
        var originalHead = this.Repo.GetHead()!.DirectTarget;

        this.Repo.Submodules.AddSetup("https://github.com/libgit2/libgit2.git", "sm_just_added", true);
        AssertSubmoduleExists(this.Repo, "sm_just_added");

        var sm = this.Repo.Submodules.AddSetup("https://github.com/libgit2/libgit2.git", "sm_just_added_2", true);
        AssertSubmoduleExists(this.Repo, "sm_just_added_2");
        Assert.ThrowsAny<GitException>(sm.AddFinalize); // fails if no HEAD

        this.AddSubmoduleWithCommit("sm_just_added_head");
        CommitFromIndex(this.Repo, "commit new sm to head");
        AssertSubmoduleExists(this.Repo, "sm_just_added_head");

        this.AddSubmoduleWithCommit("sm_just_added_idx");
        AssertSubmoduleExists(this.Repo, "sm_just_added_idx");

        string snap2 = File.ReadAllText(this.R("submod2/.gitmodules"));

        this.AppendFile(
            "submod2/.gitmodules",
            "\n[submodule \"mismatch_name\"]\n" +
            "\tpath = mismatch_path\n" +
            "\turl = https://example.com/example.git\n\n");

        AssertSubmoduleExists(this.Repo, "mismatch_name");
        AssertSubmoduleExists(this.Repo, "mismatch_path");
        AssertSubmoduleExists(this.Repo, "sm_just_added");
        AssertSubmoduleExists(this.Repo, "sm_just_added_2");
        AssertSubmoduleExists(this.Repo, "sm_just_added_idx");
        AssertSubmoduleExists(this.Repo, "sm_just_added_head");
        this.BaselineTests();

        this.MakeFile("submod2/.gitmodules", snap2);

        RefuteSubmoduleExists<GitSubmoduleNotFoundException>(this.Repo, "mismatch_name");
        RefuteSubmoduleExists<GitSubmoduleNotFoundException>(this.Repo, "mismatch_path");
        AssertSubmoduleExists(this.Repo, "sm_just_added");
        AssertSubmoduleExists(this.Repo, "sm_just_added_2");
        AssertSubmoduleExists(this.Repo, "sm_just_added_idx");
        AssertSubmoduleExists(this.Repo, "sm_just_added_head");
        this.BaselineTests();

        this.MakeFile("submod2/.gitmodules", snap1);

        RefuteSubmoduleExists<GitSubmoduleNotFoundException>(this.Repo, "mismatch_name");
        RefuteSubmoduleExists<GitSubmoduleNotFoundException>(this.Repo, "mismatch_path");
        // The error is different here, because the add setup made a repository in the workdir
        RefuteSubmoduleExists<GitSubmoduleExistsException>(this.Repo, "sm_just_added");
        RefuteSubmoduleExists<GitSubmoduleExistsException>(this.Repo, "sm_just_added_2");
        // these still exist in index and head respectively
        AssertSubmoduleExists(this.Repo, "sm_just_added_idx");
        AssertSubmoduleExists(this.Repo, "sm_just_added_head");
        this.BaselineTests();

        var idx = this.Repo.Index;
        idx.RemoveByPath("sm_just_added_idx");
        idx.RemoveByPath("sm_just_added_head");
        idx.Write();

        RefuteSubmoduleExists<GitSubmoduleExistsException>(this.Repo, "sm_just_added_idx");
        AssertSubmoduleExists(this.Repo, "sm_just_added_head");

        this.Repo.References.Create("refs/heads/master", in originalHead, true, "move head back");

        RefuteSubmoduleExists<GitSubmoduleExistsException>(this.Repo, "sm_just_added_head");
    }

    [Fact]
    public void Cached()
    {
        // See that the simple tests still pass.
        this.Repo.Submodules.CacheAll();
        this.SimpleLookup();
        this.Repo.Submodules.ClearCache();
        this.SimpleLookup();

        // Check that subsequent calls return the same objects when cached.
        this.Repo.Submodules.CacheAll();
        var sm = this.Repo.Submodules.Lookup("sm_unchanged");
        var sm2 = this.Repo.Submodules.Lookup("sm_unchanged");
        Assert.Same(sm, sm2);

        // Also confirms that fresh objects are returned once the cache has been cleared.
        this.Repo.Submodules.ClearCache();
        sm2 = this.Repo.Submodules.Lookup("sm_unchanged");
        Assert.NotSame(sm, sm2);
    }

    [Fact]
    public void FailInvalidGitmodules()
    {
        this.MakeFile(
            "submod2/.gitmodules",
            "[submodule \"Test_App\"\n" +
            "    path = Test_App\n" +
            "    url = ../Test_App\n");

        Assert.ThrowsAny<GitException>(() => this.Repo.Submodules.Lookup("Test_App"));
        Assert.ThrowsAny<GitException>(() => this.Repo.Submodules.Count());
    }

    [Fact]
    public void TryLookup()
    {
        // TryLookup returns false where the lookup would fail with a not-found or exists error
        Assert.True(this.Repo.Submodules.TryLookup("sm_unchanged", out var sm));
        Assert.Equal("sm_unchanged", sm.Name);

        Assert.False(this.Repo.Submodules.TryLookup("not-submodule", out sm));
        Assert.Null(sm);
        Assert.False(this.Repo.Submodules.TryLookup("just_a_dir", out _));
        Assert.False(this.Repo.Submodules.TryLookup("no_such_file", out _));
    }
}

/// <summary>
/// The bare repository tests of the submodule lookup (on "submodules.git").
/// </summary>
public class SubmoduleLookupBareTests : SubmoduleTestBase
{
    public SubmoduleLookupBareTests()
    {
        this.InitSandbox("submodules.git");
    }

    [Fact]
    public void LookupInBareRepositoryFails()
    {
        Assert.Throws<GitBareRepositoryException>(() => this.Repo.Submodules.Lookup("nonexisting"));
    }

    [Fact]
    public void ForeachInBareRepositoryFails()
    {
        Assert.Throws<GitBareRepositoryException>(() => this.Repo.Submodules.Count());
    }
}
