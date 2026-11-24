using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Merge;
using SharpGit2.Managed.Revert;
using SharpGit2.Managed.Tests.Merge;

using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Revert;

/// <summary>
/// Reverts in the working directory, plus tests of bare and unborn repositories, a locked index, uncommitted
/// changes, and a canceled checkout.
/// </summary>
/// <remarks>
/// The tests look up the <c>.git/REVERT_HEAD</c> reference instead of the file: it's written through the refdb,
/// which also works with reftable.
/// </remarks>
public class RevertWorkdirTests : SharpGit2RepositoryTestBase
{
    private const string TestRepoPath = "revert";

    private static readonly GitSignature Reverter = new("Reverter", "reverter@example.org", DateTimeOffset.UtcNow);

    public RevertWorkdirTests()
    {
        this.InitSandbox(nameof(RevertWorkdirTests), null, TestRepoPath);

        // The user's merge.conflictstyle must not interfere
        this.Repository.Config.Set("merge.conflictstyle", "merge");
    }

    private GitRepository Repo => this.Repository!;

    private GitCommit Commit(string hex) => this.Repo.Objects.LookupCommit(GitObjectID.Parse(hex, GitObjectIDType.SHA1));

    private GitCommit HeadCommit => (GitCommit)this.Repo.GetHead()!.Peel(GitObjectType.Commit);

    private GitCommit ResetHard(GitCommit commit)
    {
        this.Repo.Reset(commit, GitResetType.Hard);
        return commit;
    }

    private GitCommit ResetHard(string hex) => this.ResetHard(this.Commit(hex));

    private string GitPath(string name) => Path.Join(this.Repo.RepositoryPath, name);

    private string WorkdirPath(string name) => Path.Join(this.Repo.WorkingDirectory!, name);

    private bool HasRevertHead => this.Repo.References.TryLookup("REVERT_HEAD", out _);

    private void AssertNoRevertState()
    {
        Assert.False(this.HasRevertHead);
        Assert.False(File.Exists(this.GitPath("MERGE_MSG")));
    }

    /// <summary>Commits the index on HEAD, with <paramref name="parent"/> as the parent.</summary>
    private void CommitIndex(GitCommit parent)
    {
        var tree = this.Repo.Objects.LookupTree(this.Repo.Index.WriteTree(this.Repo));
        this.Repo.Commits.Create(Reverter, Reverter, "Reverted!", tree,
            new GitCommitCreateOptions { UpdateReference = "HEAD" }, parent);
    }

    private static GitMergeOptions RenameOptions()
    {
        var options = new GitMergeOptions { RenameThreshold = 50 };
        options.Flags |= GitMergeFlags.FindRenames;
        return options;
    }

    // Expected result of: git reset --hard 72333f47d4e83616630ff3b0ffe4c0faebcc3c45,
    // then git revert --no-commit d1d403d22cbe24592d725f442835cf46fe60c8ac
    [Fact]
    public void Automerge()
    {
        this.ResetHard("72333f47d4e83616630ff3b0ffe4c0faebcc3c45");

        Assert.True(this.Repo.Revert(this.Commit("d1d403d22cbe24592d725f442835cf46fe60c8ac")));

        AssertIndex(this.Repo.Index,
            E(100644, "caf99de3a49827117bb66721010eac461b06a80c", 0, "file1.txt"),
            E(100644, "0ab09ea6d4c3634bdf6c221626d8b6f7dd890767", 0, "file2.txt"),
            E(100644, "f4e107c230d08a60fb419d19869f1f282b272d9c", 0, "file3.txt"),
            E(100644, "0f5bfcf58c558d865da6be0281d7795993646cee", 0, "file6.txt"));
    }

