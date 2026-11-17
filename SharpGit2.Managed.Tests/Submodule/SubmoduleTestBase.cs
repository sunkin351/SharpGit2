using System.Text;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Submodule;
using SharpGit2.Managed.Tests.Config;

namespace SharpGit2.Managed.Tests.Submodule;

/// <summary>
/// The shared parts of the submodule tests. Paths are relative to <see cref="Root"/>.
/// </summary>
/// <remarks>
/// Part of the search path collection, so that the user's own global configuration (excludes, ...) is faked away.
/// </remarks>
[Collection(SearchPathCollection.Name)]
public abstract class SubmoduleTestBase : SharpGit2RepositoryTestBase
{
    private readonly FakeSearchPaths searchPaths;

    protected SubmoduleTestBase()
    {
        this.CreateSandbox(this.GetType().Name, null);
        this.Root = this.SandboxPath;

        string home = this.R("home");
        Directory.CreateDirectory(home);
        this.searchPaths = new FakeSearchPaths(home);
    }

    protected override void Dispose(bool disposing)
    {
        this.searchPaths.Dispose();

        base.Dispose(disposing);

        // Cleans up the fixtures next to the repository
        if (disposing && Directory.Exists(this.Root))
        {
            Directory.Delete(this.Root, true);
        }
    }

    /// <summary>The directory the sandboxes are made in.</summary>
    protected string Root { get; }

    protected GitRepository Repo => this.Repository!;

    /// <summary>A path relative to <see cref="Root"/>.</summary>
    protected string R(string path) => Path.Combine(this.Root, path);

    /// <summary>Writes a file (creating or replacing it), relative to <see cref="Root"/>.</summary>
    protected void MakeFile(string path, string content) => File.WriteAllText(this.R(path), content);

    /// <summary>Appends to a file, relative to <see cref="Root"/>.</summary>
    protected void AppendFile(string path, string content) => File.AppendAllText(this.R(path), content);

    /// <summary>
    /// Writes a config string to the file at the given path, relative to <see cref="Root"/>.
    /// </summary>
    protected void SetConfig(string path, string name, string value)
    {
        using var config = GitConfig.OpenOnDisk(this.R(path));
        config.Set(name, value);
    }

    private void RenameIfExists(string from, string to)
    {
        if (Path.Exists(this.R(from)))
        {
            FileSystemRename(this.R(from), this.R(to));
        }
    }

    /// <summary>
    /// Reinitializes the repository's filesystem, at the end of the fixture setup.
    /// </summary>
    private void ReinitFilesystem() => this.Repo.ReinitFilesystem(true);

    /// <summary>
    /// Sets up the "submodules" fixture.
    /// </summary>
    protected GitRepository SetupFixtureSubmodules()
    {
        this.InitSandbox("submodules", "testrepo.git");

        RewriteGitmodules(this.Repo.WorkingDirectory!);
        this.RenameIfExists("submodules/testrepo/.gitted", "submodules/testrepo/.git");

        this.ReinitFilesystem();

        return this.Repo;
    }

    /// <summary>
    /// Sets up the "submod2" fixture.
    /// </summary>
    protected GitRepository SetupFixtureSubmod2()
    {
        this.InitSandbox("submod2", "submod2_target");

        this.RenameIfExists("submod2_target/.gitted", "submod2_target/.git");

        RewriteGitmodules(this.Repo.WorkingDirectory!);
        this.RenameIfExists("submod2/not-submodule/.gitted", "submod2/not-submodule/.git");
        this.RenameIfExists("submod2/not/.gitted", "submod2/not/.git");

        this.ReinitFilesystem();

        return this.Repo;
    }

    /// <summary>
    /// Sets up the "submod3" fixture: submodules whose names differ in case.
    /// </summary>
    protected GitRepository SetupFixtureSubmod3()
    {
        this.InitSandbox("submod3", "submod2_target");

        this.RenameIfExists("submod2_target/.gitted", "submod2_target/.git");

        RewriteGitmodules(this.Repo.WorkingDirectory!);

        foreach (string name in (ReadOnlySpan<string>)["One", "TWO", "three", "FoUr", "Five", "six", "sEvEn", "EIGHT", "nine", "TEN"])
        {
            this.RenameIfExists($"submod3/{name}/.gitted", $"submod3/{name}/.git");
        }

        this.ReinitFilesystem();

        return this.Repo;
    }

    /// <summary>
    /// Sets up the "submodule_simple" fixture.
    /// </summary>
    protected GitRepository SetupFixtureSubmoduleSimple()
    {
        this.InitSandbox("submodule_simple", "testrepo.git");

        Directory.CreateDirectory(this.R("submodule_simple/testrepo"));

        this.ReinitFilesystem();

        return this.Repo;
    }

    /// <summary>
    /// Sets up the "super" fixture: a superproject with an uninitialized submodule "sub" (from "sub.git").
    /// </summary>
    protected GitRepository SetupFixtureSuper()
    {
        this.InitSandbox("super", "sub.git");

        Directory.CreateDirectory(this.R("super/sub"));

        RewriteGitmodules(this.Repo.WorkingDirectory!);

        this.ReinitFilesystem();

        return this.Repo;
    }

    /// <summary>
    /// Sets up the submodule-with-path fixture: a submodule in a subdirectory ("lib/testrepo").
    /// </summary>
    protected GitRepository SetupFixtureSubmoduleWithPath()
    {
        this.InitSandbox("submodule_with_path", "testrepo.git");

        Directory.CreateDirectory(this.R("submodule_with_path/lib/testrepo"));

        this.ReinitFilesystem();

        return this.Repo;
    }

    /// <summary>Checks that a submodule exists.</summary>
    protected static void AssertSubmoduleExists(GitRepository repo, string name)
    {
        Assert.NotNull(repo.Submodules.Lookup(name));
    }

    /// <summary>
    /// Checks that a submodule doesn't exist: <typeparamref name="TException"/> is the expected exception
    /// (<see cref="GitSubmoduleNotFoundException"/> for a missing submodule, <see cref="GitSubmoduleExistsException"/>
    /// for an existing one).
    /// </summary>
    protected static void RefuteSubmoduleExists<TException>(GitRepository repo, string name)
        where TException : GitSubmoduleException
    {
        Assert.Throws<TException>(() => repo.Submodules.Lookup(name));
    }

    /// <summary>Gets the status of a submodule.</summary>
    protected static GitSubmoduleStatus GetSubmoduleStatus(GitRepository repo, string name)
    {
        return repo.Submodules.GetStatus(name);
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

                // Checks that the path exists (F_OK): a submodule's ".gitted" is usually a gitlink file
                if (Path.Exists(Path.Combine(submodulePath, ".gitted")))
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
        File.Delete(Path.Combine(workdir, "gitmodules"));
    }
}
