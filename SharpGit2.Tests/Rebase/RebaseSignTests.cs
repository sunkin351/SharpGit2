using System.Text;

using SharpGit2.Managed.Rebase;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Rebase;

/// <summary>
/// Signing of the rebased commits. The signer tests run through <see cref="GitRebaseOptions.Signer"/>, which replaces
/// the deprecated signing callback.
/// </summary>
public class RebaseSignTests : RebaseTestBase
{
    private const string GpgSignature =
        "-----BEGIN PGP SIGNATURE-----\n" +
        "\n" +
        "iQIzBAEBCgAdFiEEgVlDEfSlmKn0fvGgK++h5T2/ctIFAlwZcrAACgkQK++h5T2/\n" +
        "ctIPVhAA42RyZhMdKl5Bm0KtQco2scsukIg2y7tjSwhti91zDu3HQgpusjjo0fQx\n" +
        "ZzB+OrmlvQ9CDcGpZ0THIzXD8GRJoDMPqdrvZVrBWkGcHvw7/YPA8skzsjkauJ8W\n" +
        "7lzF5LCuHSS6OUmPT/+5hEHPin5PB3zhfszyC+Q7aujnIuPJMrKiMnUa+w1HWifM\n" +
        "km49OOygQ9S6NQoVuEQede22+c76DlDL7yFghGoo1f0sKCE/9LW6SEnwI/bWv9eo\n" +
        "nom5vOPrvQeJiYCQk+2DyWo8RdSxINtY+G9bPE4RXm+6ZgcXECPm9TYDIWpL36fC\n" +
        "jvtGLs98woWFElOziBMp5Tb630GMcSI+q5ivHfJ3WS5NKLYLHBNK4iSFN0/dgAnB\n" +
        "dj6GcKXKWnIBWn6ZM4o40pcM5KSRUUCLtA0ZmjJH4c4zx3X5fUxd+enwkf3e9VZO\n" +
        "fNKC/+xfq6NfoPUPK9+UnchHpJaJw7RG5tZS+sWCz2xpQ1y3/o49xImNyM3wnpvB\n" +
        "cRAZabqIHpZa9/DIUkELOtCzln6niqkjRgg3M/YCCNznwV+0RNgz87VtyTPerdef\n" +
        "xrqn0+ROMF6ebVqIs6PPtuPkxnAJu7TMKXVB5rFnAewS24e6cIGFzeIA7810py3l\n" +
        "cttVRsdOoego+fiy08eFE+aJIeYiINRGhqOBTsuqG4jIdpdKxPE=\n" +
        "=KbsY\n" +
        "-----END PGP SIGNATURE-----";

    private const string UnsignedHeader =
        "tree cd99b26250099fc38d30bfaed7797a7275ed3366\n" +
        "parent f87d14a4a236582a0278a916340a793714256864\n" +
        "author Edward Thomson <ethomson@edwardthomson.com> 1405625055 -0400\n" +
        "committer Rebaser <rebaser@rebaser.rb> 1405694510 +0000\n";

