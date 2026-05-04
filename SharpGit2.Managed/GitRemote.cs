using JetBrains.Annotations;
using SharpGit2.Managed.RefSpec;

namespace SharpGit2.Managed;

[PublicAPI]
public sealed class GitRemote
{
    public string Name { get; }
    
    internal static GitRemote Create(GitRepository repo, string name, string url)
    {
        throw new NotImplementedException();
    }

    internal GitRefSpec? MatchingRefspec(string referenceName)
    {
        throw new NotImplementedException();
    }

    internal GitRefSpec? MatchingDestinationRefSpec(string referenceName)
    {
        throw new NotImplementedException();
    }
}
