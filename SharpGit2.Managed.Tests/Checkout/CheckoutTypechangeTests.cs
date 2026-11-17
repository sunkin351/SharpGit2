using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Submodule;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Checkout;

/// <summary>
/// Tests entries that change type between commits.
/// </summary>
/// <remarks>
/// Entries cycle through every kind of type change (new, tree, blob, executable blob, link, commit) across
/// the history of the test repository, so each kind of transition occurs somewhere.
/// <code>
/// Initial commit - a(1)    b(1)    c(1)    d(1)    e(1)
/// Create content - a(1->2) b(1->3) c(1->4) d(1->5) e(1->6)
/// Changes #1     - a(2->3) b(3->4) c(4->5) d(5->6) e(6->2)
/// Changes #2     - a(3->5) b(4->6) c(5->2) d(6->3) e(2->4)
/// Changes #3     - a(5->3) b(6->4) c(2->5) d(3->6) e(4->2)
/// Changes #4     - a(3->2) b(4->3) c(5->4) d(6->5) e(2->6)
/// Changes #5     - a(2->1) b(3->1) c(4->1) d(5->1) e(6->1)
/// </code>
/// </remarks>
public class CheckoutTypechangeTests : CheckoutTestBase
{
    private static readonly string[] TypechangeOids =
    [
        "79b9f23e85f55ea36a472a902e875bc1121a94cb",
        "9bdb75b73836a99e3dbeea640a81de81031fdc29",
        "0e7ed140b514b8cae23254cb8656fe1674403aff",
        "9d0235c7a7edc0889a18f97a42ee6db9fe688447",
        "9b19edf33a03a0c59cdfc113bfa5c06179bf9b1a",
        "1b63caae4a5ca96f78e8dfefc376c6a39a142475",
        "6eae26c90e8ccc4d16208972119c40635489c6f0"
    ];

    private static readonly bool[] TypechangeEmpty = [true, false, false, false, false, false, true, true];

    public CheckoutTypechangeTests()
    {
        this.InitSandbox(nameof(CheckoutTypechangeTests), null, "typechanges");

        FileSystemCopy(Fixture("submod2_target"), this.P("submod2_target"));
        FileSystemRename(this.P("submod2_target/.gitted"), this.P("submod2_target/.git"));
    }

    // Asserts that the working directory matches the tree
    private void AssertWorkdirMatchesTree(in GitObjectID id, string? root, bool recurse)
    {
        root ??= this.Repo.WorkingDirectory!;

        var tree = (GitTree)this.Repo.Objects.Lookup(in id).Peel(GitObjectType.Tree);

        for (int i = 0; i < tree.EntryCount; i++)
        {
            var entry = tree[i];
            string path = Path.Combine(root, entry.FileName);

            switch ((GitFileMode)entry.FileModeRaw)
            {
                case GitFileMode.Commit:
                    Assert.True(Directory.Exists(path), path);
                    break;

                case GitFileMode.Tree:
                    Assert.True(Directory.Exists(path), path);

                    if (recurse)
                    {
                        this.AssertWorkdirMatchesTree(entry.ObjectId, path, true);
                    }

                    break;

                case GitFileMode.Blob:
                case GitFileMode.BlobExecutable:
                    // Because of cross-platform differences, don't confirm the exec bit yet
                    Assert.True(File.Exists(path), path);
                    break;

                case GitFileMode.Link:
                    // Because of cross-platform differences, don't confirm the link yet
                    Assert.True(Path.Exists(path) || new FileInfo(path).LinkTarget != null, path);
                    break;

                default:
                    Assert.Fail("Unexpected tree entry mode");
                    break;
            }
        }
    }

    [Fact]
    public void CheckoutTypechangesSafe()
    {
        for (int i = 0; i < TypechangeOids.Length; ++i)
        {
            var obj = this.RevParse(TypechangeOids[i]);

            var options = new GitCheckoutOptions
            {
                Strategy = i == 0 ? GitCheckoutStrategy.Force : GitCheckoutStrategy.Safe
            };

            this.Repo.CheckoutTree(obj, options);

            this.Repo.SetHeadDetached(obj.ObjectID);

            this.AssertWorkdirMatchesTree(obj.ObjectID, null, true);

            Assert.True(this.IsDirectory("typechanges"));

            foreach (string name in (ReadOnlySpan<string>)["a", "b", "c", "d", "e"])
            {
                Assert.Equal(!TypechangeEmpty[i], this.Exists("typechanges/" + name));
            }
        }
    }

