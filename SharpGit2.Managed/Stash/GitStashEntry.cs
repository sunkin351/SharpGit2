using JetBrains.Annotations;

namespace SharpGit2.Managed.Stash;

/// <summary>
/// A stashed state, as given when listing the stashes.
/// </summary>
/// <param name="Index">The position in the stash list; 0 is the most recent stash (<c>stash@{0}</c>).</param>
/// <param name="Message">The message of the stash (the reflog message of <c>refs/stash</c>).</param>
/// <param name="Id">The stash commit (the one that holds the working directory).</param>
[PublicAPI]
public readonly record struct GitStashEntry(int Index, string? Message, GitObjectID Id);
