using System.Collections.Immutable;
using SharpGit2.Managed.Attributes;

namespace SharpGit2.Managed.Filter;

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

    bool ShouldFilter(
        GitFilterSource source,
        IReadOnlyDictionary<string, GitAttributeValue> attributes,
        ref object? context);

    Stream WriteStream(GitFilterSource source, Stream next, ref object? context);
}