    private static readonly int[] TypechangeExpectedConflicts = [1, 2, 3, 3, 2, 3, 2];
    private static readonly int[] TypechangeExpectedUntracked = [6, 4, 3, 2, 3, 2, 5];

    // Removes a directory with its files, or a file or link
    private static void RemoveAll(string path)
    {
        var info = new FileInfo(path);

        if (info.LinkTarget != null || File.Exists(path))
        {
            File.Delete(path);
        }
        else if (Directory.Exists(path))
        {
            Directory.Delete(path, true);
        }
    }

    // Creates the file, removing whatever is in the way
    private static void ForceCreateFile(string file)
    {
        RemoveAll(file);

        // Creates the parent directories, removing a file that blocks one of them
        string? dir = Path.GetDirectoryName(file);
        var blockers = new Stack<string>();

        for (string? d = dir; !string.IsNullOrEmpty(d) && !Directory.Exists(d); d = Path.GetDirectoryName(d))
        {
            blockers.Push(d);
        }

        foreach (string d in blockers)
        {
            if (File.Exists(d))
            {
                File.Delete(d);
            }

            Directory.CreateDirectory(d);
        }

        File.WriteAllText(file, "yowza!!");
    }

    // Makes the submodule dirty
    private void MakeSubmoduleDirty(GitSubmodule sm)
    {
        // Remove the submodule directory in preparation for init and repository init
        RemoveAll(Path.Combine(this.Repo.WorkingDirectory!, sm.Path));

        // initialize submodule's repository
        using var submoduleRepo = sm.RepositoryInit(false);

        // Create a file in the submodule working directory to make it dirty
        ForceCreateFile(Path.Combine(submoduleRepo.WorkingDirectory!, "dirty"));
    }

    [Fact]
    public void CheckoutWithConflicts()
    {
        var counts = new CheckoutCounts();

        for (int i = 0; i < TypechangeOids.Length; ++i)
        {
            var obj = this.RevParse(TypechangeOids[i]);

            ForceCreateFile(this.P("typechanges/a/blocker"));
            ForceCreateFile(this.P("typechanges/b"));
            ForceCreateFile(this.P("typechanges/c/sub/sub/file"));

            RemoveAll(this.P("typechanges/d"));
            Directory.CreateDirectory(this.P("typechanges/d")); // intentionally empty dir
            ForceCreateFile(this.P("typechanges/untracked"));

            foreach (var sm in this.Repo.Submodules)
            {
                this.MakeSubmoduleDirty(sm);
            }

            var options = new GitCheckoutOptions
            {
                Strategy = GitCheckoutStrategy.Safe,
                NotifyFlags = GitCheckoutNotifyFlags.Conflict | GitCheckoutNotifyFlags.Untracked,
                Notify = counts.Callback
            };

            counts = new CheckoutCounts();
            options.Notify = counts.Callback;

            Assert.ThrowsAny<GitException>(() => this.Repo.CheckoutTree(obj, options));
            Assert.Equal(TypechangeExpectedConflicts[i], counts.Conflicts);
            Assert.Equal(TypechangeExpectedUntracked[i], counts.Untracked);
            Assert.Equal(0, counts.Dirty);
            Assert.Equal(0, counts.Updates);
            Assert.Equal(0, counts.Ignored);

            options.Strategy = GitCheckoutStrategy.Force | GitCheckoutStrategy.RemoveUntracked;
            counts = new CheckoutCounts();
            options.Notify = counts.Callback;

            Assert.True(Path.Exists(this.P("typechanges/untracked")));

            this.Repo.CheckoutTree(obj, options);
            Assert.Equal(0, counts.Conflicts);

            Assert.False(Path.Exists(this.P("typechanges/untracked")));

            this.Repo.SetHeadDetached(obj.ObjectID);

            this.AssertWorkdirMatchesTree(obj.ObjectID, null, true);
        }
    }

    [Fact]
    public void StatusChar()
    {
        char[] expected = ['M', 'M', 'R', 'T', 'D', 'R', 'A', 'R'];

        var commit = (GitCommit)this.Lookup("9b19edf33a03a0c59cdfc113bfa5c06179bf9b1a");
        var parent = this.Repo.Objects.LookupCommit(commit.Parents[0]);

        // Diff the commit against its parent, including type changes
        var diff = GitDiff.TreeToTree(
            this.Repo,
            parent.GetTree(),
            commit.GetTree(),
            new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeTypeChange });

        diff.FindSimilar();

        for (int i = 0; i < diff.Count; i++)
        {
            Assert.Equal(expected[i], GitDiff.StatusChar(diff[i].Status));
        }
    }
}
