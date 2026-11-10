namespace SharpGit2.Managed.Tests;

/// <summary>
/// Repository creation.
/// </summary>
public class RepositoryInitTests : SharpGit2RepositoryTestBase
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HeadPointsToABranchUnderRefsHeads(bool bare)
    {
        // The initial branch name is written as "ref: refs/heads/<name>" in HEAD.
        this.CreateSandbox(nameof(RepositoryInitTests), null);

        this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, bare ? "repo.git" : "repo"), bare);

        string head = File.ReadAllText(Path.Combine(this.Repository.RepositoryPath, "HEAD"));

        Assert.StartsWith("ref: refs/heads/", head);
        Assert.EndsWith("\n", head);
        Assert.DoesNotContain("refs/heads/refs/", head);
    }
}
