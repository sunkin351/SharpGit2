using SharpGit2.Managed.Index;

namespace SharpGit2.Managed.Attributes;

internal struct AttributeWalkUpInfo
{
    public GitRepository Repo;
    public GitAttributeSession? Session;
    public GitAttributeOptions options;
    public string WorkingDirectory;
    public GitIndex? Index;
    public GitValueList<GitAttributeFile> Files;
}