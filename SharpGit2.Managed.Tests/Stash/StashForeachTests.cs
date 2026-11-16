using SharpGit2.Managed.Stash;

namespace SharpGit2.Managed.Tests.Stash;

/// <summary>
/// Stash enumeration (<see cref="GitRepository.Stashes"/>).
/// </summary>
public class StashForeachTests : StashTestBase
{
    private static void AssertStashIds(GitRepository repo, params string[] expected)
    {
        var entries = repo.Stashes.ToList();

        Assert.Equal(expected, entries.Select(e => e.Id.ToString()));
        Assert.Equal(Enumerable.Range(0, expected.Length), entries.Select(e => e.Index));
    }

    [Fact]
    public void EnumeratingAEmptyRepositoryDoesntFail()
    {
        this.Repository = this.Init("stash");

        Assert.Empty(this.Repo.Stashes);
    }

    [Fact]
    public void CanEnumerateARepository()
    {
        this.Repository = this.Init("stash");

        this.SetupStash(this.Repo);

        this.Repo.Stashes.Save(Signature, null, GitStashFlags.None);

        AssertStashIds(this.Repo, "493568b7a2681187aaac8a58d3f1eab1527cba84");

        // Enumeration works with stashes saved with untracked files included
        this.Repo.Stashes.Save(Signature, null, GitStashFlags.IncludeUntracked);

        AssertStashIds(
            this.Repo,
            "7f89a8b15c878809c5c54d1ff8f8c9674154017b",
            "493568b7a2681187aaac8a58d3f1eab1527cba84");

        // Enumeration works with stashes saved with ignored files included
        this.Repo.Stashes.Save(Signature, null, GitStashFlags.IncludeIgnored);

        AssertStashIds(
            this.Repo,
            "c95599a8fef20a7e57582c6727b1a0d02e0a5828",
            "7f89a8b15c878809c5c54d1ff8f8c9674154017b",
            "493568b7a2681187aaac8a58d3f1eab1527cba84");
    }

    // Deleting a remote-tracking branch keeps the config of the local branch with the same name

    [Fact]
    public void EntriesCarryTheReflogMessages()
    {
        this.Repository = this.Init("stash");

        this.SetupStash(this.Repo);

        var first = this.Repo.Stashes.Save(Signature, "first", GitStashFlags.KeepAll);
        var second = this.Repo.Stashes.Save(Signature, "second", GitStashFlags.None);

        Assert.Equal(
            [new GitStashEntry(0, "On master: second", second), new GitStashEntry(1, "On master: first", first)],
            this.Repo.Stashes.ToArray());
    }
}
