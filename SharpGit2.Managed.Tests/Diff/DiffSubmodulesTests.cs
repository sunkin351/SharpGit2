using SharpGit2.Managed.Config;
using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Submodule;
using SharpGit2.Managed.Tests.Submodule;

using static SharpGit2.Managed.Tests.Diff.DiffHelpers;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Tests of diffs with submodules, and the <c>submodules</c> test of workdir diffs.
/// </summary>
/// <remarks>
/// Setting a submodule's ignore option isn't available yet, so <c>invalid_cache</c> writes
/// <c>submodule.&lt;name&gt;.ignore</c> to <c>.gitmodules</c> itself.
/// </remarks>
public class DiffSubmodulesTests : SubmoduleTestBase
{
    private const string Skip = "<SKIP>";
    private const string Untracked = "<UNTRACKED>";
    private const string End = "<END>";

    private static void CheckDiffPatches(GitDiff diff, string?[] expected)
    {
        int d;

        for (d = 0; d < diff.Count; ++d)
        {
            var delta = diff[d];

            if (delta.Status == GitDeltaType.Unmodified)
            {
                Assert.Null(expected[d]);
                continue;
            }

            if (expected[d] == Skip)
            {
                continue;
            }

            if (expected[d] == Untracked)
            {
                Assert.Equal(GitDeltaType.Untracked, delta.Status);
                continue;
            }

            var patch = diff.GetPatch(d);
            Assert.NotNull(patch);

            // An "<END>" before the end fails the comparison; an empty patch is compared as null
            string text = patch.ToText();
            Assert.Equal(expected[d], text.Length > 0 ? text : null);
        }

        Assert.Equal(End, expected[d]);
    }

    private static GitDiffOptions Options(GitDiffOptionFlags flags, params string[] pathspec) => new()
    {
        Flags = flags,
        OldPrefix = "a",
        NewPrefix = "b",
        Pathspec = pathspec.Length > 0 ? pathspec : null
    };

    private const string ModifiedPatch =
        "diff --git a/modified b/modified\nindex 092bfb9..452216e 100644\n--- a/modified\n+++ b/modified\n@@ -1 +1,2 @@\n-yo\n+changed\n+\n";

    private const string TestrepoDirtyPatch =
        "diff --git a/testrepo b/testrepo\nindex a65fedf..a65fedf 160000\n--- a/testrepo\n+++ b/testrepo\n@@ -1 +1 @@\n-Subproject commit a65fedf39aefe402d3bb6e24df4d4f5fe4547750\n+Subproject commit a65fedf39aefe402d3bb6e24df4d4f5fe4547750-dirty\n";

    private const string SmChangedFilePatch =
        "diff --git a/sm_changed_file b/sm_changed_file\nindex 4800958..4800958 160000\n--- a/sm_changed_file\n+++ b/sm_changed_file\n@@ -1 +1 @@\n-Subproject commit 480095882d281ed676fe5b863569520e54a7d5c0\n+Subproject commit 480095882d281ed676fe5b863569520e54a7d5c0-dirty\n";

    private const string SmChangedHeadPatch =
        "diff --git a/sm_changed_head b/sm_changed_head\nindex 4800958..3d9386c 160000\n--- a/sm_changed_head\n+++ b/sm_changed_head\n@@ -1 +1 @@\n-Subproject commit 480095882d281ed676fe5b863569520e54a7d5c0\n+Subproject commit 3d9386c507f6b093471a3e324085657a3c2b4247\n";

    private const string SmChangedIndexPatch =
        "diff --git a/sm_changed_index b/sm_changed_index\nindex 4800958..4800958 160000\n--- a/sm_changed_index\n+++ b/sm_changed_index\n@@ -1 +1 @@\n-Subproject commit 480095882d281ed676fe5b863569520e54a7d5c0\n+Subproject commit 480095882d281ed676fe5b863569520e54a7d5c0-dirty\n";

    private const string SmChangedUntrackedFilePatch =
        "diff --git a/sm_changed_untracked_file b/sm_changed_untracked_file\nindex 4800958..4800958 160000\n--- a/sm_changed_untracked_file\n+++ b/sm_changed_untracked_file\n@@ -1 +1 @@\n-Subproject commit 480095882d281ed676fe5b863569520e54a7d5c0\n+Subproject commit 480095882d281ed676fe5b863569520e54a7d5c0-dirty\n";

