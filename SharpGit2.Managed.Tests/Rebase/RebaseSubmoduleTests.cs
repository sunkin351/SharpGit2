using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Tests.Config;
using SharpGit2.Managed.Tests.Submodule;

namespace SharpGit2.Managed.Tests.Rebase;

/// <summary>
/// Rebases that touch submodules.
/// </summary>
/// <remarks>
/// Part of the search path collection: the submodule is cloned, which reads the global configuration.
/// </remarks>
[Collection(SearchPathCollection.Name)]
public class RebaseSubmoduleTests : SharpGit2RepositoryTestBase
{
    private static readonly GitSignature Signature = new("Rebaser", "rebaser@rebaser.rb", DateTimeOffset.FromUnixTimeSeconds(1405694510));

    private readonly FakeSearchPaths searchPaths;

    public RebaseSubmoduleTests()
    {
        this.InitSandbox(nameof(RebaseSubmoduleTests), null, "rebase-submodule");

        string home = Path.Combine(this.SandboxPath, "home");
        Directory.CreateDirectory(home);
        this.searchPaths = new FakeSearchPaths(home);

        var repo = this.Repository!;

        SubmoduleTestBase.RewriteGitmodules(repo.WorkingDirectory!);

        repo.Submodules.SetUrl("my-submodule", repo.RepositoryPath!);

        // The rewritten .gitmodules file must be committed
        var index = repo.Index;
        index.AddByPath(".gitmodules");
        index.Write();

        var treeId = index.WriteTree();
        var tree = repo.Objects.LookupTree(in treeId);

        var master = repo.GetHead()!;
        var parent = repo.Objects.LookupCommit(master.DirectTarget);

        var commitId = repo.Commits.Create(Signature, Signature, "Fixup .gitmodules", tree,
            new GitCommitCreateOptions { UpdateReference = master.ReferenceName }, parent);

        // And a final reset, for good measure
        repo.Reset(repo.Objects.LookupCommit(in commitId), GitResetType.Hard, new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force });
    }

    protected override void Dispose(bool disposing)
    {
        this.searchPaths.Dispose();

        base.Dispose(disposing);
    }

    [Fact]
    public async Task InitUntracked()
    {
        var repo = this.Repository!;

        var branch = repo.GetAnnotatedCommit(repo.References.Lookup("refs/heads/asparagus"));
        var upstream = repo.GetAnnotatedCommit(repo.References.Lookup("refs/heads/master"));

        var submodule = repo.Submodules.Lookup("my-submodule");
        await submodule.UpdateAsync(true, null, TestContext.Current.CancellationToken);

        File.WriteAllText(
            Path.Join(repo.WorkingDirectory!, "my-submodule", "untracked"),
            "An untracked file in a submodule should not block a rebase\n");

        repo.InitRebase(branch, upstream, null);

        Assert.Equal(GitRepositoryState.RebaseMerge, repo.State);
    }
}
