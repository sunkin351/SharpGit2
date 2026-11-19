using SharpGit2.Managed.RefSpec;
using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed.Tests.Network;

/// <summary>
/// Parsing, transforming and matching refspecs.
/// </summary>
public class RefSpecsTests
{
    [Theory]
    [InlineData(GitDirection.Push, "", false)]
    [InlineData(GitDirection.Push, ":", true)]
    [InlineData(GitDirection.Push, "::", false)]
    [InlineData(GitDirection.Push, "+:", true)]
    [InlineData(GitDirection.Fetch, "", true)]
    [InlineData(GitDirection.Fetch, ":", true)]
    [InlineData(GitDirection.Fetch, "::", false)]
    [InlineData(GitDirection.Push, "refs/heads/*:refs/remotes/frotz/*", true)]
    [InlineData(GitDirection.Push, "refs/heads/*:refs/remotes/frotz", false)]
    [InlineData(GitDirection.Push, "refs/heads:refs/remotes/frotz/*", false)]
    [InlineData(GitDirection.Push, "refs/heads/master:refs/remotes/frotz/xyzzy", true)]
    [InlineData(GitDirection.Fetch, "refs/heads/*:refs/remotes/frotz/*", true)]
    [InlineData(GitDirection.Fetch, "refs/heads/*:refs/remotes/frotz", false)]
    [InlineData(GitDirection.Fetch, "refs/heads:refs/remotes/frotz/*", false)]
    [InlineData(GitDirection.Fetch, "refs/heads/master:refs/remotes/frotz/xyzzy", true)]
    [InlineData(GitDirection.Fetch, "refs/heads/master::refs/remotes/frotz/xyzzy", false)]
    [InlineData(GitDirection.Fetch, "refs/heads/maste :refs/remotes/frotz/xyzzy", false)]
    [InlineData(GitDirection.Push, "master~1:refs/remotes/frotz/backup", true)]
    [InlineData(GitDirection.Fetch, "master~1:refs/remotes/frotz/backup", false)]
    [InlineData(GitDirection.Push, "HEAD~4:refs/remotes/frotz/new", true)]
    [InlineData(GitDirection.Fetch, "HEAD~4:refs/remotes/frotz/new", false)]
    [InlineData(GitDirection.Push, "HEAD", true)]
    [InlineData(GitDirection.Fetch, "HEAD", true)]
    [InlineData(GitDirection.Push, "refs/heads/ nitfol", false)]
    [InlineData(GitDirection.Fetch, "refs/heads/ nitfol", false)]
    [InlineData(GitDirection.Push, "HEAD:", false)]
    [InlineData(GitDirection.Fetch, "HEAD:", true)]
    [InlineData(GitDirection.Push, "refs/heads/ nitfol:", false)]
    [InlineData(GitDirection.Fetch, "refs/heads/ nitfol:", false)]
    [InlineData(GitDirection.Push, ":refs/remotes/frotz/deleteme", true)]
    [InlineData(GitDirection.Fetch, ":refs/remotes/frotz/HEAD-to-me", true)]
    [InlineData(GitDirection.Push, ":refs/remotes/frotz/delete me", false)]
    [InlineData(GitDirection.Fetch, ":refs/remotes/frotz/HEAD to me", false)]
    [InlineData(GitDirection.Fetch, "refs/heads/*/for-linus:refs/remotes/mine/*-blah", true)]
    [InlineData(GitDirection.Push, "refs/heads/*/for-linus:refs/remotes/mine/*-blah", true)]
    [InlineData(GitDirection.Fetch, "refs/heads*/for-linus:refs/remotes/mine/*", true)]
    [InlineData(GitDirection.Push, "refs/heads*/for-linus:refs/remotes/mine/*", true)]
    [InlineData(GitDirection.Fetch, "refs/heads/*/*/for-linus:refs/remotes/mine/*", false)]
    [InlineData(GitDirection.Push, "refs/heads/*/*/for-linus:refs/remotes/mine/*", false)]
    [InlineData(GitDirection.Fetch, "refs/heads/*g*/for-linus:refs/remotes/mine/*", false)]
    [InlineData(GitDirection.Push, "refs/heads/*g*/for-linus:refs/remotes/mine/*", false)]
    [InlineData(GitDirection.Fetch, "refs/heads/*/for-linus:refs/remotes/mine/*", true)]
    [InlineData(GitDirection.Push, "refs/heads/*/for-linus:refs/remotes/mine/*", true)]
    [InlineData(GitDirection.Fetch, "master", true)]
    [InlineData(GitDirection.Push, "master", true)]
    [InlineData(GitDirection.Fetch, "refs/pull/*/head:refs/remotes/origin/pr/*", true)]
    public void Parsing(GitDirection direction, string input, bool isExpectedToBeValid)
    {
        Assert.Equal(isExpectedToBeValid, GitRefSpec.TryParse(input, direction == GitDirection.Fetch, out _));

        if (isExpectedToBeValid)
        {
            _ = GitRefSpec.Parse(input, direction == GitDirection.Fetch);
        }
        else
        {
            Assert.Throws<ArgumentException>(() => GitRefSpec.Parse(input, direction == GitDirection.Fetch));
        }
    }

