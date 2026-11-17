using SharpGit2.Managed.Submodule;

namespace SharpGit2.Managed.Tests.Submodule;

/// <summary>
/// Submodule names and paths that would escape the repository, on the "submodule_simple" fixture.
/// </summary>
public class SubmoduleEscapeTests : SubmoduleTestBase
{
    private const string EvilSmName = "../../modules/evil";
    private const string EvilSmNameWindows = "..\\\\..\\\\modules\\\\evil";
    private const string EvilSmNameWindowsUnescaped = "..\\..\\modules\\evil";

    private const string EscapeSmName = "escape";
    private const string EscapeSmPath = "../escape-target";

    public SubmoduleEscapeTests()
    {
        this.SetupFixtureSubmoduleSimple();
    }

    // Finds the submodules with evil names and paths
    private static bool FindEvil(GitRepository repo)
        => repo.Submodules.Any(sm => sm.Name is EvilSmName or EvilSmNameWindowsUnescaped or EscapeSmName);

    private void CheckFromGitdir(string configuredName, string lookupName)
    {
        this.MakeFile(
            Path.Combine(this.Repo.WorkingDirectory!, ".gitmodules"),
            $"[submodule \"{configuredName}\"]\n" +
            "    path = testrepo\n" +
            "    url = ../testrepo.git\n");

        // Find it in all the ways the submodule API allows
        Assert.False(FindEvil(this.Repo));

        Assert.Throws<GitSubmoduleInvalidNameException>(() => this.Repo.Submodules.Lookup(lookupName));

        // The submodule is in the index and HEAD, but nothing is configured for it, so its data is incomplete.
        // It's treated as if it doesn't exist, which is what happens for a submodule added with no configuration.
        var sm = this.Repo.Submodules.Lookup("testrepo");
        Assert.Equal(GitSubmoduleStatus.InIndex | GitSubmoduleStatus.InHead, sm.Location);
    }

    [Fact]
    public void FromGitdir() => this.CheckFromGitdir(EvilSmName, EvilSmName);

    [Fact]
    public void FromGitdirWindows() => this.CheckFromGitdir(EvilSmNameWindows, EvilSmNameWindowsUnescaped);

    private void WriteEscapingGitmodules()
    {
        this.MakeFile(
            Path.Combine(this.Repo.WorkingDirectory!, ".gitmodules"),
            $"[submodule \"{EscapeSmName}\"]\n" +
            $"    path = {EscapeSmPath}\n" +
            "    url = https://github.com/libgit2/TestGitRepository.git\n");
    }

    [Fact]
    public void FromPathCannotBeEnumerated()
    {
        this.WriteEscapingGitmodules();

        Assert.False(FindEvil(this.Repo));
    }

    [Fact]
    public void DuringAdd()
    {
        Assert.Throws<GitSubmoduleInvalidConfigException>(
            () => this.Repo.Submodules.AddSetup("https://github.com/libgit2/TestGitRepository.git", EscapeSmPath, true));
    }

    [Fact]
    public void FromPathCannotBeLookedUp()
    {
        this.WriteEscapingGitmodules();

        Assert.Throws<GitSubmoduleInvalidConfigException>(() => this.Repo.Submodules.Lookup(EscapeSmName));
        Assert.Throws<GitSubmoduleInvalidConfigException>(() => this.Repo.Submodules.Lookup(EscapeSmPath));
    }
}
