namespace SharpGit2.Managed.Tests.Win32;

/// <summary>
/// Windows only. The tests would point the Git for Windows lookup at a fake installation through test hooks (a
/// fake registry system directory, and a fake PATH read on every call). The managed lookup
/// (SystemDirectory.FindSystemDirsWin32) reads the real registry once into a static, with no such hooks, so the
/// tests skip.
/// </summary>
public sealed class Win32SystemDirTests
{
    private const string Reason = "Windows only, and the Git for Windows lookup has no registry/PATH test hooks";

    [Fact(Skip = Reason)]
    public void FindsEtcInPath()
    {
    }

    [Fact(Skip = Reason)]
    public void FindsMingw64EtcInPath()
    {
    }

    [Fact(Skip = Reason)]
    public void PrefersEtcToMingw64InPath()
    {
    }

    [Fact(Skip = Reason)]
    public void FindsEtcInRegistry()
    {
    }

    [Fact(Skip = Reason)]
    public void FindsMingw64EtcInRegistry()
    {
    }

    [Fact(Skip = Reason)]
    public void PrefersEtcToMingw64InRegistry()
    {
    }

    [Fact(Skip = Reason)]
    public void PrefersPathToRegistry()
    {
    }

    [Fact(Skip = Reason)]
    public void NoGitInstalled()
    {
    }
}