    // Transforms: a star in the middle, a loosened star, a nested star, and a refspec without a destination.
    [Theory]
    [InlineData("refs/pull/*/head:refs/remotes/origin/pr/*", "refs/pull/23/head", "refs/remotes/origin/pr/23")]
    [InlineData("refs/heads/*:refs/remotes/origin/*", "refs/heads/master", "refs/remotes/origin/master")]
    [InlineData("refs/heads/*:refs/remotes/origin/*", "refs/heads/user/feature", "refs/remotes/origin/user/feature")]
    [InlineData("refs/heads/*:refs/heads/*", "refs/heads/master", "refs/heads/master")]
    [InlineData("refs/heads/*:refs/heads/*", "refs/heads/user/feature", "refs/heads/user/feature")]
    [InlineData("refs/*:refs/*", "refs/heads/master", "refs/heads/master")]
    [InlineData("refs/heads/branch-*:refs/remotes/origin/branch-*", "refs/heads/branch-a", "refs/remotes/origin/branch-a")]
    [InlineData("refs/heads/branch-*/head:refs/remotes/origin/branch-*/head", "refs/heads/branch-a/head", "refs/remotes/origin/branch-a/head")]
    [InlineData("refs/heads/x*x/for-linus:refs/remotes/mine/*", "refs/heads/xbranchx/for-linus", "refs/remotes/mine/branch")]
    [InlineData("refs/heads/master:", "refs/heads/master", "")]
    public void ValidTransformation(string refSpec, string name, string expectedResult)
    {
        Assert.True(GitRefSpec.TryParse(refSpec, true, out var spec));

        Assert.True(spec.TryTransform(name, out var actualResult));

        Assert.Equal(expectedResult, actualResult);
    }

    [Theory]
    [InlineData("refs/heads/*:refs/remotes/origin/*", "master")]
    [InlineData("refs/heads/*:refs/remotes/origin/*", "refs/headz/master")]
    public void InvalidTransformation(string refSpec, string name)
    {
        Assert.True(GitRefSpec.TryParse(refSpec, true, out var spec));

        Assert.False(spec.TryTransform(name, out var result));

        Assert.Null(result);
    }

    [Theory]
    [InlineData("refs/heads/*:refs/remotes/origin/*", "master")]
    [InlineData("refs/heads/*:refs/remotes/origin/*", "refs/remotes/o/master")]
    public void InvalidReverseTransformation(string refSpec, string name)
    {
        Assert.True(GitRefSpec.TryParse(refSpec, true, out var spec));

        Assert.False(spec.TryTransformReverse(name, out var result));

        Assert.Null(result);
    }

    [Fact]
    public void Matching()
    {
        var spec = GitRefSpec.Parse(":", false);

        Assert.Equal(":", spec.InputString);
        Assert.Equal("", spec.Source);
        Assert.Equal("", spec.Destination);
    }

    [Fact]
    public void ParseFree()
    {
        Assert.Throws<ArgumentException>(() => GitRefSpec.Parse("", false));
        Assert.Throws<ArgumentException>(() => GitRefSpec.Parse(":::", false));

        Assert.NotNull(GitRefSpec.Parse("HEAD:", true));
    }
}
