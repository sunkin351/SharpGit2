using SharpGit2.Managed.Attributes;

namespace SharpGit2.Managed;

// Ignore rules
public partial class GitRepository
{
    /// <summary>
    /// Whether <paramref name="path"/> is ignored by the <c>.gitignore</c> files, <c>.git/info/exclude</c>,
    /// <c>core.excludesfile</c> or the rules added with <see cref="AddIgnoreRules"/>, itself or through one of its
    /// directories.
    /// </summary>
    /// <param name="path">
    /// A path relative to the working directory. One ending with <c>/</c> is checked as a directory; otherwise the
    /// working directory tells (in a bare repository, it's a file).
    /// </param>
    /// <remarks>
    /// This doesn't check whether the path is already in the index.
    /// </remarks>
    public bool IsPathIgnored(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return GitIgnores.IsPathIgnored(this, path);
    }

    /// <summary>
    /// Adds ignore rules, in <c>.gitignore</c> syntax (one per line), for this repository instance only.
    /// They aren't written anywhere.
    /// </summary>
    public void AddIgnoreRules(string rules)
    {
        ArgumentNullException.ThrowIfNull(rules);

        GitIgnores.AddRules(this, rules);
    }

    /// <summary>
    /// Removes the rules added with <see cref="AddIgnoreRules"/>, back to the defaults (<c>.</c>, <c>..</c> and
    /// <c>.git</c>).
    /// </summary>
    public void ClearInternalIgnoreRules()
    {
        GitIgnores.ClearInternalRules(this);
    }
}
