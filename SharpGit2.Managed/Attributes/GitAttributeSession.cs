namespace SharpGit2.Managed.Attributes;

/// <summary>
/// Lets several lookups share loaded files, without checking them again.
/// </summary>
internal sealed class GitAttributeSession
{
    public int Key;
    public bool InitSetup, InitSysDir;
    public string? SysDir, Tmp;

    public GitAttributeSession(GitRepository repo)
    {
        this.Key = Interlocked.Increment(ref repo.AttributeSessionKey);
    }
}
