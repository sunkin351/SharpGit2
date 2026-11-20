using SharpGit2.Managed.Index;

namespace SharpGit2.Managed.Tests.Reset;

/// <summary>
/// Hard resets.
/// </summary>
public class ResetHardTests : ResetTestBase
{
    public ResetHardTests()
    {
        this.InitSandbox(nameof(ResetHardTests), null, "status");
    }

    private string WorkDir => this.Repo.WorkingDirectory!;

    // Compares strings, ignoring line endings
    private static bool StringEqualIgnoreEol(string expected, string actual)
    {
        return expected.Replace("\r", "").Replace("\n", "") == actual.Replace("\r", "").Replace("\n", "");
    }

    [Fact]
    public void ResettingRevertsModifiedFiles()
    {
        string[] files = ["current_file", "modified_file", "staged_new_file", "staged_changes_modified_file"];
        string[] before =
        [
            "current_file\n",
            "modified_file\nmodified_file\n",
            "staged_new_file\n",
            "staged_changes_modified_file\nstaged_changes_modified_file\nstaged_changes_modified_file\n"
        ];
        string?[] after = ["current_file\n", "modified_file\n", null, "staged_changes_modified_file\n"];

        for (int i = 0; i < 4; ++i)
        {
            Assert.Equal(before[i], File.ReadAllText(Path.Combine(this.WorkDir, files[i])));
        }

        this.Repo.Reset(this.RevParse("26a125e"), GitResetType.Hard);

        for (int i = 0; i < 4; ++i)
        {
            string path = Path.Combine(this.WorkDir, files[i]);

            if (after[i] is { } expected)
            {
                Assert.True(StringEqualIgnoreEol(expected, File.ReadAllText(path)));
            }
            else
            {
                Assert.False(Path.Exists(path));
            }
        }
    }

    [Fact]
    public void CannotResetInABareRepository()
    {
        using var bare = GitRepository.Open(Fixture("testrepo.git"));
        Assert.True(bare.IsBare);

        var target = bare.RevParseSingle(KnownCommitInBareRepo)!;

        Assert.Throws<GitBareRepositoryException>(() => bare.Reset(target, GitResetType.Hard));
    }

    // Creates an index entry
    private static void IndexEntryInit(GitIndex index, int side, in GitObjectID id)
    {
        var entry = new GitIndexEntry { Path = "conflicting_file", Mode = 0x81A4, Id = id };
        entry.Stage = side;

        index.Add(in entry);
    }

    // Creates an index with conflicted (unmerged) entries
    private void UnmergedIndexInit(GitIndex index, int entries)
    {
        const int WriteAncestor = 1, WriteOurs = 2, WriteTheirs = 4;

        File.WriteAllText(Path.Combine(this.WorkDir, "conflicting_file"), "conflicting file\n");

        if ((entries & WriteAncestor) != 0)
        {
            IndexEntryInit(index, 1, GitObjectID.Parse("452e4244b5d083ddf0460acf1ecc74db9dcfa11a"));
        }

        if ((entries & WriteOurs) != 0)
        {
            IndexEntryInit(index, 2, GitObjectID.Parse("32504b727382542f9f089e24fddac5e78533e96c"));
        }

        if ((entries & WriteTheirs) != 0)
        {
            IndexEntryInit(index, 3, GitObjectID.Parse("061d42a44cacde5726057b67558821d95db96f19"));
        }
    }

    [Fact]
    public void ResettingRevertsUnmerged()
    {
        // Every combination of conflict stages has the path cleaned up
        for (int entries = 1; entries < 8; entries++)
        {
            var index = this.Repo.Index;

            this.UnmergedIndexInit(index, entries);
            index.Write();

            this.Repo.Reset(this.RevParse("26a125e"), GitResetType.Hard);

            Assert.False(Path.Exists(Path.Combine(this.WorkDir, "conflicting_file")));
        }
    }

