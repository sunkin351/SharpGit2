using System.Diagnostics.CodeAnalysis;

namespace SharpGit2.Managed.Submodule;

/// <summary>
/// The submodules of a repository by name, filled by <see cref="GitSubmodules.Map"/>.
/// </summary>
internal sealed class GitSubmoduleCache
{
    private readonly Dictionary<string, GitSubmodule> submodules = new(StringComparer.Ordinal);

    public int Count => this.submodules.Count;

    public IEnumerable<GitSubmodule> Values => this.submodules.Values;

    public bool TryGet(string name, [NotNullWhen(true)] out GitSubmodule? submodule)
        => this.submodules.TryGetValue(name, out submodule);

    public bool Contains(string name) => this.submodules.ContainsKey(name);

    public void Put(string name, GitSubmodule submodule) => this.submodules[name] = submodule;

    /// <summary>
    /// Creates the cache, with the submodules of the repository.
    /// </summary>
    public static GitSubmoduleCache Create(GitRepository repository)
    {
        var cache = new GitSubmoduleCache();

        GitSubmodules.Map(cache, repository);

        return cache;
    }
}