    /* git revert --no-commit 72333f47d4e83616630ff3b0ffe4c0faebcc3c45 */
    [Fact]
    public void Conflicts()
    {
        this.ResetHard(this.HeadCommit);

        Assert.True(this.Repo.Revert(this.Commit("72333f47d4e83616630ff3b0ffe4c0faebcc3c45")));

        Assert.True(this.HasRevertHead);

        AssertIndex(this.Repo.Index,
            E(100644, "7731926a337c4eaba1e2187d90ebfa0a93659382", 1, "file1.txt"),
            E(100644, "4b8fcff56437e60f58e9a6bc630dd242ebf6ea2c", 2, "file1.txt"),
            E(100644, "3a3ef367eaf3fe79effbfb0a56b269c04c2b59fe", 3, "file1.txt"),
            E(100644, "0ab09ea6d4c3634bdf6c221626d8b6f7dd890767", 0, "file2.txt"),
            E(100644, "f4e107c230d08a60fb419d19869f1f282b272d9c", 0, "file3.txt"),
            E(100644, "0f5bfcf58c558d865da6be0281d7795993646cee", 0, "file6.txt"));

        Assert.Equal(
            "!File one!\n" +
            "!File one!\n" +
            "File one!\n" +
            "File one\n" +
            "File one\n" +
            "File one\n" +
            "File one\n" +
            "File one\n" +
            "File one\n" +
            "File one\n" +
            "<<<<<<< HEAD\n" +
            "File one!\n" +
            "!File one!\n" +
            "!File one!\n" +
            "!File one!\n" +
            "=======\n" +
            "File one\n" +
            "File one\n" +
            "File one\n" +
            "File one\n" +
            ">>>>>>> parent of 72333f4... automergeable changes\n",
            File.ReadAllText(this.WorkdirPath("file1.txt")));

        Assert.True(File.Exists(this.GitPath("MERGE_MSG")));
        Assert.Equal(
            "Revert \"automergeable changes\"\n" +
            "\n" +
            "This reverts commit 72333f47d4e83616630ff3b0ffe4c0faebcc3c45.\n" +
            "\n" +
            "#Conflicts:\n" +
            "#\tfile1.txt\n",
            File.ReadAllText(this.GitPath("MERGE_MSG")));
    }

    // Expected result of: git reset --hard 39467716290f6df775a91cdb9a4eb39295018145,
    // then git revert --no-commit ebb03002cee5d66c7732dd06241119fe72ab96a5
    [Fact]
    public void Orphan()
    {
        this.ResetHard("39467716290f6df775a91cdb9a4eb39295018145");

        Assert.True(this.Repo.Revert(this.Commit("ebb03002cee5d66c7732dd06241119fe72ab96a5")));

        AssertIndex(this.Repo.Index,
            E(100644, "296a6d3be1dff05c5d1f631d2459389fa7b619eb", 0, "file-mainline.txt"));
    }

