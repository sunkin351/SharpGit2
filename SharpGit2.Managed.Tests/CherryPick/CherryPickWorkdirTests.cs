using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.CherryPick;
using SharpGit2.Managed.Merge;
using SharpGit2.Managed.Tests.Merge;

using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.CherryPick;

/// <summary>
/// Tests cherry-picking into the working directory, including bare and unborn repositories, a locked index, uncommitted
/// changes, and a canceled checkout.
/// </summary>
/// <remarks>
/// The CHERRY_PICK_HEAD reference is written through the reference database, so these tests look it up instead. This
/// also works with reftable.
/// </remarks>
public class CherryPickWorkdirTests : SharpGit2RepositoryTestBase
{
    private const string TestRepoPath = "cherrypick";

    private static readonly GitSignature Picker = new("Picker", "picker@example.org", DateTimeOffset.UtcNow);

    public CherryPickWorkdirTests()
    {
        this.InitSandbox(nameof(CherryPickWorkdirTests), null, TestRepoPath);
    }

    private GitRepository Repo => this.Repository!;

    private GitCommit Commit(string hex) => this.Repo.Objects.LookupCommit(GitObjectID.Parse(hex, GitObjectIDType.SHA1));

    private GitCommit ResetHard(string hex)
    {
        var head = this.Commit(hex);
        this.Repo.Reset(head, GitResetType.Hard);
        return head;
    }

    private string GitPath(string name) => Path.Join(this.Repo.RepositoryPath, name);

    private string WorkdirPath(string name) => Path.Join(this.Repo.WorkingDirectory!, name);

    private bool HasCherryPickHead => this.Repo.References.TryLookup("CHERRY_PICK_HEAD", out _);

    private void AssertNoCherryPickState()
    {
        Assert.False(this.HasCherryPickHead);
        Assert.False(File.Exists(this.GitPath("MERGE_MSG")));
    }

    private static GitMergeOptions RenameOptions()
    {
        var options = new GitMergeOptions { RenameThreshold = 50 };
        options.Flags |= GitMergeFlags.FindRenames;
        return options;
    }

    // Produces the state with these git commands:
    // git reset --hard d3d77487660ee3c0194ee01dc5eaf478782b1c7e
    // git cherry-pick cfc4f0999a8367568e049af4f72e452d40828a15
    // git cherry-pick 964ea3da044d9083181a88ba6701de9e35778bf4
    // git cherry-pick a43a050c588d4e92f11a6b139680923e9728477d
    [Fact]
    public void Automerge()
    {
        string[] cherryPickIds =
        [
            "cfc4f0999a8367568e049af4f72e452d40828a15",
            "964ea3da044d9083181a88ba6701de9e35778bf4",
            "a43a050c588d4e92f11a6b139680923e9728477d",
        ];

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "38c05a857e831a7e759d83778bfc85d003e21c45", 0, "file1.txt"),
            E(100644, "a661b5dec1004e2c62654ded3762370c27cf266b", 0, "file2.txt"),
            E(100644, "df6b290e0bd6a89b01d69f66687e8abf385283ca", 0, "file3.txt"),

            E(100644, "38c05a857e831a7e759d83778bfc85d003e21c45", 0, "file1.txt"),
            E(100644, "bd8fc3c59fb52d3c8b5907ace7defa5803f82419", 0, "file2.txt"),
            E(100644, "df6b290e0bd6a89b01d69f66687e8abf385283ca", 0, "file3.txt"),

