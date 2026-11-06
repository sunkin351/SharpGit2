using SharpGit2.Managed.Config;

namespace SharpGit2.Managed.Tests.Config;

/// <summary>
/// Tests for renaming config sections.
/// </summary>
public class RenameSectionTests : ConfigTestBase
{
    private readonly GitRepository _repo;
    private readonly GitConfig _config;

    public RenameSectionTests()
    {
        this._repo = this.InitRepo("testrepo.git");
        this._config = this._repo.Config;
    }

    [Fact]
    public void CanRename()
    {
        Assert.Equal(".", this._config.GetEntry("branch.track-local.remote").Value);
        Assert.False(this._config.TryGetEntry("branch.local-track.remote", out _));

        GitConfig.RenameSection(this._repo, "branch.track-local", "branch.local-track");

        Assert.Equal(".", this._config.GetEntry("branch.local-track.remote").Value);
        Assert.False(this._config.TryGetEntry("branch.track-local.remote", out _));
    }

    [Fact]
    public void PreventOverwrite()
    {
        this._config.Set("branch.local-track.remote", "yellow");

        Assert.Equal("yellow", this._config.GetEntry("branch.local-track.remote").Value);

        GitConfig.RenameSection(this._repo, "branch.track-local", "branch.local-track");

        Assert.Equal(".", this._config.GetEntry("branch.local-track.remote").Value);

        // so, we don't currently prevent overwrite...
    }

    [Theory]
    [InlineData("")]
    [InlineData("bra\nch")]
    [InlineData("branc#")]
    [InlineData("bra\nch.duh")]
    [InlineData("branc#.duh")]
    public void RequireAValidNewName(string name)
    {
        Assert.Throws<ArgumentException>(() => GitConfig.RenameSection(this._repo, "branch.remoteless", name));
    }

    #region Additional coverage

    [Fact]
    public void RenamedSectionIsPersisted()
    {
        GitConfig.RenameSection(this._repo, "branch.track-local", "branch.local-track");

        using var reopened = GitRepository.Open(this.SandboxPath);

        Assert.Equal(".", reopened.Config.GetEntry("branch.local-track.remote").Value);
        Assert.False(reopened.Config.TryGetEntry("branch.track-local.remote", out _));
    }

    [Fact]
    public void NullNewNameRemovesTheSection()
    {
        Assert.True(this._config.TryGetEntry("branch.track-local.remote", out _));

        GitConfig.RenameSection(this._repo, "branch.track-local", null);

        Assert.False(this._config.TryGetEntry("branch.track-local.remote", out _));
        Assert.Empty(this._config.Where(x => x.Name.StartsWith("branch.track-local.")));
    }

    [Fact]
    public void RenamingKeepsTheSubsectionCaseButLowercasesTheSection()
    {
        GitConfig.RenameSection(this._repo, "branch.track-local", "BRANCH.Mixed-Case");

        Assert.Equal(".", this._config.GetEntry("branch.Mixed-Case.remote").Value);
    }

    [Fact]
    public void RenamingAMissingSectionIsANoOp()
    {
        int before = this._config.Count();

        GitConfig.RenameSection(this._repo, "nothing.here", "something.else");

        Assert.Equal(before, this._config.Count());
    }

    [Fact]
    public void RenamingDoesNotTouchSimilarlyNamedSections()
    {
        this._config.Set("branch.track.remote", "a");
        this._config.Set("branch.track-local-two.remote", "b");

        GitConfig.RenameSection(this._repo, "branch.track", "branch.renamed");

        Assert.Equal("a", this._config.GetEntry("branch.renamed.remote").Value);
        Assert.Equal("b", this._config.GetEntry("branch.track-local-two.remote").Value);
        Assert.Equal(".", this._config.GetEntry("branch.track-local.remote").Value);
    }

    [Fact]
    public void InvalidArgumentsAreRejected()
    {
        Assert.Throws<ArgumentNullException>(() => GitConfig.RenameSection(null!, "a.b", "c.d"));
        Assert.Throws<ArgumentException>(() => GitConfig.RenameSection(this._repo, "", "c.d"));
    }

    #endregion
}
