using JetBrains.Annotations;

namespace SharpGit2.Managed;

/// <summary>
/// How a <see cref="GitRevSpec"/> was written.
/// </summary>
[Flags, PublicAPI]
public enum GitRevSpecFlags
{
    /// <summary>
    /// The spec targeted a single object.
    /// </summary>
    Single = 1 << 0,

    /// <summary>
    /// The spec targeted a range of commits ("a..b").
    /// </summary>
    Range = 1 << 1,

    /// <summary>
    /// The spec used the "..." operator, which means the merge base of the two ends.
    /// </summary>
    MergeBase = 1 << 2
}

/// <summary>
/// The result of parsing a revision or a range of revisions.
/// </summary>
/// <param name="From">The left element of the revspec, or the only one for a single revision.</param>
/// <param name="To">The right element of the revspec, or null for a single revision.</param>
/// <param name="Flags">How the revspec was written.</param>
[PublicAPI]
public readonly record struct GitRevSpec(GitObject From, GitObject? To, GitRevSpecFlags Flags);

public static partial class GitRevParse
{
    /// <summary>
    /// Parses a revision ("HEAD~2") or a range ("a..b", "a...b").
    /// </summary>
    /// <remarks>
    /// An empty side of a range means "HEAD". For "a...b", <see cref="GitRevSpecFlags.MergeBase"/> is set but the
    /// merge base itself is not computed.
    /// </remarks>
    /// <exception cref="GitInvalidRevSpecException"><paramref name="spec"/> is "..".</exception>
    public static GitRevSpec Parse(GitRepository repository, string spec)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(spec);

        int dotdot = spec.IndexOf("..", StringComparison.Ordinal);

        if (dotdot < 0)
        {
            return new GitRevSpec(RevParseSingle(repository, spec), null, GitRevSpecFlags.Single);
        }

        // Like git, a bare '..' is rejected: it makes a command line argument ambiguous between a path and a revision,
        // when a path is almost certainly meant. The empty range '...' is still allowed.
        if (spec == "..")
        {
            throw new GitInvalidRevSpecException("Invalid pattern '..'");
        }

        var flags = GitRevSpecFlags.Range;
        string left = spec[..dotdot];
        int rightStart = dotdot + 2;

        if (rightStart < spec.Length && spec[rightStart] == '.')
        {
            flags |= GitRevSpecFlags.MergeBase;
            rightStart++;
        }

        string right = spec[rightStart..];

        var from = RevParseSingle(repository, left.Length == 0 ? Constants.GitHeadFile : left);
        var to = RevParseSingle(repository, right.Length == 0 ? Constants.GitHeadFile : right);

        return new GitRevSpec(from, to, flags);
    }
}