    private const string GpgSignedHeader =
        UnsignedHeader +
        "gpgsig -----BEGIN PGP SIGNATURE-----\n" +
        " \n" +
        " iQIzBAEBCgAdFiEEgVlDEfSlmKn0fvGgK++h5T2/ctIFAlwZcrAACgkQK++h5T2/\n" +
        " ctIPVhAA42RyZhMdKl5Bm0KtQco2scsukIg2y7tjSwhti91zDu3HQgpusjjo0fQx\n" +
        " ZzB+OrmlvQ9CDcGpZ0THIzXD8GRJoDMPqdrvZVrBWkGcHvw7/YPA8skzsjkauJ8W\n" +
        " 7lzF5LCuHSS6OUmPT/+5hEHPin5PB3zhfszyC+Q7aujnIuPJMrKiMnUa+w1HWifM\n" +
        " km49OOygQ9S6NQoVuEQede22+c76DlDL7yFghGoo1f0sKCE/9LW6SEnwI/bWv9eo\n" +
        " nom5vOPrvQeJiYCQk+2DyWo8RdSxINtY+G9bPE4RXm+6ZgcXECPm9TYDIWpL36fC\n" +
        " jvtGLs98woWFElOziBMp5Tb630GMcSI+q5ivHfJ3WS5NKLYLHBNK4iSFN0/dgAnB\n" +
        " dj6GcKXKWnIBWn6ZM4o40pcM5KSRUUCLtA0ZmjJH4c4zx3X5fUxd+enwkf3e9VZO\n" +
        " fNKC/+xfq6NfoPUPK9+UnchHpJaJw7RG5tZS+sWCz2xpQ1y3/o49xImNyM3wnpvB\n" +
        " cRAZabqIHpZa9/DIUkELOtCzln6niqkjRgg3M/YCCNznwV+0RNgz87VtyTPerdef\n" +
        " xrqn0+ROMF6ebVqIs6PPtuPkxnAJu7TMKXVB5rFnAewS24e6cIGFzeIA7810py3l\n" +
        " cttVRsdOoego+fiy08eFE+aJIeYiINRGhqOBTsuqG4jIdpdKxPE=\n" +
        " =KbsY\n" +
        " -----END PGP SIGNATURE-----\n";

    private const string ExpectedCommitContent = UnsignedHeader + "\nModification 3 to gravy\n";

    /// <summary>
    /// <c>git checkout gravy ; git rebase --merge veal</c>: applies and commits the one operation, and checks the
    /// commit.
    /// </summary>
    private void RebaseGravyOntoVeal(GitRebaseOptions options, string expectedId, string expectedRawHeader)
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/gravy"), this.FromRef("refs/heads/veal"), null, options);

        Assert.True(rebase.Next(out _));
        var commitId = rebase.Commit(Signature);

        Assert.Equal(Id(expectedId), commitId);
        Assert.Equal(expectedRawHeader, this.RawHeader(in commitId));

