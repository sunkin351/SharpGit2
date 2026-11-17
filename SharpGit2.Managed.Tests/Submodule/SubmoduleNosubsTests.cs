namespace SharpGit2.Managed.Tests.Submodule;

/// <summary>
/// The submodule APIs on a repository without submodules ("status").
/// </summary>
public class SubmoduleNosubsTests : SubmoduleTestBase
{
    public SubmoduleNosubsTests()
    {
        this.InitSandbox("status");
    }

    [Fact]
    public void Lookup()
    {
        Directory.CreateDirectory(this.R("status/subrepo"));
        this.MakeFile("status/subrepo/.git", "gitdir: ../.git");

        RefuteSubmoduleExists<GitSubmoduleNotFoundException>(this.Repo, "subdir");

        RefuteSubmoduleExists<GitSubmoduleExistsException>(this.Repo, "subrepo");

        RefuteSubmoduleExists<GitSubmoduleNotFoundException>(this.Repo, "subdir");

        RefuteSubmoduleExists<GitSubmoduleExistsException>(this.Repo, "subrepo");
    }

    [Fact]
    public void Foreach()
    {
        Assert.Empty(this.Repo.Submodules);
    }

    [Fact]
    public void Add()
    {
        var sm = this.Repo.Submodules.AddSetup("https://github.com/libgit2/libgit2.git", "submodules/libgit2", true);

        this.Repo.Submodules.Lookup("submodules/libgit2");

        _ = this.Repo.Submodules.ToList();
    }

    [Fact]
    public void AddAndDelete()
    {
        Assert.ThrowsAny<GitException>(() => this.Repo.Submodules.Lookup("libgit2"));
        Assert.ThrowsAny<GitException>(() => this.Repo.Submodules.Lookup("submodules/libgit2"));

        // create
        var sm = this.Repo.Submodules.AddSetup("https://github.com/libgit2/libgit2.git", "submodules/libgit2", true);
        Assert.Equal("submodules/libgit2", sm.Name);
        Assert.Equal("submodules/libgit2", sm.Path);

        string buf = File.ReadAllText(this.R("status/.gitmodules"));
        Assert.Contains("[submodule \"submodules/libgit2\"]", buf);
        Assert.Contains("path = submodules/libgit2", buf);

        // lookup
        Assert.ThrowsAny<GitException>(() => this.Repo.Submodules.Lookup("libgit2"));
        sm = this.Repo.Submodules.Lookup("submodules/libgit2");
        Assert.Equal("submodules/libgit2", sm.Name);
        Assert.Equal("submodules/libgit2", sm.Path);

        // update name
        this.MakeFile(
            "status/.gitmodules",
            "[submodule \"libgit2\"]\n" +
            "  path = submodules/libgit2\n" +
            "  url = https://github.com/libgit2/libgit2.git\n");

        sm = this.Repo.Submodules.Lookup("libgit2");
        Assert.Equal("libgit2", sm.Name);
        Assert.Equal("submodules/libgit2", sm.Path);
        this.Repo.Submodules.Lookup("submodules/libgit2");

        // revert name update
        this.MakeFile(
            "status/.gitmodules",
            "[submodule \"submodules/libgit2\"]\n" +
            "  path = submodules/libgit2\n" +
            "  url = https://github.com/libgit2/libgit2.git\n");

        Assert.ThrowsAny<GitException>(() => this.Repo.Submodules.Lookup("libgit2"));
        this.Repo.Submodules.Lookup("submodules/libgit2");

        // remove completely
        File.Delete(this.R("status/.gitmodules"));
        Assert.ThrowsAny<GitException>(() => this.Repo.Submodules.Lookup("libgit2"));
        Assert.ThrowsAny<GitException>(() => this.Repo.Submodules.Lookup("submodules/libgit2"));
    }

    [Fact]
    public void BadGitmodules()
    {
        this.MakeFile("status/.gitmodules", "[submodule \"foobar\"]\tpath=blargle\n\turl=\n\tbranch=\n\tupdate=flooble\n\n");

        this.MakeFile("status/.gitmodules", "[submodule \"foobar\"]\tpath=blargle\n\turl=\n\tbranch=\n\tupdate=rebase\n\n");

        AssertSubmoduleExists(this.Repo, "foobar");
        RefuteSubmoduleExists<GitSubmoduleNotFoundException>(this.Repo, "subdir");
    }

    [Fact]
    public void InvalidUpdateValue()
    {
        // The first .gitmodules of bad_gitmodules (an invalid "update") fails the lookup as invalid
        this.MakeFile("status/.gitmodules", "[submodule \"foobar\"]\tpath=blargle\n\turl=\n\tbranch=\n\tupdate=flooble\n\n");

        Assert.Throws<GitSubmoduleInvalidConfigException>(() => this.Repo.Submodules.Lookup("foobar"));
    }
}
