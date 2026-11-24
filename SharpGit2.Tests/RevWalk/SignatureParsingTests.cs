namespace SharpGit2.Managed.Tests.RevWalk;

/// <summary>
/// Parsing of commit author and committer signatures in a walk.
/// </summary>
public sealed class SignatureParsingTests
{
    [Fact]
    public void DoNotChokeWhenNameContainsAngleBrackets()
    {
        using var repo = GitRepository.Open(SharpGit2BasicTests.Fixture("testrepo.git"));
        var walk = new GitRevWalk(repo);

        // The commit this branch points at has a committer name that contains angle brackets:
        // committer <Yu V. Bin Haacked> <foo@example.com> 1323847743 +0100
        var reference = repo.References.Lookup("refs/heads/haacked");
        var target = reference.DirectTarget;

        walk.Push(target);
        Assert.True(walk.Next(out _));

        var commit = repo.Objects.LookupCommit(in target);

        var signature = commit.Committer;
        Assert.Equal("foo@example.com", signature.Email);
        Assert.Equal("Yu V. Bin Haacked", signature.Name);
        Assert.Equal(1323847743, signature.When.ToUnixTimeSeconds());
        Assert.Equal(TimeSpan.FromMinutes(60), signature.When.Offset);
    }
}