    // Reverting the same commit twice, where the first revert applies cleanly:
    // 1. git revert 2d440f2
    // 2. git revert 2d440f2
    [Fact]
    public void Again()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "7731926a337c4eaba1e2187d90ebfa0a93659382", 0, "file1.txt"),
            E(100644, "0ab09ea6d4c3634bdf6c221626d8b6f7dd890767", 0, "file2.txt"),
            E(100644, "f4e107c230d08a60fb419d19869f1f282b272d9c", 0, "file3.txt"),
            E(100644, "0f5bfcf58c558d865da6be0281d7795993646cee", 0, "file6.txt"),
        ];

        var origHead = this.ResetHard(this.HeadCommit);

        Assert.True(this.Repo.Revert(origHead));
        AssertIndex(this.Repo.Index, mergeIndexEntries);

        this.CommitIndex(origHead);

        Assert.True(this.Repo.Revert(origHead));
        AssertIndex(this.Repo.Index, mergeIndexEntries);
    }

    // Expected result of: git reset --hard 72333f47d4e83616630ff3b0ffe4c0faebcc3c45,
    // then git revert --no-commit d1d403d22cbe24592d725f442835cf46fe60c8ac
    [Fact]
    public void AgainAfterAutomerge()
    {
        var head = this.ResetHard("72333f47d4e83616630ff3b0ffe4c0faebcc3c45");
        var commit = this.Commit("d1d403d22cbe24592d725f442835cf46fe60c8ac");

        Assert.True(this.Repo.Revert(commit));

        AssertIndex(this.Repo.Index,
            E(100644, "caf99de3a49827117bb66721010eac461b06a80c", 0, "file1.txt"),
            E(100644, "0ab09ea6d4c3634bdf6c221626d8b6f7dd890767", 0, "file2.txt"),
            E(100644, "f4e107c230d08a60fb419d19869f1f282b272d9c", 0, "file3.txt"),
            E(100644, "0f5bfcf58c558d865da6be0281d7795993646cee", 0, "file6.txt"));

        this.CommitIndex(head);

        Assert.True(this.Repo.Revert(commit));

        AssertIndex(this.Repo.Index,
            E(100644, "3a3ef367eaf3fe79effbfb0a56b269c04c2b59fe", 1, "file1.txt"),
            E(100644, "caf99de3a49827117bb66721010eac461b06a80c", 2, "file1.txt"),
            E(100644, "747726e021bc5f44b86de60e3032fd6f9f1b8383", 3, "file1.txt"),
            E(100644, "0ab09ea6d4c3634bdf6c221626d8b6f7dd890767", 0, "file2.txt"),
            E(100644, "f4e107c230d08a60fb419d19869f1f282b272d9c", 0, "file3.txt"),
            E(100644, "0f5bfcf58c558d865da6be0281d7795993646cee", 0, "file6.txt"));
    }

    // Reverting the same commit twice, where the first revert applies cleanly:
    // 1. git revert 2d440f2
    // 2. git revert 2d440f2
    [Fact]
    public void AgainAfterEdit()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "3721552e06c4bdc7d478e0674e6304888545d5fd", 0, "file1.txt"),
            E(100644, "0ab09ea6d4c3634bdf6c221626d8b6f7dd890767", 0, "file2.txt"),
            E(100644, "f4e107c230d08a60fb419d19869f1f282b272d9c", 0, "file3.txt"),
            E(100644, "0f5bfcf58c558d865da6be0281d7795993646cee", 0, "file6.txt"),
        ];

        var origHead = this.ResetHard("399fb3aba3d9d13f7d40a9254ce4402067ef3149");
        var commit = this.Commit("2d440f2b3147d3dc7ad1085813478d6d869d5a4d");

        Assert.True(this.Repo.Revert(commit));
        AssertIndex(this.Repo.Index, mergeIndexEntries);

        this.CommitIndex(origHead);

        Assert.True(this.Repo.Revert(commit));
        AssertIndex(this.Repo.Index, mergeIndexEntries);
    }

    // Reverting the same commit twice, where the first revert applies cleanly:
    // git reset --hard 75ec9929465623f17ff3ad68c0438ea56faba815,
    // then git revert 97e52d5e81f541080cd6b92829fb85bc4d81d90b
    [Fact]
    public void AgainAfterEditTwo()
    {
        this.Repo.Config.Set("core.autocrlf", false);

        this.ResetHard("75ec9929465623f17ff3ad68c0438ea56faba815");

        Assert.True(this.Repo.Revert(this.Commit("97e52d5e81f541080cd6b92829fb85bc4d81d90b")));

        AssertIndex(this.Repo.Index,
            E(100644, "a8c86221b400b836010567cc3593db6e96c1a83a", 1, "file.txt"),
            E(100644, "46ff0854663aeb2182b9838c8da68e33ac23bc1e", 2, "file.txt"),
            E(100644, "21a96a98ed84d45866e1de6e266fd3a61a4ae9dc", 3, "file.txt"));

        Assert.Equal(
            "a\n" +
            "<<<<<<< HEAD\n" +
            "=======\n" +
            "a\n" +
            ">>>>>>> parent of 97e52d5... Revert me\n" +
            "a\n" +
            "a\n" +
            "a\n" +
            "a\n" +
            "ab",
            File.ReadAllText(this.WorkdirPath("file.txt")));
    }

    // Expected result of: git reset --hard 72333f47d4e83616630ff3b0ffe4c0faebcc3c45,
    // then git revert --no-commit d1d403d22cbe24592d725f442835cf46fe60c8ac
    [Fact]
    public void ConflictUseOurs()
    {
        MergeIndexEntry[] entries =
        [
            E(100644, "caf99de3a49827117bb66721010eac461b06a80c", 0, "file1.txt"),
            E(100644, "0ab09ea6d4c3634bdf6c221626d8b6f7dd890767", 0, "file2.txt"),
            E(100644, "f4e107c230d08a60fb419d19869f1f282b272d9c", 0, "file3.txt"),
            E(100644, "0f5bfcf58c558d865da6be0281d7795993646cee", 0, "file6.txt"),
        ];

        var opts = new GitRevertOptions
        {
            CheckoutOptions = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.UseOurs },
        };

        this.ResetHard("72333f47d4e83616630ff3b0ffe4c0faebcc3c45");

        Assert.True(this.Repo.Revert(this.Commit("d1d403d22cbe24592d725f442835cf46fe60c8ac"), opts));

        AssertIndex(this.Repo.Index, entries);
        AssertWorkdir(this.Repo, entries);
    }

    // Expected result of: git reset --hard cef56612d71a6af8d8015691e4865f7fece905b5,
    // then git revert --no-commit 55568c8de5322ff9a95d72747a239cdb64a19965
    [Fact]
    public void Rename1Of2()
    {
        var opts = new GitRevertOptions { MergeOptions = RenameOptions() };

        this.ResetHard("cef56612d71a6af8d8015691e4865f7fece905b5");

        Assert.True(this.Repo.Revert(this.Commit("55568c8de5322ff9a95d72747a239cdb64a19965"), opts));

        AssertIndex(this.Repo.Index,
            E(100644, "747726e021bc5f44b86de60e3032fd6f9f1b8383", 0, "file1.txt"),
            E(100644, "0ab09ea6d4c3634bdf6c221626d8b6f7dd890767", 0, "file2.txt"),
            E(100644, "f4e107c230d08a60fb419d19869f1f282b272d9c", 0, "file3.txt"),
            E(100644, "55acf326a69f0aab7a974ec53ffa55a50bcac14e", 3, "file4.txt"),
            E(100644, "55acf326a69f0aab7a974ec53ffa55a50bcac14e", 1, "file5.txt"),
            E(100644, "0f5bfcf58c558d865da6be0281d7795993646cee", 2, "file6.txt"));
    }

    // Expected result of: git reset --hard 55568c8de5322ff9a95d72747a239cdb64a19965,
    // then git revert --no-commit HEAD~1
    [Fact]
    public void Rename()
    {
        var opts = new GitRevertOptions { MergeOptions = RenameOptions() };

        this.ResetHard("55568c8de5322ff9a95d72747a239cdb64a19965");

        Assert.True(this.Repo.Revert(this.Commit("0aa8c7e40d342fff78d60b29a4ba8e993ed79c51"), opts));

        AssertIndex(this.Repo.Index,
            E(100644, "55acf326a69f0aab7a974ec53ffa55a50bcac14e", 1, "file4.txt"),
            E(100644, "55acf326a69f0aab7a974ec53ffa55a50bcac14e", 2, "file5.txt"));
        AssertNames(this.Repo.Index, N("file4.txt", "file5.txt", ""));
    }

    /* git revert --no-commit HEAD */
    [Fact]
    public void Head()
    {
        MergeIndexEntry[] entries =
        [
            E(100644, "7731926a337c4eaba1e2187d90ebfa0a93659382", 0, "file1.txt"),
            E(100644, "0ab09ea6d4c3634bdf6c221626d8b6f7dd890767", 0, "file2.txt"),
            E(100644, "f4e107c230d08a60fb419d19869f1f282b272d9c", 0, "file3.txt"),
            E(100644, "0f5bfcf58c558d865da6be0281d7795993646cee", 0, "file6.txt"),
        ];

        // HEAD is 2d440f2b3147d3dc7ad1085813478d6d869d5a4d
        var commit = this.ResetHard(this.HeadCommit);

        Assert.True(this.Repo.Revert(commit));

        AssertIndex(this.Repo.Index, entries);
        AssertWorkdir(this.Repo, entries);
    }

    [Fact]
    public void NonMergeFailsMainlineSpecified()
    {
        Assert.Throws<GitRevertException>(() => this.Repo.Revert(this.HeadCommit, new GitRevertOptions { Mainline = 1 }));
        this.AssertNoRevertState();
    }

    /* git reset --hard 5acdc74af27172ec491d213ee36cea7eb9ef2579
     * git revert HEAD */
    [Fact]
    public void MergeFailsWithoutMainlineSpecified()
    {
        var head = this.ResetHard("5acdc74af27172ec491d213ee36cea7eb9ef2579");

        Assert.Throws<GitRevertException>(() => this.Repo.Revert(head));
        this.AssertNoRevertState();
    }

    // Expected result of: git reset --hard 5acdc74af27172ec491d213ee36cea7eb9ef2579,
    // then git revert HEAD -m1 --no-commit
    [Fact]
    public void MergeFirstParent()
    {
        var head = this.ResetHard("5acdc74af27172ec491d213ee36cea7eb9ef2579");

        Assert.True(this.Repo.Revert(head, new GitRevertOptions { Mainline = 1 }));

        AssertIndex(this.Repo.Index,
            E(100644, "296a6d3be1dff05c5d1f631d2459389fa7b619eb", 0, "file-mainline.txt"),
            E(100644, "0cdb66192ee192f70f891f05a47636057420e871", 0, "file1.txt"),
            E(100644, "73ec36fa120f8066963a0bc9105bb273dbd903d7", 0, "file2.txt"));
    }

    [Fact]
    public void MergeSecondParent()
    {
        var head = this.ResetHard("5acdc74af27172ec491d213ee36cea7eb9ef2579");

        Assert.True(this.Repo.Revert(head, new GitRevertOptions { Mainline = 2 }));

        AssertIndex(this.Repo.Index,
            E(100644, "33c6fd981c49a2abf2971482089350bfc5cda8ea", 0, "file-branch.txt"),
            E(100644, "0cdb66192ee192f70f891f05a47636057420e871", 0, "file1.txt"),
            E(100644, "73ec36fa120f8066963a0bc9105bb273dbd903d7", 0, "file2.txt"));
    }

    // The tests from here on cover cases beyond the basic cherry-picks

    [Fact]
    public void BareRepositoryFails()
    {
        using var bare = GitRepository.InitRepository(Path.Join(this.SandboxPath, "bare.git"), true);

        var e = Assert.Throws<GitBareRepositoryException>(() => bare.Revert(this.HeadCommit));
        Assert.Equal("cannot revert. This operation is not allowed against bare repositories.", e.Message);
    }

    [Fact]
    public void UnbornHeadFails()
    {
        var commit = this.HeadCommit;
        this.Repo.References.Create("HEAD", "refs/heads/unborn", true);

        var e = Assert.Throws<GitUnbornBranchException>(() => this.Repo.Revert(commit));
        Assert.Equal("reference 'refs/heads/unborn' not found", e.Message);
        this.AssertNoRevertState();
    }

    [Fact]
    public void LockedIndexFails()
    {
        this.ResetHard("72333f47d4e83616630ff3b0ffe4c0faebcc3c45");
        File.WriteAllText(this.GitPath("index.lock"), "");

        Assert.Throws<GitIndexLockedException>(() => this.Repo.Revert(this.Commit("d1d403d22cbe24592d725f442835cf46fe60c8ac")));

        this.AssertNoRevertState();
        Assert.True(File.Exists(this.GitPath("index.lock")));
    }

    [Fact]
    public void UncommittedChangesInTheWayFail()
    {
        this.ResetHard("72333f47d4e83616630ff3b0ffe4c0faebcc3c45");
        File.WriteAllText(this.WorkdirPath("file1.txt"), "local change\n");

        Assert.Throws<GitCheckoutConflictException>(() => this.Repo.Revert(this.Commit("d1d403d22cbe24592d725f442835cf46fe60c8ac")));

        this.AssertNoRevertState();
        Assert.Equal("local change\n", File.ReadAllText(this.WorkdirPath("file1.txt")));
    }

    [Fact]
    public void CanceledCheckoutReturnsFalse()
    {
        this.ResetHard("72333f47d4e83616630ff3b0ffe4c0faebcc3c45");
        string before = File.ReadAllText(this.WorkdirPath("file1.txt"));

        var opts = new GitRevertOptions
        {
            CheckoutOptions = new GitCheckoutOptions
            {
                NotifyFlags = GitCheckoutNotifyFlags.Updated,
                Notify = (_, _, _, _, _) => false,
            },
        };

        Assert.False(this.Repo.Revert(this.Commit("d1d403d22cbe24592d725f442835cf46fe60c8ac"), opts));

        this.AssertNoRevertState();
        Assert.Equal(before, File.ReadAllText(this.WorkdirPath("file1.txt")));
    }

    [Fact]
    public void OptionsAreNotChanged()
    {
        this.ResetHard(this.HeadCommit);

        var checkoutOptions = new GitCheckoutOptions();
        var opts = new GitRevertOptions { CheckoutOptions = checkoutOptions };

        Assert.True(this.Repo.Revert(this.Commit("72333f47d4e83616630ff3b0ffe4c0faebcc3c45"), opts));

        Assert.Same(checkoutOptions, opts.CheckoutOptions);
        Assert.Equal(GitCheckoutStrategy.Safe, checkoutOptions.Strategy);
        Assert.Null(checkoutOptions.OurLabel);
        Assert.Null(checkoutOptions.TheirLabel);
    }

    [Fact]
    public void IndexIsReloadedFirst()
    {
        // The cached index has a staged file, which would stop the revert (see GitMerge.CheckIndex)...
        var head = this.ResetHard("72333f47d4e83616630ff3b0ffe4c0faebcc3c45");
        File.WriteAllText(this.WorkdirPath("file9.txt"), "staged\n");
        this.Repo.Index.AddByPath("file9.txt");
        this.Repo.Index.Write();

        // ...but another handle resets the index on disk behind the repository's back
        using (var other = GitRepository.Open(this.Repo.WorkingDirectory!))
        {
            other.Reset(other.Objects.LookupCommit(in head.ObjectID), GitResetType.Hard);
        }

        Assert.True(this.Repo.Revert(this.Commit("d1d403d22cbe24592d725f442835cf46fe60c8ac")));

        Assert.False(this.Repo.Index.TryGetByPath("file9.txt", 0, out _));
    }
}
