using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed.Tests.Network;

/// <summary>
/// Reading and writing FETCH_HEAD without a network: the entries, their merge flags, and the errors in
/// malformed files.
/// </summary>
public class FetchHeadTests : SharpGit2RepositoryTestBase
{
    private const string Url = "https://github.com/libgit2/TestGitRepository";

    private const string FetchHeadWildcardDataLocal =
        "49322bb17d3acc9146f98c97d078513228bbf3c0\t\tbranch 'master' of https://github.com/libgit2/TestGitRepository\n" +
        "0966a434eb1a025db6b71485ab63a3bfbea520b6\tnot-for-merge\tbranch 'first-merge' of https://github.com/libgit2/TestGitRepository\n" +
        "42e4e7c5e507e113ebbb7801b16b52cf867b7ce1\tnot-for-merge\tbranch 'no-parent' of https://github.com/libgit2/TestGitRepository\n" +
        "d96c4e80345534eccee5ac7b07fc7603b56124cb\tnot-for-merge\ttag 'annotated_tag' of https://github.com/libgit2/TestGitRepository\n" +
        "55a1a760df4b86a02094a904dfa511deb5655905\tnot-for-merge\ttag 'blob' of https://github.com/libgit2/TestGitRepository\n" +
        "8f50ba15d49353813cc6e20298002c0d17b0a9ee\tnot-for-merge\ttag 'commit_tree' of https://github.com/libgit2/TestGitRepository\n";

    private const string FetchHeadQuoteData =
        "0966a434eb1a025db6b71485ab63a3bfbea520b6\t\tbranch 'first's-merge' of https://github.com/libgit2/TestGitRepository\n";

