namespace SharpGit2.Managed.Tests.Network.Push;

/// <summary>
/// The online push tests against a local bare repository (the local transport).
/// </summary>
public class LocalPushTests : PushTestsBase
{
    protected override string PrepareRemote()
    {
        string target = Path.Combine(this.SandboxRoot, "target.git");
        GitRepository.InitRepository(target, true).Dispose();

        return new Uri(target).AbsoluteUri;
    }
}
