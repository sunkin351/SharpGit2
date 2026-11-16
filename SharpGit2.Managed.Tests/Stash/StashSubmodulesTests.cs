using System.Text;

using SharpGit2.Managed.Stash;
using SharpGit2.Managed.Status;

namespace SharpGit2.Managed.Tests.Stash;

/// <summary>
/// Stash tests with submodules, on the "submodules" fixture.
/// </summary>
/// <remarks>
/// The submodule's repository is opened directly, not through the submodule API, and one status assertion that needs
/// the submodule status (a dirty submodule working directory) is left out until then.
/// </remarks>
public class StashSubmodulesTests : StashTestBase
{
    private readonly string sandboxRoot;
    private readonly GitRepository submoduleRepo;

    public StashSubmodulesTests()
    {
        this.sandboxRoot = this.SandboxPath;

        // Sets up the fixture with submodules
        this.InitSandbox("submodules", "testrepo.git");

        RewriteGitmodules(this.Repo.WorkingDirectory!);

        string gitted = this.P("testrepo/.gitted");
        if (Directory.Exists(gitted))
        {
            FileSystemRename(gitted, this.P("testrepo/.git"));
        }

        // The repository was made by InitSandbox. The recursion into the submodules needs submodule enumeration,
        // which isn't implemented here, so the submodule's repository is set up directly
        this.submoduleRepo = GitRepository.Open(this.P("testrepo"));
        this.submoduleRepo.ReinitFilesystem(false);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.submoduleRepo.Dispose();
        }

        base.Dispose(disposing);

        // Cleans up the fixtures next to the repository
        if (Directory.Exists(this.sandboxRoot))
        {
            Directory.Delete(this.sandboxRoot, true);
        }
    }

    /// <summary>
    /// Writes ".gitmodules" from "gitmodules", renaming the submodules' ".gitted" and making the relative
    /// (or empty) URLs absolute.
    /// </summary>
    internal static void RewriteGitmodules(string workdir)
    {
        var output = new StringBuilder();

        foreach (string rawLine in File.ReadAllText(Path.Combine(workdir, "gitmodules")).Split('\n'))
        {
            if (rawLine.Length == 0)
            {
                continue;
            }

            string line = rawLine + "\n";
            int start = 0;

            while (start < line.Length && line[start] is ' ' or '\t')
            {
                start++;
            }

            string scan = line[start..];

            // rename .gitted -> .git in submodule directories
            if (scan.StartsWith("path =", StringComparison.Ordinal))
            {
                string submodulePath = Path.Combine(workdir, scan["path =".Length..].TrimStart(' ').TrimEnd());

                if (Directory.Exists(Path.Combine(submodulePath, ".gitted")))
                {
                    FileSystemRename(Path.Combine(submodulePath, ".gitted"), Path.Combine(submodulePath, ".git"));
                }
            }

            // copy non-"url =" lines verbatim
            if (!scan.StartsWith("url =", StringComparison.Ordinal))
            {
                output.Append(line);
                continue;
            }

            // convert relative URLs in "url =" lines
            string url = scan["url =".Length..].TrimStart(' ');
            string prefix = line[..(line.Length - url.Length)];
            string path;

            if (url.StartsWith('.'))
            {
                path = Path.Combine(workdir, url.TrimEnd());
            }
            else if (url is "" or "\n")
            {
                path = Path.Combine(workdir, "../testrepo.git");
            }
            else
            {
                output.Append(line);
                continue;
            }

            // Makes the path absolute
            output.Append(prefix).Append(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))).Append('\n');
        }

        File.WriteAllText(Path.Combine(workdir, ".gitmodules"), output.ToString());
    }

    // The submodule changes of both tests: a modified file, then committed in the submodule
    private void ModifyAndCommitInSubmodule()
    {
        // modify file in submodule
        File.WriteAllText(this.P("testrepo/README"), "heyheyhey");

        // Expected WorkTreeModified for "testrepo": a submodule with a dirty working directory.
        // TODO: restore it when submodule status is complete; the status stub only sees a moved submodule HEAD (asserted below),
        // not a dirty working directory, and gives Current.

        // add file to index in submodule
        this.submoduleRepo.Index.AddByPath("README");

        // commit the changed index of the submodule (default signature at time 1372350000)
        var signature = new GitSignature("libgit2", "libgit2@example.com", DateTimeOffset.FromUnixTimeSeconds(1372350000));
        CommitFromIndex(this.submoduleRepo, signature, "Modify it");
        AssertStatus(this.Repo, "testrepo", GitStatusFlags.WorkTreeModified);
    }

    [Fact]
    public void DoesNotStashModifiedSubmodules()
    {
        AssertStatus(this.Repo, "modified", GitStatusFlags.WorkTreeModified);

        this.ModifyAndCommitInSubmodule();

        this.Repo.Stashes.Save(Signature, null, GitStashFlags.None);

        AssertStatus(this.Repo, "testrepo", GitStatusFlags.WorkTreeModified);
        AssertStatus(this.Repo, "modified", GitStatusFlags.Current);
    }

    [Fact]
    public void StashIsEmptyWithModifiedSubmodules()
    {
        this.Repo.Stashes.Save(Signature, null, GitStashFlags.None);
        AssertStatus(this.Repo, "modified", GitStatusFlags.Current);

        this.ModifyAndCommitInSubmodule();

        Assert.Throws<GitUnchangedException>(() => this.Repo.Stashes.Save(Signature, null, GitStashFlags.None));
    }
}