    private static GitObjectID Oid(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    private string FetchHeadPath => Path.Combine(this.Repository!.RepositoryPath!, "FETCH_HEAD");

    private void InitTest1()
    {
        this.CreateSandbox(nameof(FetchHeadTests), null);
        this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "test1"), false);
    }

    private void RewriteFetchHead(string contents) => File.WriteAllText(this.FetchHeadPath, contents);

    private List<GitFetchHeadEntry> PopulateFetchHead()
    {
        var entries = new List<GitFetchHeadEntry>
        {
            GitFetchHead.CreateEntry(Oid("49322bb17d3acc9146f98c97d078513228bbf3c0"), true, "refs/heads/master", Url),
            GitFetchHead.CreateEntry(Oid("0966a434eb1a025db6b71485ab63a3bfbea520b6"), false, "refs/heads/first-merge", Url),
            GitFetchHead.CreateEntry(Oid("42e4e7c5e507e113ebbb7801b16b52cf867b7ce1"), false, "refs/heads/no-parent", Url),
            GitFetchHead.CreateEntry(Oid("d96c4e80345534eccee5ac7b07fc7603b56124cb"), false, "refs/tags/annotated_tag", Url),
            GitFetchHead.CreateEntry(Oid("55a1a760df4b86a02094a904dfa511deb5655905"), false, "refs/tags/blob", Url),
            GitFetchHead.CreateEntry(Oid("8f50ba15d49353813cc6e20298002c0d17b0a9ee"), false, "refs/tags/commit_tree", Url),
        };

        GitFetchHead.Write(this.Repository!, [.. entries]);

        return entries;
    }

    [Fact]
    public void Write()
    {
        this.InitTest1();

        this.PopulateFetchHead();

        Assert.Equal(FetchHeadWildcardDataLocal, File.ReadAllText(this.FetchHeadPath));
    }

    [Fact]
    public void Read()
    {
        this.InitTest1();

        var expected = this.PopulateFetchHead();

        Assert.Equal(expected, this.Repository!.ReadFetchHead());
    }

    [Fact]
    public void ReadOldStyle()
    {
        this.InitTest1();
        this.RewriteFetchHead("49322bb17d3acc9146f98c97d078513228bbf3c0\n");

        var entry = Assert.Single(this.Repository!.ReadFetchHead());

        Assert.Null(entry.ReferenceName);
        Assert.Null(entry.RemoteUrl);
        Assert.Equal(Oid("49322bb17d3acc9146f98c97d078513228bbf3c0"), entry.Oid);
        Assert.True(entry.IsMerge);
    }

    [Fact]
    public void TypeMissing()
    {
        this.InitTest1();
        this.RewriteFetchHead("49322bb17d3acc9146f98c97d078513228bbf3c0\tnot-for-merge\t'name' of remote_url\n");

        var entry = Assert.Single(this.Repository!.ReadFetchHead());

        Assert.Equal("name", entry.ReferenceName);
        Assert.Equal("remote_url", entry.RemoteUrl);
        Assert.Equal(Oid("49322bb17d3acc9146f98c97d078513228bbf3c0"), entry.Oid);
        Assert.False(entry.IsMerge);
    }

    [Fact]
    public void NameMissing()
    {
        this.InitTest1();
        this.RewriteFetchHead("49322bb17d3acc9146f98c97d078513228bbf3c0\tnot-for-merge\tremote_url\n");

        var entry = Assert.Single(this.Repository!.ReadFetchHead());

        Assert.Null(entry.ReferenceName);
        Assert.Equal("remote_url", entry.RemoteUrl);
        Assert.Equal(Oid("49322bb17d3acc9146f98c97d078513228bbf3c0"), entry.Oid);
        Assert.False(entry.IsMerge);
    }

    [Fact]
    public void Nonexistent()
    {
        this.InitTest1();

        Assert.Throws<FileNotFoundException>(() => this.Repository!.ReadFetchHead());
    }

    [Fact]
    public void InvalidUnterminatedLastLine()
    {
        this.InitTest1();
        this.RewriteFetchHead("unterminated");

        Assert.Throws<GitFetchHeadException>(() => this.Repository!.ReadFetchHead());
    }

    [Fact]
    public void InvalidOid()
    {
        this.InitTest1();
        this.RewriteFetchHead("shortoid\n");

        Assert.Throws<GitFetchHeadException>(() => this.Repository!.ReadFetchHead());
    }

    [Fact]
    public void InvalidForMerge()
    {
        this.InitTest1();
        this.RewriteFetchHead("49322bb17d3acc9146f98c97d078513228bbf3c0\tinvalid-merge\t\n");

        var error = Assert.Throws<GitFetchHeadException>(() => this.Repository!.ReadFetchHead());
        Assert.StartsWith("invalid for-merge", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void InvalidDescription()
    {
        this.InitTest1();
        this.RewriteFetchHead("49322bb17d3acc9146f98c97d078513228bbf3c0\tnot-for-merge\n");

        var error = Assert.Throws<GitFetchHeadException>(() => this.Repository!.ReadFetchHead());
        Assert.StartsWith("invalid description", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UnbornWithUpstream()
    {
        // Create an empty repo to clone from
        this.CreateSandbox(nameof(FetchHeadTests), null);
        GitRepository.InitRepository(Path.Combine(this.SandboxPath, "test1"), false).Dispose();

        this.Repository = await GitRepository.CloneAsync(Path.Combine(this.SandboxPath, "test1"), Path.Combine(this.SandboxPath, "repowithunborn"));

        // Simulates a push by switching to a repository that has refs.
        this.Repository.Remotes.SetUrl("origin", Fixture("testrepo.git"));

        using (var remote = this.Repository.Remotes.Lookup("origin"))
        {
            await remote.FetchAsync();
        }

        // Asserts that master is marked for merge.
        Assert.Contains(this.Repository.ReadFetchHead(), entry => entry.ReferenceName == "refs/heads/master" && entry.IsMerge);
    }

    [Fact]
    public async Task FetchIntoRepoWithSymrefs()
    {
        this.InitSandbox(nameof(FetchHeadTests), null, "empty_standard_repo");

        // Covers a repository whose refdb has at least one symbolic reference.
        this.Repository.References.Create("refs/heads/symref", "refs/heads/master", false);

        this.Repository.Remotes.SetUrl("origin", Fixture("testrepo.git"));

        using var remote = this.Repository.Remotes.Lookup("origin");
        await remote.FetchAsync();
    }

    [Fact]
    public async Task FetchIntoRepoWithInvalidHead()
    {
        this.InitTest1();

        // HEAD pointing to nonexistent branch
        File.WriteAllText(Path.Combine(this.Repository!.RepositoryPath!, "HEAD"), "ref: refs/heads/\n");

        // The test turns off validation of symbolic reference targets, which is on by default. The local transport
        // completes synchronously, so the thread-local override covers the whole fetch.
        GitOptions.OverrideForThread(new LenientDirectoryValidation());

        try
        {
            using var remote = GitRemote.CreateAnonymous(this.Repository, Fixture("testrepo.git"));
            await remote.FetchAsync(["refs/heads/*:refs/remotes/origin/*"]);

            Assert.All(this.Repository.ReadFetchHead(), entry => Assert.False(entry.IsMerge));
        }
        finally
        {
            GitOptions.OverrideForThread(null);
        }
    }

    [Fact]
    public void QuoteInBranchName()
    {
        this.InitTest1();
        this.RewriteFetchHead(FetchHeadQuoteData);

        Assert.Single(this.Repository!.ReadFetchHead());
    }

    [Fact]
    public async Task CreateWhenRefSpecsGiven()
    {
        this.InitTest1();

        using var remote = this.Repository!.Remotes.Create("origin", Fixture("testrepo.git"));

        Assert.False(File.Exists(this.FetchHeadPath));
        await remote.FetchAsync(["refs/heads/master", "refs/heads/haacked"]);
        Assert.True(File.Exists(this.FetchHeadPath));

        var entries = this.Repository.ReadFetchHead();

        Assert.True(Assert.Single(entries, e => e.ReferenceName == "refs/heads/master").IsMerge);
        Assert.True(Assert.Single(entries, e => e.ReferenceName == "refs/heads/haacked").IsMerge);
    }

    [Fact]
    public async Task CreateWithMultipleRefSpecs()
    {
        this.InitTest1();

        this.Repository!.Remotes.Create("origin", Fixture("testrepo.git")).Dispose();
        this.Repository.Remotes.AddFetch("origin", "+refs/notes/*:refs/origin/notes/*");

        // Pick up the new refspec
        using var remote = this.Repository.Remotes.Lookup("origin");

        Assert.False(File.Exists(this.FetchHeadPath));
        await remote.FetchAsync();
        Assert.True(File.Exists(this.FetchHeadPath));

        var entries = this.Repository.ReadFetchHead();

        Assert.Equal(1, entries.Count(e => e.ReferenceName!.StartsWith("refs/notes/", StringComparison.Ordinal)));
        Assert.Equal(13, entries.Count(e => e.ReferenceName!.StartsWith("refs/heads/", StringComparison.Ordinal)));
        Assert.Equal(7, entries.Count(e => e.ReferenceName!.StartsWith("refs/tags/", StringComparison.Ordinal)));
    }

    [Fact]
    public void CredentialsAreStripped()
    {
        var oid = Oid("49322bb17d3acc9146f98c97d078513228bbf3c0");

        var entry = GitFetchHead.CreateEntry(oid, false, "refs/tags/commit_tree", "http://foo:bar@github.com/libgit2/TestGitRepository");
        Assert.Equal("http://github.com/libgit2/TestGitRepository", entry.RemoteUrl);

        entry = GitFetchHead.CreateEntry(oid, false, "refs/tags/commit_tree", "https://foo:bar@github.com/libgit2/TestGitRepository");
        Assert.Equal("https://github.com/libgit2/TestGitRepository", entry.RemoteUrl);
    }

    [Fact]
    public async Task CreateWhenRefspecsGiven()
    {
        this.InitTest1();

        var remote = this.Repository!.Remotes.Create("origin", Fixture("testrepo.git"));

        Assert.False(File.Exists(this.FetchHeadPath));
        await remote.FetchAsync(["refs/heads/master", "refs/heads/haacked"]);
        Assert.True(File.Exists(this.FetchHeadPath));

        var entries = this.Repository.ReadFetchHead().ToList();
        Assert.NotEmpty(entries);

        // Asserts that master and haacked are both marked for merge.
        Assert.True(entries.Single(e => e.ReferenceName == "refs/heads/master").IsMerge);
        Assert.True(entries.Single(e => e.ReferenceName == "refs/heads/haacked").IsMerge);
    }

    private sealed class LenientDirectoryValidation : GitOptions.IOverride
    {
        public bool? StrictGitDirectoryValidation => false;
    }
}
