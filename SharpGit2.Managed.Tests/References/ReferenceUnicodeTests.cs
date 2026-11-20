using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.References;

/// <summary>
/// Reference names with Unicode characters.
/// </summary>
public class ReferenceUnicodeTests : SharpGit2RepositoryTestBase
{
    public ReferenceUnicodeTests()
    {
        this.InitSandbox(nameof(ReferenceUnicodeTests), null, "testrepo.git");
    }

    [Fact]
    public void CreateAndLookup()
    {
        const string RefName = "refs/heads/Ångström";
        const string RefNameDecomposed = "refs/heads/Ångström";
        const string Master = "refs/heads/master";

        // Create the reference
        var ref0 = this.Repository!.References.Lookup(Master);
        var ref1 = this.Repository.References.Create(RefName, in ref0.DirectTarget, false, null);
        Assert.Equal(RefName, ref1.ReferenceName);

        // Look the reference up in another instance of the repository
        using var repo2 = GitRepository.Open(this.Repository.RepositoryPath!);

        var ref2 = repo2.References.Lookup(RefName);
        Assert.Equal(ref1.DirectTarget, ref2.DirectTarget);
        Assert.Equal(RefName, ref2.ReferenceName);

        if (GitPath.PrecomposeUnicodeSupported)
        {
            // Look up the reference by its decomposed Unicode name
            ref2 = repo2.References.Lookup(RefNameDecomposed);
            Assert.Equal(ref1.DirectTarget, ref2.DirectTarget);
            Assert.Equal(RefName, ref2.ReferenceName);
        }
        else
        {
            // Like core git off macOS, the decomposed name isn't precomposed, so it's a different
            // (nonexistent) reference, even with core.precomposeunicode set.
            repo2.Config.Set("core.precomposeunicode", true);

            Assert.False(repo2.References.TryLookup(RefNameDecomposed, out _));
        }
    }
}
