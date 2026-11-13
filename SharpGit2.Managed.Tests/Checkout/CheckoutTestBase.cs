using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Checkout;

/// <summary>
/// Base class of the checkout tests, with the helpers they share, including the status checks they need.
/// </summary>
public abstract class CheckoutTestBase : SharpGit2RepositoryTestBase
{
    /// <summary>Counts of the checkout steps, collected by the checkout callback.</summary>
    protected sealed class CheckoutCounts
    {
        public int Conflicts;
        public int Dirty;
        public int Updates;
        public int Untracked;
        public int Ignored;

        public bool Callback(
            GitCheckoutNotifyFlags why,
            string path,
            GitDiffFile? baseline,
            GitDiffFile? target,
            GitDiffFile? workDir)
        {
            if ((why & GitCheckoutNotifyFlags.Conflict) != 0)
            {
                this.Conflicts++;
            }

            if ((why & GitCheckoutNotifyFlags.Dirty) != 0)
            {
                this.Dirty++;
            }

            if ((why & GitCheckoutNotifyFlags.Updated) != 0)
            {
                this.Updates++;
            }

            if ((why & GitCheckoutNotifyFlags.Untracked) != 0)
            {
                this.Untracked++;
            }

            if ((why & GitCheckoutNotifyFlags.Ignored) != 0)
            {
                this.Ignored++;
            }

            return true;
        }

        public GitCheckoutOptions Options(GitCheckoutStrategy strategy)
        {
            return new GitCheckoutOptions
            {
                Strategy = strategy,
                NotifyFlags = GitCheckoutNotifyFlags.All,
                Notify = this.Callback
            };
        }
    }

    /// <summary>
    /// The directory the sandboxes are in, so that paths like "testrepo/README" work.
    /// </summary>
    protected string SandboxRoot => Path.GetDirectoryName(this.SandboxPath)!;

    /// <summary>
    /// A path relative to the directory of the sandboxes.
    /// </summary>
    protected string P(string path) => Path.Combine(this.SandboxRoot, path);

    protected GitRepository Repo => this.Repository!;

    protected override void Dispose(bool disposing)
    {
        // The tests also make directories next to the sandbox ("alternative", "symlink", ...)
        string? root = disposing && this.Repository != null ? this.SandboxRoot : null;

        base.Dispose(disposing);

        if (root != null && Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>Writes a file, replacing it if it exists.</summary>
    protected void MakeFile(string path, string content) => File.WriteAllText(this.P(path), content);

    /// <summary>Appends content to a file.</summary>
    protected void AppendFile(string path, string content) => File.AppendAllText(this.P(path), content);

    protected bool IsFile(string path) => File.Exists(this.P(path));

    protected bool IsDirectory(string path) => Directory.Exists(this.P(path));

    protected bool Exists(string path) => Path.Exists(this.P(path));

    /// <summary>Checks the contents of a file.</summary>
    protected void CheckFileContents(string path, string expected)
    {
        Assert.Equal(expected, File.ReadAllText(this.P(path)));
    }

    /// <summary>Checks the contents of a file, ignoring carriage returns.</summary>
    protected void CheckFileContentsNoCr(string path, string expected)
    {
        Assert.Equal(expected.Replace("\r", ""), File.ReadAllText(this.P(path)).Replace("\r", ""));
    }

    /// <summary>Asserts that HEAD is on the given branch.</summary>
    protected void AssertOnBranch(string branch)
    {
        var head = this.Repo.References.Lookup("HEAD");

        Assert.Equal(GitReferenceType.Symbolic, head.ReferenceType);
        Assert.Equal("refs/heads/" + branch, head.SymbolicTarget);
    }

    /// <summary>Resets the index to the given treeish.</summary>
    protected void ResetIndexToTreeish(GitObject treeish)
    {
        var tree = (GitTree)treeish.Peel(GitObjectType.Tree);
        var index = this.Repo.Index;

        index.ReadTree(tree);
        index.Write();
    }

    /// <summary>Moves the index file's modification time 5 seconds ahead, so its entries are not racy.</summary>
    protected static void TickIndex(GitIndex index)
    {
        Assert.True(index.IsOnDisk);
        Assert.NotNull(index.Path);

        index.Read(true);

        var mtime = File.GetLastWriteTimeUtc(index.Path);
        File.SetLastWriteTimeUtc(index.Path, mtime.AddSeconds(5));

        index.Read(true);
    }

    protected GitObject RevParse(string spec) => this.Repo.RevParseSingle(spec)!;

    protected GitObject LookupReference(string name)
    {
        var id = this.Repo.References.NameToId(name);

        return this.Repo.Objects.Lookup(in id);
    }

    protected GitObject Lookup(string hex) => this.Repo.Objects.Lookup(GitObjectID.Parse(hex));
}
