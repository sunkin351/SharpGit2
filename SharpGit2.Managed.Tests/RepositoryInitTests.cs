using SharpGit2.Managed.Internal;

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

        string head = File.ReadAllText(Path.Combine(this.Repository.RepositoryPath!, "HEAD"));

        Assert.StartsWith("ref: refs/heads/", head);
        Assert.EndsWith("\n", head);
        Assert.DoesNotContain("refs/heads/refs/", head);
    }

    [Fact]
    public void DetectPrecomposeUnicodeRequired()
    {
        // core.precomposeunicode isn't written at all on platforms that don't precompose.
        this.CreateSandbox(nameof(RepositoryInitTests), null);

        bool? expected = null;

        if (GitPath.PrecomposeUnicodeSupported)
        {
            string composed = Path.Combine(this.SandboxPath, "\u1E31\u1E77\u1E53n");
            string decomposed = Path.Combine(this.SandboxPath, "k\u0301u\u032Do\u0304\u0301n");

            File.WriteAllText(composed, "whatever\n");
            expected = File.Exists(decomposed);
            File.Delete(composed);
        }

        this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "repo"), false);

        Assert.Equal(expected, this.Repository.Config.GetBoolean("core.precomposeunicode"));
    }
}
