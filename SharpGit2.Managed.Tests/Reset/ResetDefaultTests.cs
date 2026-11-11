using SharpGit2.Managed.Index;

namespace SharpGit2.Managed.Tests.Reset;

/// <summary>
/// Resetting with the default mode.
/// </summary>
public class ResetDefaultTests : ResetTestBase
{
    private GitIndex index = null!;

    // initialize
    private void Initialize(string repoName)
    {
        this.InitSandbox(nameof(ResetDefaultTests), null, repoName);
        this.index = this.Repo.Index;
    }

    // Asserts the content in the index
    private void AssertContentInIndex(string[] pathspecs, bool shouldExist, string[]? expectedShas)
    {
        for (int i = 0; i < pathspecs.Length; i++)
        {
            bool found = this.index.TryFind(pathspecs[i], out int position);

            Assert.Equal(shouldExist, found);

            if (shouldExist && expectedShas != null)
            {
                Assert.Equal(GitObjectID.Parse(expectedShas[i]), this.index[position].Id);
            }
        }
    }

    [Fact]
    public void ResettingFilepathsAgainstANullTargetRemovesThemFromTheIndex()
    {
        string[] paths = ["staged_changes", "staged_new_file"];

        this.Initialize("status");

        this.AssertContentInIndex(paths, true, null);

        this.Repo.ResetDefault(null, paths);

        this.AssertContentInIndex(paths, false, null);
    }

    /// <summary>
    /// Resetting staged paths to a commit. The index entries before and after, as git shows them:
    /// <code>
    /// $ git ls-files --cached -s --abbrev=7 -- "staged*"
    /// 100644 55d316c 0        staged_changes
    /// 100644 a6be623 0        staged_changes_file_deleted
    /// $ git reset 0017bd4 -- staged_changes staged_changes_file_deleted
    /// $ git ls-files --cached -s --abbrev=7 -- "staged*"
    /// 100644 32504b7 0        staged_changes
    /// 100644 061d42a 0        staged_changes_file_deleted
    /// </code>
    /// </summary>
    [Fact]
    public void ResettingFilepathsReplacesTheirCorrespondingIndexEntries()
    {
        string[] paths = ["staged_changes", "staged_changes_file_deleted"];
        string[] beforeShas = ["55d316c9ba708999f1918e9677d01dfcae69c6b9", "a6be623522ce87a1d862128ac42672604f7b468b"];
        string[] afterShas = ["32504b727382542f9f089e24fddac5e78533e96c", "061d42a44cacde5726057b67558821d95db96f19"];

        this.Initialize("status");

        var target = this.RevParse("0017bd4");
        this.AssertContentInIndex(paths, true, beforeShas);

        this.Repo.ResetDefault(target, paths);

        this.AssertContentInIndex(paths, true, afterShas);
    }

    /// <summary>
    /// Resetting a conflicted path to a commit: the three stages are replaced by a single entry. As git shows it:
    /// <code>
    /// $ git ls-files --cached -s --abbrev=7 -- conflicts-one.txt
    /// 100644 1f85ca5 1        conflicts-one.txt
    /// 100644 6aea5f2 2        conflicts-one.txt
    /// 100644 516bd85 3        conflicts-one.txt
    /// $ git reset 9a05ccb -- conflicts-one.txt
    /// $ git ls-files --cached -s --abbrev=7 -- conflicts-one.txt
    /// 100644 1f85ca5 0        conflicts-one.txt
    /// </code>
    /// </summary>
    [Fact]
    public void ResettingFilepathsClearsPreviousConflicts()
    {
        string[] paths = ["conflicts-one.txt"];
        string[] afterShas = ["1f85ca51b8e0aac893a621b61a9c2661d6aa6d81"];

        this.Initialize("mergedrepo");

        Assert.True(this.index.TryGetConflict("conflicts-one.txt", out _));

        this.Repo.ResetDefault(this.RevParse("9a05ccb"), paths);

        this.AssertContentInIndex(paths, true, afterShas);

        Assert.False(this.index.TryGetConflict("conflicts-one.txt", out _));
    }

    /// <summary>
    /// Resetting paths that aren't in the index. As git shows it:
    /// <code>
    /// $ git reset HEAD -- "I_am_not_there.txt" "me_neither.txt"
    /// </code>
    /// </summary>
    [Fact]
    public void ResettingUnknownFilepathsDoesNotFail()
    {
        string[] paths = ["I_am_not_there.txt", "me_neither.txt"];

        this.Initialize("status");

        this.AssertContentInIndex(paths, false, null);

        this.Repo.ResetDefault(this.RevParse("HEAD"), paths);

        this.AssertContentInIndex(paths, false, null);
    }

    [Fact]
    public void StagedRenameResetDelete()
    {
        string[] paths = ["new.txt"];

        this.Initialize("testrepo2");

        Assert.True(this.index.TryGetByPath("new.txt", 0, out var entry));

        this.index.RemoveByPath("new.txt");

        entry.Path = "renamed.txt";
        this.index.Add(in entry);

        this.AssertContentInIndex(paths, false, null);

        this.Repo.ResetDefault(this.RevParse("HEAD"), paths);

        this.AssertContentInIndex(paths, true, null);
    }
}
