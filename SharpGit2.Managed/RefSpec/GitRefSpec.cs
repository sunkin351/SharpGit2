using JetBrains.Annotations;

using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed.RefSpec;

[PublicAPI]
public sealed class GitRefSpec
{
    public string InputString { get; }
    public string Source { get; }
    public string Destination { get; }
    public bool Force { get; }
    internal bool Push, Pattern, Matching;

    private const string RefspecTags = "refs/tags/*:refs/tags/*";

    internal bool IsWildcard { get; }

    internal bool IsNegative { get; }

    public GitDirection Direction { get; }

    public bool SourceMatchesNegative(string referenceName)
    {
        throw new NotImplementedException();
    }

    public bool SourceMatches(string referenceName)
    {
        throw new NotImplementedException();
    }

    public bool DestinationMatches(string referenceName)
    {
        throw new NotImplementedException();
    }

    public string Transform(string referenceName)
    {
        throw new NotImplementedException();
    }

    public string TransformReverse(string referenceName)
    {
        throw new NotImplementedException();
    }

    public static GitRefSpec Parse(string input, bool isFetch)
    {
        throw new NotImplementedException();
    }

    public override string ToString()
    {
        throw new NotImplementedException();
    }

    internal IEnumerable<string> DoWhatIMean(IEnumerable<string> references)
    {
        throw new NotImplementedException();
    }
}