        Assert.False(rebase.Next(out _));
    }

    // A commit-create callback that passes the commit through unchanged
    private static GitObjectID? CreatePassthrough(
        GitRepository repository, GitSignature author, GitSignature committer, GitCommitMessage message,
        string? messageEncoding, GitTree tree, ReadOnlySpan<GitCommit> parents) => null;

    [Fact]
    public void PassthroughCreateCallback()
    {
        this.RebaseGravyOntoVeal(
            new GitRebaseOptions { CommitCreate = CreatePassthrough },
            "129183968a65abd6c52da35bff43325001bfc630",
            UnsignedHeader);
    }

    // A commit-create callback that signs the commit with GPG
    private static GitObjectID? CreateSignedGpg(
        GitRepository repository, GitSignature author, GitSignature committer, GitCommitMessage message,
        string? messageEncoding, GitTree tree, ReadOnlySpan<GitCommit> parents)
    {
        byte[] commitContent = message is byte[] bytes
            ? repository.Commits.CreateBuffer(author, committer, bytes, messageEncoding, tree, parents)
            : repository.Commits.CreateBuffer(author, committer, message is string text ? text : "", tree, parents);

        return repository.Commits.CreateWithSignature(commitContent, Encoding.UTF8.GetBytes(GpgSignature));
    }

    [Fact]
    public void CreateGpgSigned()
    {
        this.RebaseGravyOntoVeal(
            new GitRebaseOptions { CommitCreate = CreateSignedGpg },
            "bf78348e45c8286f52b760f1db15cb6da030f2ef",
            GpgSignedHeader);
    }

    private sealed class CallbackException() : Exception("The callback failed.");

    [Fact]
    public void CreatePropagatesError()
    {
        var options = new GitRebaseOptions
        {
            CommitCreate = (_, _, _, _, _, _, _) => throw new CallbackException(),
        };

        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/gravy"), this.FromRef("refs/heads/veal"), null, options);

        Assert.True(rebase.Next(out _));
        Assert.Throws<CallbackException>(() => rebase.Commit(Signature));

        // Nothing was committed
        Assert.Equal(Id("f87d14a4a236582a0278a916340a793714256864"), this.HeadId);
        Assert.False(File.Exists(this.StatePath("rewritten")));
    }

    // A signer that passes the commit through unsigned
    private static bool SignPassthrough(GitRepository repository, ReadOnlySpan<byte> commitContent, GitCommitSignatureBuilder builder)
    {
        Assert.Equal(ExpectedCommitContent, Encoding.UTF8.GetString(commitContent));

        return false;
    }

    [Fact]
    public void PassthroughSigner()
    {
        this.RebaseGravyOntoVeal(
            new GitRebaseOptions { Signer = SignPassthrough },
            "129183968a65abd6c52da35bff43325001bfc630",
            UnsignedHeader);
    }

    // A signer that signs the commit with GPG
    private static bool SignGpg(GitRepository repository, ReadOnlySpan<byte> commitContent, GitCommitSignatureBuilder builder)
    {
        Assert.Equal(ExpectedCommitContent, Encoding.UTF8.GetString(commitContent));

        builder.AddHeader("gpgsig", GpgSignature);
        return true;
    }

    [Fact]
    public void GpgWithNoField()
    {
        this.RebaseGravyOntoVeal(
            new GitRebaseOptions { Signer = SignGpg },
            "bf78348e45c8286f52b760f1db15cb6da030f2ef",
            GpgSignedHeader);
    }

    // A signer whose signature is written under a custom header
    private static bool SignMagicField(GitRepository repository, ReadOnlySpan<byte> commitContent, GitCommitSignatureBuilder builder)
    {
        Assert.Equal(ExpectedCommitContent, Encoding.UTF8.GetString(commitContent));

        builder.AddHeader("magicsig", "magic word: pretty please");
        return true;
    }

    [Fact]
    public void CustomSignatureField()
    {
        this.RebaseGravyOntoVeal(
            new GitRebaseOptions { Signer = SignMagicField },
            "f46a4a8d26ae411b02aa61b7d69576627f4a1e1c",
            UnsignedHeader + "magicsig magic word: pretty please\n");
    }

    [Fact]
    public void CreateCallbackReceivesTheCommit()
    {
        int calls = 0;

        var options = new GitRebaseOptions
        {
            CommitCreate = (repository, author, committer, message, messageEncoding, tree, parents) =>
            {
                calls++;

                Assert.Same(this.Repo, repository);
                AssertSignature(new GitSignature("Edward Thomson", "ethomson@edwardthomson.com",
                    DateTimeOffset.FromUnixTimeSeconds(1405625055).ToOffset(TimeSpan.FromHours(-4))), author);
                AssertSignature(Signature, committer);
                Assert.Equal("Modification 3 to gravy\n", message is string text ? text : null);
                Assert.Null(messageEncoding);
                Assert.Equal(Id("cd99b26250099fc38d30bfaed7797a7275ed3366"), tree.ObjectID);
                Assert.Equal([Id("f87d14a4a236582a0278a916340a793714256864")], parents.ToArray().Select(parent => parent.ObjectID));

                return null;
            },
        };

        this.RebaseGravyOntoVeal(options, "129183968a65abd6c52da35bff43325001bfc630", UnsignedHeader);

        Assert.Equal(1, calls);
    }

    [Fact]
    public void CreateCallbackGetsTheGivenMessageAndAuthor()
    {
        var author = new GitSignature("Someone Else", "someone@example.com", DateTimeOffset.FromUnixTimeSeconds(1500000000));
        string? seenMessage = null;
        string? seenEncoding = "unset";
        GitSignature seenAuthor = default;

        var options = new GitRebaseOptions
        {
            CommitCreate = (_, author, _, message, messageEncoding, _, _) =>
            {
                seenAuthor = author;
                seenMessage = message is string text ? text : null;
                seenEncoding = messageEncoding;
                return null;
            },
        };

        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/gravy"), this.FromRef("refs/heads/veal"), null, options);

        Assert.True(rebase.Next(out _));
        var commitId = rebase.Commit(Signature, author, "Grüße\n", Encoding.Latin1);

        AssertSignature(author, seenAuthor);
        Assert.Equal("Grüße\n", seenMessage);
        Assert.Equal("iso-8859-1", seenEncoding);

        // Written in the given encoding
        var commit = this.LookupCommit(in commitId);
        Assert.Equal("iso-8859-1", commit.MessageEncoding);
        Assert.Equal("Grüße\n", MessageOf(commit));
        AssertSignature(author, commit.Author);
    }

    [Fact]
    public void CreateCallbackCommitIsUsed()
    {
        var options = new GitRebaseOptions
        {
            CommitCreate = (repository, author, committer, _, _, tree, parents) =>
                repository.Commits.Create(author, committer, "Rewritten by the callback\n", tree, parents),
        };

        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/gravy"), this.FromRef("refs/heads/veal"), null, options);

        Assert.True(rebase.Next(out _));
        var commitId = rebase.Commit(Signature);

        Assert.Equal("Rewritten by the callback\n", MessageOf(this.LookupCommit(in commitId)));
        Assert.Equal(commitId, this.HeadId);
        Assert.Equal("rebase: Rewritten by the callback", this.Repo.ReferenceLogs.Read("HEAD")[0].Message);
        this.AssertStateFile($"d616d97082eb7bb2dc6f180a7cca940993b7a56f {commitId}\n", "rewritten");
    }

    // The signer is only used when there's no commit-create callback, even when that passes through
    [Fact]
    public void SignerIsNotUsedWithACreateCallback()
    {
        bool signed = false;

        var options = new GitRebaseOptions
        {
            CommitCreate = CreatePassthrough,
            Signer = (_, _, _) => signed = true,
        };

        this.RebaseGravyOntoVeal(options, "129183968a65abd6c52da35bff43325001bfc630", UnsignedHeader);

        Assert.False(signed);
    }

    [Fact]
    public void UndecodableMessagesReachTheCallbackAsBytes()
    {
        // A commit on veal whose message isn't valid UTF-8, without an encoding header
        var repo = this.Repo;
        var veal = repo.Objects.LookupCommit(Id("f87d14a4a236582a0278a916340a793714256864"));
        var gravy = repo.Objects.LookupCommit(Id("d616d97082eb7bb2dc6f180a7cca940993b7a56f"));

        byte[] latin1 = [(byte)'G', (byte)'r', 0xFC, 0xDF, (byte)'e', (byte)'\n'];
        var commitId = repo.Commits.Create(gravy.Author, gravy.Committer, latin1, null, gravy.GetTree(), gravy.GetParent(0));
        repo.References.Create("refs/heads/latin1", in commitId, false);

        byte[]? seen = null;

        var options = new GitRebaseOptions
        {
            CommitCreate = (repository, author, committer, message, messageEncoding, tree, parents) =>
            {
                seen = message is byte[] bytes ? bytes : null;
                return CreateSignedGpg(repository, author, committer, message, messageEncoding, tree, parents);
            },
        };

        var rebase = repo.InitRebase(this.FromRef("refs/heads/latin1"), this.FromRef("refs/heads/veal"), null, options);

        Assert.True(rebase.Next(out _));
        var rebasedId = rebase.Commit(Signature);

        Assert.Equal(latin1, seen);

        var rebased = this.LookupCommit(in rebasedId);
        Assert.Equal(latin1, rebased.Message is byte[] bytes ? bytes : null);
        Assert.Equal([veal.ObjectID], rebased.Parents);
        Assert.Contains("gpgsig ", this.RawHeader(in rebasedId));
    }
}