    [Fact]
    public void CleansUpMerge()
    {
        string gitDir = this.Repo.RepositoryPath!;

        string mergeHeadPath = Path.Combine(gitDir, "MERGE_HEAD");
        File.WriteAllText(mergeHeadPath, "beefbeefbeefbeefbeefbeefbeefbeefbeefbeef\n");

        string mergeMessagePath = Path.Combine(gitDir, "MERGE_MSG");
        File.WriteAllText(mergeMessagePath, "Merge commit 0017bd4ab1ec30440b17bae1680cff124ab5f1f6\n");

        string mergeModePath = Path.Combine(gitDir, "MERGE_MODE");
        File.WriteAllText(mergeModePath, "");

        string origHeadPath = Path.Combine(gitDir, "ORIG_HEAD");
        File.WriteAllText(origHeadPath, "0017bd4ab1ec30440b17bae1680cff124ab5f1f6");

        this.Repo.Reset(this.RevParse("0017bd4"), GitResetType.Hard);

        Assert.False(Path.Exists(mergeHeadPath));
        Assert.False(Path.Exists(mergeMessagePath));
        Assert.False(Path.Exists(mergeModePath));

        Assert.True(Path.Exists(origHeadPath));
        File.Delete(origHeadPath);
    }

    [Fact]
    public void ReflogIsCorrect()
    {
        string expectedMessage = "commit: Add a file which name should appear before the "
                                 + "\"subdir/\" folder while being dealt with by the treewalker";

        this.ReflogCheck("HEAD", 3, expectedMessage);
        this.ReflogCheck("refs/heads/master", 3, expectedMessage);

        // The branch doesn't move: no reflog entry
        this.Repo.Reset(this.RevParse("HEAD^{commit}"), GitResetType.Hard);
        this.ReflogCheck("HEAD", 3, expectedMessage);
        this.ReflogCheck("refs/heads/master", 3, expectedMessage);

        // The branch moved: the id is in the message
        var target = this.RevParse("HEAD~^{commit}");
        expectedMessage = $"reset: moving to {target.ObjectID}";
        this.Repo.Reset(target, GitResetType.Hard);
        this.ReflogCheck("HEAD", 4, expectedMessage);
        this.ReflogCheck("refs/heads/master", 4, expectedMessage);

        // The branch moved: the revspec is in the message
        expectedMessage = "reset: moving to HEAD~^{commit}";
        var annotated = this.Repo.GetAnnotatedCommitFromRevSpec("HEAD~^{commit}");
        this.Repo.Reset(annotated, GitResetType.Hard);
        this.ReflogCheck("HEAD", 5, expectedMessage);
        this.ReflogCheck("refs/heads/master", 5, expectedMessage);
    }

    [Fact]
    public void SwitchFileToDir()
    {
        var entry = new GitIndexEntry
        {
            Id = this.Repo.ObjectDatabase.Write([], GitObjectType.Blob),
            Mode = (uint)GitFileMode.Blob
        };

        var index = new GitIndex(GitObjectIDType.SHA1);
        var signature = new GitSignature("foo", "bar", DateTimeOffset.UtcNow);

        // Create the old tree
        entry.Path = "README";
        index.Add(in entry);
        entry.Path = "dir";
        index.Add(in entry);

        var sourceTree = index.WriteTree(this.Repo);
        index.Clear();

        var sourceId = this.Repo.CreateCommitInternal(null, signature, signature, "foo", null, in sourceTree, [], true);

        // Create the new tree
        entry.Path = "README";
        index.Add(in entry);
        entry.Path = "dir/FILE";
        index.Add(in entry);

        var targetTree = index.WriteTree(this.Repo);

        var targetId = this.Repo.CreateCommitInternal(null, signature, signature, "foo", null, in targetTree, [], true);

        // Go to a known state, the source commit with the file named 'dir'
        this.Repo.Reset(this.Repo.Objects.Lookup(in sourceId, GitObjectType.Commit), GitResetType.Hard);

        // And now move to the commit with the directory named 'dir'
        this.Repo.Reset(this.Repo.Objects.Lookup(in targetId, GitObjectType.Commit), GitResetType.Hard);
    }
}
