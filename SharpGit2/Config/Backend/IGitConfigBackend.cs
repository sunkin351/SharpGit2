using System.Text.RegularExpressions;

namespace SharpGit2.Managed.Config.Backend;

/// <summary>
/// Stores the variables of one level of a <see cref="GitConfig"/>, added with <see cref="GitConfig.AddBackend"/>.
/// </summary>
/// <remarks>
/// Keys given to a backend are normalized names: the section and name in lowercase. Enumerating gives every entry, in
/// the order they are stored.
/// </remarks>
public interface IGitConfigBackend : IDisposable, IEnumerable<GitConfigEntry>
{
    /// <summary>Whether the backend can't be written; writes then go to the next writable backend.</summary>
    bool IsReadOnly { get; }

    /// <summary>The configuration the backend belongs to, set when it is added.</summary>
    GitConfig Config { get; set; }

    /// <summary>Loads the backend, when it is added to a configuration.</summary>
    /// <param name="level">The level the backend is added at.</param>
    /// <param name="repo">The repository, for conditional includes that depend on it, or <see langword="null"/>.</param>
    void Open(GitConfigLevel level, GitRepository? repo);

    /// <summary>Gets the last entry of a variable.</summary>
    /// <param name="key">The normalized name of the variable.</param>
    /// <returns>The entry, or <see langword="null"/> if the variable is not set.</returns>
    GitConfigEntry? Get(string key);

    /// <summary>Sets a variable, replacing its value.</summary>
    /// <param name="key">The normalized name of the variable.</param>
    /// <param name="value">The value.</param>
    void Set(string key, string value);

    /// <summary>
    /// Replaces the values of a multivar that match <paramref name="regex"/> with <paramref name="value"/>, or adds it
    /// when none match.
    /// </summary>
    /// <param name="key">The normalized name of the variable.</param>
    /// <param name="regex">A regular expression selecting the values to replace.</param>
    /// <param name="value">The new value.</param>
    void SetMultiVar(string key, Regex regex, string value);

    /// <summary>Deletes a variable.</summary>
    /// <param name="key">The normalized name of the variable.</param>
    /// <returns><see langword="true"/> if the variable was deleted.</returns>
    bool Delete(string key);

    /// <summary>Deletes the values of a multivar that match a regular expression.</summary>
    /// <param name="key">The normalized name of the variable.</param>
    /// <param name="regex">A regular expression selecting the values to delete.</param>
    /// <returns><see langword="true"/> if any value was deleted.</returns>
    bool DeleteMultiVar(string key, Regex regex);

    /// <summary>Creates a read-only copy of the backend, unaffected by later changes.</summary>
    /// <returns>The snapshot.</returns>
    IGitConfigBackend Snapshot();

    /// <summary>Starts a transaction: changes are held until <see cref="Unlock"/>.</summary>
    void Lock();

    /// <summary>Ends a transaction started by <see cref="Lock"/>.</summary>
    /// <param name="success"><see langword="true"/> to write the changes, <see langword="false"/> to discard them.</param>
    void Unlock(bool success);
}