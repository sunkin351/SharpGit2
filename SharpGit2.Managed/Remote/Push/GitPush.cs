using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.RefSpec;

namespace SharpGit2.Managed.Remote.Push;

public sealed class GitPush
{
    public GitRepository Repository { get; set; }
    public GitPackBuilder PackBuilder { get; set; }
    public GitRemote Remote { get; set; }

    public GitValueList<GitPushSpec> Specs;
    public List<string> Updates { get; } = [];

    public bool ReportStatus;

    public List<string> RemotePushOptions { get; } = [];

    public bool UnpackOk;

    public List<(string referenceName, string message, bool okay)> Status { get; } = [];

    public uint Parallelism;
    public IGitRemoteCallbacks Callbacks;

    public GitPush(GitRemote remote, in GitPushOptions options)
    {
        throw new NotImplementedException();
    }

    public void Add(GitRefSpec refspec)
    {
        throw new NotImplementedException();
    }

    public void UpdateTips(IGitRemoteCallbacks callbacks)
    {
        throw new NotImplementedException();
    }

    public void Finish()
    {
        throw new NotImplementedException();
    }
}