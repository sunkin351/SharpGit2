namespace SharpGit2.Managed.Tests.Submodule;

/// <summary>
/// Submodule init, on the "submodule_simple" fixture.
/// </summary>
public class SubmoduleInitTests : SubmoduleTestBase
{
    public SubmoduleInitTests()
    {
        this.SetupFixtureSubmoduleSimple();
    }

    // The parent of the workdir, plus "/testrepo.git"
    private string ExpectedAbsoluteUrl()
        => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(this.Repo.WorkingDirectory!))!.Replace('\\', '/') + "/testrepo.git";

    private void AssertConfiguredUrl(string expected)
    {
        Assert.Equal(expected, this.Repo.Config.CreateSnapshot().GetString("submodule.testrepo.url"));
    }

    [Fact]
    public void AbsoluteUrl()
    {
        string absoluteUrl = this.ExpectedAbsoluteUrl();

        // write the absolute url to the .gitmodules file
        this.Repo.Submodules.SetUrl("testrepo", absoluteUrl);

        var sm = this.Repo.Submodules.Lookup("testrepo");

        // Checks that .gitmodules holds an absolute path
        Assert.Equal(absoluteUrl, sm.Url);

        // Init, then verify the absolute path is written to .git/config
        sm.Init(false);

        this.AssertConfiguredUrl(absoluteUrl);
    }

    [Fact]
    public void RelativeUrl()
    {
        string absoluteUrl = this.ExpectedAbsoluteUrl();

        var sm = this.Repo.Submodules.Lookup("testrepo");

        // verify that the .gitmodules is set with a relative path
        Assert.Equal("../testrepo.git", sm.Url);

        // Init, then verify the absolute path is written to .git/config
        sm.Init(false);

        this.AssertConfiguredUrl(absoluteUrl);
    }

    [Fact]
    public void RelativeUrlDetachedHead()
    {
        // Detach HEAD in the parent repository.
        this.Repo.SetHeadDetached(this.Repo.GetHead()!.DirectTarget);

        string absoluteUrl = this.ExpectedAbsoluteUrl();

        var sm = this.Repo.Submodules.Lookup("testrepo");

        Assert.Equal("../testrepo.git", sm.Url);

        sm.Init(false);

        this.AssertConfiguredUrl(absoluteUrl);
    }

    [Fact]
    public void InitDoesNotOverwrite()
    {
        // Without overwrite, a URL that is already configured is kept
        this.Repo.Config.Set("submodule.testrepo.url", "https://example.com/kept.git");

        var sm = this.Repo.Submodules.Lookup("testrepo");

        sm.Init(false);
        this.AssertConfiguredUrl("https://example.com/kept.git");

        sm.Init(true);
        this.AssertConfiguredUrl(this.ExpectedAbsoluteUrl());
    }
}