    private const string SmMissingCommitsPatch =
        "diff --git a/sm_missing_commits b/sm_missing_commits\nindex 4800958..5e49635 160000\n--- a/sm_missing_commits\n+++ b/sm_missing_commits\n@@ -1 +1 @@\n-Subproject commit 480095882d281ed676fe5b863569520e54a7d5c0\n+Subproject commit 5e4963595a9774b90524d35a807169049de8ccad\n";

    [Fact]
    public void UnmodifiedSubmodule()
    {
        string?[] expected =
        [
            Skip, // .gitmodules
            null, // added
            null, // ignored
            ModifiedPatch, // modified
            null, // testrepo.git
            null, // unmodified
            null, // untracked
            End
        ];

        this.SetupFixtureSubmodules();

        var options = Options(
            GitDiffOptionFlags.IncludeIgnored | GitDiffOptionFlags.IncludeUntracked | GitDiffOptionFlags.IncludeUnmodified);

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expected);
    }

    [Fact]
    public void DirtySubmodule()
    {
        string?[] expected =
        [
            Skip, // .gitmodules
            null, // added
            null, // ignored
            ModifiedPatch, // modified
            TestrepoDirtyPatch, // testrepo.git
            null, // unmodified
            null, // untracked
            End
        ];

        this.SetupFixtureSubmodules();

        this.MakeFile("submodules/testrepo/README", "heyheyhey");
        this.MakeFile("submodules/testrepo/all_new.txt", "never seen before");

        var options = Options(
            GitDiffOptionFlags.IncludeIgnored | GitDiffOptionFlags.IncludeUntracked | GitDiffOptionFlags.IncludeUnmodified);

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expected);
    }

    [Fact]
    public void DirtySubmodule2()
    {
        string?[] expectedNone = [End];
        string?[] expectedDirty = [TestrepoDirtyPatch, End];

        this.SetupFixtureSubmodules();

        var options = Options(
            GitDiffOptionFlags.IncludeUntracked | GitDiffOptionFlags.ShowUntrackedContent
            | GitDiffOptionFlags.RecurseUntrackedDirectories | GitDiffOptionFlags.DisablePathSpecMatch,
            "testrepo");

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedNone);

        this.MakeFile("submodules/testrepo/README", "heyheyhey");
        this.MakeFile("submodules/testrepo/all_new.txt", "never seen before");

        var diff = GitDiff.IndexToWorkDir(this.Repo, null, options);
        CheckDiffPatches(diff, expectedDirty);

        var head = this.Repo.GetHeadTree();
        var diff2 = GitDiff.TreeToIndex(this.Repo, head, null, options);
        diff.Merge(diff2);

        CheckDiffPatches(diff, expectedDirty);

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedDirty);
    }

    [Fact]
    public void Submod2IndexToWd()
    {
        string?[] expected =
        [
            Skip, // .gitmodules
            Untracked, // not-submodule
            Untracked, // not
            SmChangedFilePatch,
            SmChangedHeadPatch,
            Untracked,
            Untracked, // sm_changed_head_
            SmChangedIndexPatch,
            SmChangedUntrackedFilePatch,
            SmMissingCommitsPatch,
            End
        ];

        this.SetupFixtureSubmod2();

        // bracket existing submodule with similarly named items
        this.MakeFile("submod2/sm_changed_head-", "hello");
        this.MakeFile("submod2/sm_changed_head_", "hello");

        var options = Options(GitDiffOptionFlags.IncludeUntracked);

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expected);
    }

    [Fact]
    public void Submod2HeadToIndex()
    {
        string?[] expected =
        [
            Skip, // .gitmodules
            "diff --git a/sm_added_and_uncommited b/sm_added_and_uncommited\nnew file mode 160000\nindex 0000000..4800958\n--- /dev/null\n+++ b/sm_added_and_uncommited\n@@ -0,0 +1 @@\n+Subproject commit 480095882d281ed676fe5b863569520e54a7d5c0\n",
            End
        ];

        this.SetupFixtureSubmod2();

        var head = this.Repo.GetHeadTree();
        var options = Options(GitDiffOptionFlags.IncludeUntracked);

        CheckDiffPatches(GitDiff.TreeToIndex(this.Repo, head, null, options), expected);
    }

    // Setting a submodule's ignore option isn't available yet: it writes the setting to .gitmodules
    private void SetIgnore(string name, string value)
    {
        using var mods = GitConfig.OpenOnDisk(Path.Combine(this.Repo.WorkingDirectory!, ".gitmodules"));
        mods.Set($"submodule.{name}.ignore", value);
    }

    [Fact]
    public void InvalidCache()
    {
        const string SmPath = "sm_changed_head";

        string?[] expectedBaseline = [SmChangedHeadPatch, End];
        string?[] expectedUnchanged = [End];
        string?[] expectedDirty =
        [
            "diff --git a/sm_changed_head b/sm_changed_head\nindex 3d9386c..3d9386c 160000\n--- a/sm_changed_head\n+++ b/sm_changed_head\n@@ -1 +1 @@\n-Subproject commit 3d9386c507f6b093471a3e324085657a3c2b4247\n+Subproject commit 3d9386c507f6b093471a3e324085657a3c2b4247-dirty\n",
            End
        ];
        string?[] expectedMoved =
        [
            "diff --git a/sm_changed_head b/sm_changed_head\nindex 3d9386c..7002348 160000\n--- a/sm_changed_head\n+++ b/sm_changed_head\n@@ -1 +1 @@\n-Subproject commit 3d9386c507f6b093471a3e324085657a3c2b4247\n+Subproject commit 700234833f6ccc20d744b238612646be071acaae\n",
            End
        ];
        string?[] expectedMovedDirty =
        [
            "diff --git a/sm_changed_head b/sm_changed_head\nindex 3d9386c..7002348 160000\n--- a/sm_changed_head\n+++ b/sm_changed_head\n@@ -1 +1 @@\n-Subproject commit 3d9386c507f6b093471a3e324085657a3c2b4247\n+Subproject commit 700234833f6ccc20d744b238612646be071acaae-dirty\n",
            End
        ];

        this.SetupFixtureSubmod2();

        var options = Options(GitDiffOptionFlags.IncludeUntracked, SmPath);

        // baseline
        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedBaseline);

        // update index with new HEAD
        var sm = this.Repo.Submodules.Lookup(SmPath);
        sm.AddToIndex(true);

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedUnchanged);

        // create untracked file in submodule working directory
        this.MakeFile("submod2/sm_changed_head/new_around_here", "hello");
        this.SetIgnore(sm.Name, "none");

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedDirty);

        this.SetIgnore(sm.Name, "untracked");

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedUnchanged);

        // modify tracked file in submodule working directory
        this.AppendFile("submod2/sm_changed_head/file_to_modify", "\nmore stuff\n");

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedDirty);

        sm = this.Repo.Submodules.Lookup(SmPath);

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedDirty);

        this.SetIgnore(sm.Name, "dirty");

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedUnchanged);

        // add file to index in submodule
        using var smrepo = sm.Open();
        var smindex = smrepo.Index;
        smindex.AddByPath("file_to_modify");

        this.SetIgnore(sm.Name, "untracked");

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedDirty);

        this.SetIgnore(sm.Name, "dirty");

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedUnchanged);

        // commit changed index of submodule
        CommitFromIndex(smrepo, 1372350000, "Move it");

        this.SetIgnore(sm.Name, "dirty");

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedMoved);

        this.SetIgnore(sm.Name, "all");

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedUnchanged);

        this.SetIgnore(sm.Name, "none");

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedMovedDirty);

        File.Delete(this.R("submod2/sm_changed_head/new_around_here"));

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedMoved);
    }

    // Commit the index with the default signature
    private static void CommitFromIndex(GitRepository repo, long time, string message)
    {
        var tree = repo.Index.WriteTree();
        repo.Index.Write();

        var sig = new GitSignature("Libgit2 Tester", "libgit2-test@github.com", DateTimeOffset.FromUnixTimeSeconds(time));

        GitObjectID[] parents = repo.GetHead() is { } head ? [head.DirectTarget] : [];

        repo.CreateCommitInternal(Constants.GitHeadFile, sig, sig, message, null, in tree, parents, true);
    }

    [Fact]
    public void DiffIgnoreOptions()
    {
        string?[] expectedNormal =
        [
            Skip, // .gitmodules
            Untracked, // not-submodule
            Untracked, // not
            SmChangedFilePatch,
            SmChangedHeadPatch,
            SmChangedIndexPatch,
            SmChangedUntrackedFilePatch,
            SmMissingCommitsPatch,
            End
        ];
        string?[] expectedIgnoreAll =
        [
            Skip, // .gitmodules
            Untracked, // not-submodule
            Untracked, // not
            End
        ];
        string?[] expectedIgnoreDirty =
        [
            Skip, // .gitmodules
            Untracked, // not-submodule
            Untracked, // not
            SmChangedHeadPatch,
            SmMissingCommitsPatch,
            End
        ];

        this.SetupFixtureSubmod2();

        var options = Options(GitDiffOptionFlags.IncludeUntracked);

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedNormal);

        options.Flags |= GitDiffOptionFlags.IgnoreSubmodules;

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedIgnoreAll);

        options.Flags &= ~GitDiffOptionFlags.IgnoreSubmodules;
        options.IgnoreSubmodules = GitSubmoduleIgnoreType.All;

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedIgnoreAll);

        options.IgnoreSubmodules = GitSubmoduleIgnoreType.Dirty;

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedIgnoreDirty);

        options.IgnoreSubmodules = 0;
        var config = this.Repo.Config;
        config.Set("diff.ignoreSubmodules", false);

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedNormal);

        config.Set("diff.ignoreSubmodules", true);

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedIgnoreAll);

        config.Set("diff.ignoreSubmodules", "none");

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedNormal);

        config.Set("diff.ignoreSubmodules", "dirty");

        CheckDiffPatches(GitDiff.IndexToWorkDir(this.Repo, null, options), expectedIgnoreDirty);
    }

    [Fact]
    public void SkipsEmptyIncludesUsed()
    {
        // Git skips a new, empty repository inside another repository when diffing (untracked directories auto-ignore
        // ".git" entries), but a repository that has a commit shows as an untracked directory. Check that this works.
        this.InitSandbox("empty_standard_repo");

        var options = new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeIgnored | GitDiffOptionFlags.IncludeUntracked };

        var expects = ForEach(GitDiff.IndexToWorkDir(this.Repo, null, options));
        Assert.Equal(0, expects.Files);

        GitRepository.InitRepository(this.R("empty_standard_repo/subrepo"), false).Dispose();

        expects = ForEach(GitDiff.IndexToWorkDir(this.Repo, null, options));
        Assert.Equal(1, expects.Files);
        Assert.Equal(1, expects[GitDeltaType.Ignored]);

        this.MakeFile("empty_standard_repo/subrepo/README.txt", "hello\n");

        expects = ForEach(GitDiff.IndexToWorkDir(this.Repo, null, options));
        Assert.Equal(1, expects.Files);
        Assert.Equal(1, expects[GitDeltaType.Untracked]);
    }

    private static void EnsureSubmodulesFound(GitRepository repo, params string[] paths)
    {
        var diff = GitDiff.IndexToWorkDir(repo, null, new GitDiffOptions { Pathspec = paths });

        Assert.Equal(paths.Length, diff.Count);

        for (int i = 0; i < paths.Length; i++)
        {
            // The given path is returned without trailing slashes
            Assert.Equal(paths[i].TrimEnd('/'), diff[i].NewFile.Path);
        }
    }

    [Fact]
    public void CanBeIdentifiedByTrailingSlashInPathspec()
    {
        this.SetupFixtureSubmod2();

        EnsureSubmodulesFound(this.Repo, "sm_changed_head");
        EnsureSubmodulesFound(this.Repo, "sm_changed_head/");
        EnsureSubmodulesFound(this.Repo, "sm_changed_head", "sm_changed_index");
        EnsureSubmodulesFound(this.Repo, "sm_changed_head/", "sm_changed_index/");
    }

    [Fact]
    public void WorkDirSubmodules()
    {
        // Like "git diff 873585b94bdeabccea991ea5e3ec1a277895b698"
        this.SetupFixtureSubmod2();

        var a = ResolveCommitToTree(this.Repo, "873585b94bdeabccea991ea5e3ec1a277895b698");

        var options = new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeUntracked | GitDiffOptionFlags.IncludeIgnored
                    | GitDiffOptionFlags.RecurseUntrackedDirectories | GitDiffOptionFlags.ShowUntrackedContent
        };

        var expects = ForEach(GitDiff.TreeToWorkDir(this.Repo, a, options));

        // "git diff 873585" lists M .gitmodules, A just_a_dir/contents, A just_a_file, A sm_added_and_uncommited,
        // A sm_changed_file, A sm_changed_head, A sm_changed_index, A sm_changed_untracked_file, M sm_missing_commits
        // and A sm_unchanged. Added entries appear as untracked items in a workdir-versus-index diff. The two extra
        // untracked entries, "not" and "not-submodule", bring the total to the 12 files reported here.
        AssertCounts(expects, 12, modified: 2, untracked: 10);

        // The following numbers match "git diff 873585" exactly
        AssertLines(expects, hunks: 9, lines: 33, context: 2, adds: 30, dels: 1);
    }
}