            E(100644, "f06427bee380364bc7e0cb26a9245158e4726ce0", 0, "file1.txt"),
            E(100644, "bd8fc3c59fb52d3c8b5907ace7defa5803f82419", 0, "file2.txt"),
            E(100644, "df6b290e0bd6a89b01d69f66687e8abf385283ca", 0, "file3.txt"),
        ];

        string headId = "d3d77487660ee3c0194ee01dc5eaf478782b1c7e";

        for (int i = 0; i < 3; ++i)
        {
            var head = this.ResetHard(headId);

            Assert.True(this.Repo.CherryPick(this.Commit(cherryPickIds[i])));

            Assert.True(this.HasCherryPickHead);
            Assert.True(File.Exists(this.GitPath("MERGE_MSG")));

            var tree = this.Repo.Objects.LookupTree(this.Repo.Index.WriteTree(this.Repo));
            var picked = this.Repo.Commits.Create(Picker, Picker, "Cherry picked!", tree,
                new GitCommitCreateOptions { UpdateReference = "HEAD" }, head);

            AssertIndex(this.Repo.Index, mergeIndexEntries.AsSpan(i * 3, 3).ToArray());

            headId = picked.ToString();
        }
    }

    // Produces the state with these git commands:
    // git reset --hard cfc4f0999a8367568e049af4f72e452d40828a15
    // git cherry-pick a43a050c588d4e92f11a6b139680923e9728477d
    [Fact]
    public void EmptyResult()
    {
        // Create an untracked file that should not conflict
        File.WriteAllText(this.WorkdirPath("file4.txt"), "");
        Assert.True(File.Exists(this.WorkdirPath("file4.txt")));

        this.ResetHard("cfc4f0999a8367568e049af4f72e452d40828a15");

        Assert.True(this.Repo.CherryPick(this.Commit("a43a050c588d4e92f11a6b139680923e9728477d")));

        // The result tree stays the same, since the change is already present on HEAD
        AssertIndex(this.Repo.Index,
            E(100644, "19c5c7207054604b69c84d08a7571ef9672bb5c2", 0, "file1.txt"),
            E(100644, "a58ca3fee5eb68b11adc2703e5843f968c9dad1e", 0, "file2.txt"),
            E(100644, "28d9eb4208074ad1cc84e71ccc908b34573f05d2", 0, "file3.txt"));
    }

    // Produces the state with these git commands:
    // git reset --hard bafbf6912c09505ac60575cd43d3f2aba3bd84d8
    // git cherry-pick e9b63f3655b2ad80c0ff587389b5a9589a3a7110
    [Fact]
    public void Conflicts()
    {
        this.ResetHard("bafbf6912c09505ac60575cd43d3f2aba3bd84d8");

        Assert.True(this.Repo.CherryPick(this.Commit("e9b63f3655b2ad80c0ff587389b5a9589a3a7110")));

        Assert.True(this.HasCherryPickHead);
        Assert.True(File.Exists(this.GitPath("MERGE_MSG")));

        AssertIndex(this.Repo.Index,
            E(100644, "242e7977ba73637822ffb265b46004b9b0e5153b", 0, "file1.txt"),
            E(100644, "a58ca3fee5eb68b11adc2703e5843f968c9dad1e", 1, "file2.txt"),
            E(100644, "bd6ffc8c6c41f0f85ff9e3d61c9479516bac0024", 2, "file2.txt"),
            E(100644, "563f6473a3858f99b80e5f93c660512ed38e1e6f", 3, "file2.txt"),
            E(100644, "28d9eb4208074ad1cc84e71ccc908b34573f05d2", 1, "file3.txt"),
            E(100644, "1124c2c1ae07b26fded662d6c3f3631d9dc16f88", 2, "file3.txt"),
            E(100644, "e233b9ed408a95e9d4b65fec7fc34943a556deb2", 3, "file3.txt"));

        Assert.Equal(
            "Change all files\n" +
            "\n" +
            "#Conflicts:\n" +
            "#\tfile2.txt\n" +
            "#\tfile3.txt\n",
            File.ReadAllText(this.GitPath("MERGE_MSG")));

        Assert.Equal(
            "!File 2\n" +
            "File 2\n" +
            "File 2\n" +
            "File 2\n" +
            "File 2\n" +
            "File 2\n" +
            "File 2\n" +
            "File 2\n" +
            "File 2\n" +
            "File 2\n" +
            "File 2!!\n" +
            "File 2\n" +
            "File 2\n" +
            "File 2\n" +
            "<<<<<<< HEAD\n" +
            "File 2\n" +
            "=======\n" +
            "File 2!\n" +
            "File 2\n" +
            "File 2!\n" +
            ">>>>>>> e9b63f3... Change all files\n",
            File.ReadAllText(this.WorkdirPath("file2.txt")));

        Assert.Equal(
            "!File 3\n" +
            "File 3\n" +
            "File 3\n" +
            "File 3\n" +
            "File 3\n" +
            "File 3\n" +
            "File 3\n" +
            "File 3\n" +
            "File 3\n" +
            "File 3\n" +
            "File 3\n" +
            "File 3!!\n" +
            "File 3\n" +
            "File 3\n" +
            "File 3\n" +
            "<<<<<<< HEAD\n" +
            "=======\n" +
            "File 3!\n" +
            "File 3!\n" +
            ">>>>>>> e9b63f3... Change all files\n",
            File.ReadAllText(this.WorkdirPath("file3.txt")));
    }

    // Produces the state with these git commands:
    // git reset --hard bafbf6912c09505ac60575cd43d3f2aba3bd84d8
    // git cherry-pick -X ours e9b63f3655b2ad80c0ff587389b5a9589a3a7110
    [Fact]
    public void ConflictUseOurs()
    {
        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "242e7977ba73637822ffb265b46004b9b0e5153b", 0, "file1.txt"),
            E(100644, "a58ca3fee5eb68b11adc2703e5843f968c9dad1e", 1, "file2.txt"),
            E(100644, "bd6ffc8c6c41f0f85ff9e3d61c9479516bac0024", 2, "file2.txt"),
            E(100644, "563f6473a3858f99b80e5f93c660512ed38e1e6f", 3, "file2.txt"),
            E(100644, "28d9eb4208074ad1cc84e71ccc908b34573f05d2", 1, "file3.txt"),
            E(100644, "1124c2c1ae07b26fded662d6c3f3631d9dc16f88", 2, "file3.txt"),
            E(100644, "e233b9ed408a95e9d4b65fec7fc34943a556deb2", 3, "file3.txt"),
        ];

        MergeIndexEntry[] mergeFilesystemEntries =
        [
            E(100644, "242e7977ba73637822ffb265b46004b9b0e5153b", 0, "file1.txt"),
            E(100644, "bd6ffc8c6c41f0f85ff9e3d61c9479516bac0024", 0, "file2.txt"),
            E(100644, "1124c2c1ae07b26fded662d6c3f3631d9dc16f88", 0, "file3.txt"),
        ];

        // Leave the index in a conflicted state, but check out "ours" to the working directory
        var opts = new GitCherryPickOptions
        {
            CheckoutOptions = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.UseOurs },
            MergeOptions = new GitMergeOptions(),
        };

        var head = this.ResetHard("bafbf6912c09505ac60575cd43d3f2aba3bd84d8");
        var commit = this.Commit("e9b63f3655b2ad80c0ff587389b5a9589a3a7110");

        Assert.True(this.Repo.CherryPick(commit, opts));

        AssertIndex(this.Repo.Index, mergeIndexEntries);
        AssertWorkdir(this.Repo, mergeFilesystemEntries);

        // Resolve the conflicts in the index by taking "ours"
        opts.MergeOptions.FileFavor = GitMergeFileFavor.Ours;

        this.Repo.Reset(head, GitResetType.Hard);
        Assert.True(this.Repo.CherryPick(commit, opts));

        AssertIndex(this.Repo.Index, mergeFilesystemEntries);
        AssertWorkdir(this.Repo, mergeFilesystemEntries);
    }

    // Produces the state with these git commands:
    // git reset --hard cfc4f0999a8367568e049af4f72e452d40828a15
    // git cherry-pick 2a26c7e88b285613b302ba76712bc998863f3cbc
    [Fact]
    public void Rename()
    {
        var opts = new GitCherryPickOptions { MergeOptions = RenameOptions() };

        this.ResetHard("cfc4f0999a8367568e049af4f72e452d40828a15");

        Assert.True(this.Repo.CherryPick(this.Commit("2a26c7e88b285613b302ba76712bc998863f3cbc"), opts));

        AssertIndex(this.Repo.Index,
            E(100644, "19c5c7207054604b69c84d08a7571ef9672bb5c2", 0, "file1.txt"),
            E(100644, "a58ca3fee5eb68b11adc2703e5843f968c9dad1e", 0, "file2.txt"),
            E(100644, "28d9eb4208074ad1cc84e71ccc908b34573f05d2", 0, "file3.txt.renamed"));
    }

    // Produces the state with these git commands:
    // git reset --hard 44cd2ed2052c9c68f9a439d208e9614dc2a55c70
    // git cherry-pick 2a26c7e88b285613b302ba76712bc998863f3cbc
    [Fact]
    public void BothRenamed()
    {
        var opts = new GitCherryPickOptions { MergeOptions = RenameOptions() };

        this.ResetHard("44cd2ed2052c9c68f9a439d208e9614dc2a55c70");

        Assert.True(this.Repo.CherryPick(this.Commit("2a26c7e88b285613b302ba76712bc998863f3cbc"), opts));

        AssertIndex(this.Repo.Index,
            E(100644, "19c5c7207054604b69c84d08a7571ef9672bb5c2", 0, "file1.txt"),
            E(100644, "a58ca3fee5eb68b11adc2703e5843f968c9dad1e", 0, "file2.txt"),
            E(100644, "e233b9ed408a95e9d4b65fec7fc34943a556deb2", 1, "file3.txt"),
            E(100644, "e233b9ed408a95e9d4b65fec7fc34943a556deb2", 3, "file3.txt.renamed"),
            E(100644, "28d9eb4208074ad1cc84e71ccc908b34573f05d2", 2, "file3.txt.renamed_on_branch"));

        Assert.Equal(
            "Renamed file3.txt -> file3.txt.renamed\n" +
            "\n" +
            "#Conflicts:\n" +
            "#\tfile3.txt\n" +
            "#\tfile3.txt.renamed\n" +
            "#\tfile3.txt.renamed_on_branch\n",
            File.ReadAllText(this.GitPath("MERGE_MSG")));
    }

    [Fact]
    public void NonMergeFailsMainlineSpecified()
    {
        var commit = (GitCommit)this.Repo.GetHead()!.Peel(GitObjectType.Commit);

        Assert.Throws<GitCherryPickException>(() => this.Repo.CherryPick(commit, new GitCherryPickOptions { Mainline = 1 }));
        this.AssertNoCherryPickState();
    }

    // Produces the state with these git commands:
    // git reset --hard cfc4f0999a8367568e049af4f72e452d40828a15
    // git cherry-pick abe4603bc7cd5b8167a267e0e2418fd2348f8cff
    [Fact]
    public void MergeFailsWithoutMainlineSpecified()
    {
        this.ResetHard("cfc4f0999a8367568e049af4f72e452d40828a15");

        Assert.Throws<GitCherryPickException>(() => this.Repo.CherryPick(this.Commit("abe4603bc7cd5b8167a267e0e2418fd2348f8cff")));
        this.AssertNoCherryPickState();
    }

    // Produces the state with these git commands:
    // git reset --hard cfc4f0999a8367568e049af4f72e452d40828a15
    // git cherry-pick -m1 abe4603bc7cd5b8167a267e0e2418fd2348f8cff
    [Fact]
    public void MergeFirstParent()
    {
        this.ResetHard("cfc4f0999a8367568e049af4f72e452d40828a15");

        Assert.True(this.Repo.CherryPick(this.Commit("abe4603bc7cd5b8167a267e0e2418fd2348f8cff"),
            new GitCherryPickOptions { Mainline = 1 }));

        AssertIndex(this.Repo.Index,
            E(100644, "f90f9dcbdac2cce5cc166346160e19cb693ef4e8", 0, "file1.txt"),
            E(100644, "563f6473a3858f99b80e5f93c660512ed38e1e6f", 0, "file2.txt"),
            E(100644, "e233b9ed408a95e9d4b65fec7fc34943a556deb2", 0, "file3.txt"));
    }

    // Produces the state with these git commands:
    // git reset --hard cfc4f0999a8367568e049af4f72e452d40828a15
    // git cherry-pick -m2 abe4603bc7cd5b8167a267e0e2418fd2348f8cff
    [Fact]
    public void MergeSecondParent()
    {
        this.ResetHard("cfc4f0999a8367568e049af4f72e452d40828a15");

        Assert.True(this.Repo.CherryPick(this.Commit("abe4603bc7cd5b8167a267e0e2418fd2348f8cff"),
            new GitCherryPickOptions { Mainline = 2 }));

        AssertIndex(this.Repo.Index,
            E(100644, "487434cace79238a7091e2220611d4f20a765690", 0, "file1.txt"),
            E(100644, "e5183bfd18e3a0a691fadde2f0d5610b73282d31", 0, "file2.txt"),
            E(100644, "409a1bec58bf35348e8b62b72bb9c1f45cf5a587", 0, "file3.txt"));
    }

    // The tests from here on cover cases beyond the basic cherry-picks

    [Fact]
    public void BareRepositoryFails()
    {
        using var bare = GitRepository.InitRepository(Path.Join(this.SandboxPath, "bare.git"), true);

        var e = Assert.Throws<GitBareRepositoryException>(() =>
            bare.CherryPick(this.Commit("cfc4f0999a8367568e049af4f72e452d40828a15")));
        Assert.Equal("cannot cherry-pick. This operation is not allowed against bare repositories.", e.Message);
    }

    [Fact]
    public void UnbornHeadFails()
    {
        this.Repo.References.Create("HEAD", "refs/heads/unborn", true);

        var e = Assert.Throws<GitUnbornBranchException>(() =>
            this.Repo.CherryPick(this.Commit("cfc4f0999a8367568e049af4f72e452d40828a15")));
        Assert.Equal("reference 'refs/heads/unborn' not found", e.Message);
        this.AssertNoCherryPickState();
    }

    [Fact]
    public void LockedIndexFails()
    {
        this.ResetHard("d3d77487660ee3c0194ee01dc5eaf478782b1c7e");
        File.WriteAllText(this.GitPath("index.lock"), "");

        Assert.Throws<GitIndexLockedException>(() =>
            this.Repo.CherryPick(this.Commit("cfc4f0999a8367568e049af4f72e452d40828a15")));

        this.AssertNoCherryPickState();
        Assert.True(File.Exists(this.GitPath("index.lock")));
    }

    [Fact]
    public void UncommittedChangesInTheWayFail()
    {
        this.ResetHard("bafbf6912c09505ac60575cd43d3f2aba3bd84d8");
        File.WriteAllText(this.WorkdirPath("file1.txt"), "local change\n");

        Assert.Throws<GitCheckoutConflictException>(() =>
            this.Repo.CherryPick(this.Commit("e9b63f3655b2ad80c0ff587389b5a9589a3a7110")));

        this.AssertNoCherryPickState();
        Assert.Equal("local change\n", File.ReadAllText(this.WorkdirPath("file1.txt")));
    }

    [Fact]
    public void CanceledCheckoutReturnsFalse()
    {
        this.ResetHard("d3d77487660ee3c0194ee01dc5eaf478782b1c7e");
        string before = File.ReadAllText(this.WorkdirPath("file2.txt"));

        var opts = new GitCherryPickOptions
        {
            CheckoutOptions = new GitCheckoutOptions
            {
                NotifyFlags = GitCheckoutNotifyFlags.Updated,
                Notify = (_, _, _, _, _) => false,
            },
        };

        Assert.False(this.Repo.CherryPick(this.Commit("cfc4f0999a8367568e049af4f72e452d40828a15"), opts));

        this.AssertNoCherryPickState();
        Assert.Equal(before, File.ReadAllText(this.WorkdirPath("file2.txt")));
    }

    [Fact]
    public void OptionsAreNotChanged()
    {
        this.ResetHard("bafbf6912c09505ac60575cd43d3f2aba3bd84d8");

        var checkoutOptions = new GitCheckoutOptions();
        var opts = new GitCherryPickOptions { CheckoutOptions = checkoutOptions };

        Assert.True(this.Repo.CherryPick(this.Commit("e9b63f3655b2ad80c0ff587389b5a9589a3a7110"), opts));

        Assert.Same(checkoutOptions, opts.CheckoutOptions);
        Assert.Equal(GitCheckoutStrategy.Safe, checkoutOptions.Strategy);
        Assert.Null(checkoutOptions.OurLabel);
        Assert.Null(checkoutOptions.TheirLabel);
    }

    [Fact]
    public void IndexIsReloadedFirst()
    {
        // The cached index has a staged file, which would stop the cherry-pick (see GitMerge.CheckIndex)...
        var head = this.ResetHard("d3d77487660ee3c0194ee01dc5eaf478782b1c7e");
        File.WriteAllText(this.WorkdirPath("file4.txt"), "staged\n");
        this.Repo.Index.AddByPath("file4.txt");
        this.Repo.Index.Write();

        // ...but another handle resets the index on disk behind the repository's back
        using (var other = GitRepository.Open(this.Repo.WorkingDirectory!))
        {
            other.Reset(other.Objects.LookupCommit(in head.ObjectID), GitResetType.Hard);
        }

        Assert.True(this.Repo.CherryPick(this.Commit("cfc4f0999a8367568e049af4f72e452d40828a15")));

        Assert.False(this.Repo.Index.TryGetByPath("file4.txt", 0, out _));
    }
}
