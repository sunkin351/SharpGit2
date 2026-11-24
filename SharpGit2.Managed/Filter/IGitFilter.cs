using SharpGit2.Managed.Attributes;

namespace SharpGit2.Managed.Filter;

/// <summary>
/// A filter transforming file content between the object database and the working directory, registered with
/// <see cref="GitFilterRegistry.Register"/>.
/// </summary>
/// <remarks>
/// A registered filter is shared by every repository and may be called from several threads at once.
/// </remarks>
public interface IGitFilter : IDisposable
{
    /// <summary>
    /// Space-delimited list of attribute names this filter checks (e.g. "eol crlf text").
    /// With no name (null or empty), the attribute is only loaded and <see cref="ShouldFilter"/> is still invoked.
    /// With a value ("name=value"), the attribute must equal that value for the filter to apply.
    /// A wildcard value ("value=*") accepts any value of the attribute.
    /// The value found is passed to the attribute parameter of <see cref="ShouldFilter"/>.
    /// </summary>
    string? Attributes { get; }

    /// <summary>
    /// Called right before the filter is first used, so expensive initialization can be deferred.
    /// </summary>
    void Initialize();

    /// <summary>Decides whether the filter applies to a file.</summary>
    /// <param name="source">The file being filtered.</param>
    /// <param name="attributes">The values of the attributes named in <see cref="Attributes"/>, by name.</param>
    /// <param name="context">
    /// State for this file, passed on to <see cref="WriteStream"/>; <see langword="null"/> at first.
    /// </param>
    /// <returns><see langword="true"/> to apply the filter.</returns>
    bool ShouldFilter(
        GitFilterSource source,
        IReadOnlyDictionary<string, GitAttributeValue> attributes,
        ref object? context);

    /// <summary>Wraps the stream the filtered content goes to with one that filters what is written to it.</summary>
    /// <param name="source">The file being filtered.</param>
    /// <param name="next">The stream the filtered content must be written to.</param>
    /// <param name="context">The state set by <see cref="ShouldFilter"/>.</param>
    /// <returns>The stream receiving the unfiltered content; disposing it must flush the rest to <paramref name="next"/>.</returns>
    Stream WriteStream(GitFilterSource source, Stream next, ref object? context);
}