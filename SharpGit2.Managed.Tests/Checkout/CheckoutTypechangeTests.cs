using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Diff;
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

    [Fact(Skip = "Makes the submodules dirty, which needs submodules (not ported)")]
    public void CheckoutWithConflicts()
    {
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
