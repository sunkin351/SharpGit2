using System.Text;

using SharpGit2.Managed.Config;

namespace SharpGit2.Managed.Tests.Config;

/// <summary>
/// Shared helpers for the config tests. They copy fixtures and write files in a per-test temporary directory.
/// </summary>
public abstract class ConfigTestBase : SharpGit2RepositoryTestBase
{
    private bool _sandboxReady;

    /// <summary>
    /// The per-test scratch directory, which the test paths are relative to.
    /// </summary>
    protected string Dir
    {
        get
        {
            if (!this._sandboxReady)
            {
                this.CreateSandbox(this.GetType().Name, null);
                this._sandboxReady = true;
            }

            return this.SandboxPath;
        }
    }

    /// <summary>
    /// Copies a repository fixture into the sandbox and opens it.
    /// </summary>
    protected GitRepository InitRepo(string fixture)
    {
        Assert.False(this._sandboxReady, "The sandbox was already created!");

        this.InitSandbox(this.GetType().Name, null, fixture);
        this._sandboxReady = true;

        return this.Repository;
    }

    /// <summary>
    /// Resolves a name relative to the sandbox.
    /// </summary>
    protected string P(string name) => Path.Combine(this.Dir, name);

    /// <summary>
    /// Copies <c>TestingResources/config/{name}</c> into the sandbox.
    /// </summary>
    protected string CopyConfigFixture(string name)
    {
        string destination = this.P(name);

        File.Copy(Fixture("config/" + name), destination, true);
        File.SetUnixFileMode(destination, GitConfig.FileMode);

        return destination;
    }

    /// <summary>
    /// Copies the whole <c>TestingResources/config</c> directory into <c>{sandbox}/config</c>.
    /// </summary>
    protected string CopyConfigFixtureDirectory()
    {
        string destination = this.P("config");

        Directory.CreateDirectory(destination);

        foreach (string file in Directory.EnumerateFiles(Fixture("config")))
        {
            string target = Path.Combine(destination, Path.GetFileName(file));

            File.Copy(file, target, true);
            File.SetUnixFileMode(target, GitConfig.FileMode);
        }

        return destination;
    }

    /// <summary>
    /// Writes a file with exactly the given content: no BOM and no newline translation.
    /// </summary>
    protected string MakeFile(string name, string content)
    {
        string path = this.P(name);

        File.WriteAllText(path, content, new UTF8Encoding(false));

        return path;
    }

    protected string MakeFile(string name, byte[] content)
    {
        string path = this.P(name);

        File.WriteAllBytes(path, content);

        return path;
    }

    protected string ReadFile(string name) => File.ReadAllText(this.P(name));

    protected GitConfig Open(string name) => GitConfig.OpenOnDisk(this.P(name));

    /// <summary>
    /// Opens a configuration that contains only the given file, at the given level.
    /// </summary>
    protected static GitConfig WithFiles(params (string Path, GitConfigLevel Level)[] files)
    {
        var config = new GitConfig();

        foreach ((string path, var level) in files)
        {
            config.AddFileOnDisk(path, level, null, false);
        }

        return config;
    }

    /// <summary>
    /// Counts the entries of a configuration.
    /// </summary>
    protected static int Count(IEnumerable<GitConfigEntry> entries) => entries.Count();
}
