using System.Text;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.ObjectDB.Backends.Pack;
using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Tests.Config;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// A walk through history in sixteen packs reads all of them. The memory window file limits aren't supported,
/// so the three configurations that count open windows are skipped.
/// </summary>
public sealed class PackFileLimitTests : SharpGit2RepositoryTestBase
{
    // One commit, one tree and two blobs, in a pack of their own
    private static GitObjectID CreatePackfileCommit(GitRepository repo, GitObjectID? parent, int index, int count)
    {
        var builder = new GitTree.Builder(repo);
        builder.Insert("README.md", repo.CreateBlob([]), GitFileMode.Blob);

        string contents = $"Commit {index}/{count}";
        builder.Insert("file.txt", repo.CreateBlob(Encoding.ASCII.GetBytes(contents)), GitFileMode.Blob);

        var tree = repo.Objects.LookupTree(builder.Write());
        var signature = GitSignature.Now("alice", "alice@example.com");
        var parents = parent is { } p ? [repo.Objects.LookupCommit(in p)] : Array.Empty<GitCommit>();

        var commitId = repo.Commits.Create(signature, signature, contents, tree, new GitCommitCreateOptions { UpdateReference = "refs/heads/master" }, parents);

        var packBuilder = new GitPackBuilder(repo);
        packBuilder.InsertCommit(in commitId);
        packBuilder.WriteTo((string?)null, 0, null);

        return commitId;
    }

    [Fact]
    public void OpenRepoWithMultiplePackfiles()
    {
        const int commitCount = 16;

        this.CreateSandbox(nameof(PackFileLimitTests), null);
        using var repo = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "repo.git"), true);

        GitObjectID? parent = null;

        for (int i = 0; i < commitCount; ++i)
        {
            parent = CreatePackfileCommit(repo, parent, i + 1, commitCount);
        }

        var walk = new GitRevWalk(repo);
        walk.Sorting(GitRevWalk.SortType.Topological);
        walk.PushReference("refs/heads/master");

        // walking the repository needs every pack
        int walked = 0;
        while (walk.Next(out _))
        {
            walked++;
        }

        Assert.Equal(commitCount, walked);
    }

    // The tiny, medium and unlimited window configurations
    [Theory(Skip = "Memory window file limits (GIT_OPT_SET_MWINDOW_FILE_LIMIT) aren't ported")]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(0)]
    public void OpenWindowsAreLimited(int limit)
    {
        _ = limit;
    }
}

/// <summary>
/// Multi-pack indexes (<c>GitMultiPackIndexFile</c> and its <c>Writer</c>).
/// </summary>
public sealed class PackMidxTests : SharpGit2RepositoryTestBase
{
    private static readonly string MidxPath = Fixture("testrepo.git/objects/pack/multi-pack-index");

    [Fact]
    public void Parse()
    {
        using var midx = new GitMultiPackIndexFile(MidxPath, GitObjectIDType.SHA1);

        Assert.False(midx.NeedsRefresh(MidxPath));

        var id = GitObjectID.Parse("5001298e0c09ad9c34e4249bc5801c75e9754fa5", GitObjectIDType.SHA1);
        Assert.Equal(GitOdbPrefixResult.Found, midx.FindEntry(in id, 40, out var entry));
        Assert.NotNull(entry);
        Assert.Equal(id, entry.Id);
        Assert.Equal("pack-d7c6adf9f61318f041845b01440d09aa7a91e1b5.idx", midx.PackFileNames[entry.PackIndex]);
    }

    [Fact]
    public void Lookup()
    {
        using var repo = GitRepository.Open(Fixture("testrepo.git"));

        var commit = repo.Objects.LookupCommitPrefix(GitObjectID.Parse("5001298e0c09ad9c34e4249bc5801c75e9754fa5", GitObjectIDType.SHA1), 40);

        Assert.True(commit.Message is string message && message == "packed commit one\n");
    }

    [Fact]
    public void Writer()
    {
        using var writer = new GitMultiPackIndexFile.Writer(Fixture("testrepo.git/objects/pack"), GitObjectIDType.SHA1);

        writer.Add("pack-d7c6adf9f61318f041845b01440d09aa7a91e1b5.idx");
        writer.Add("pack-d85f5d483273108c9d8dd0e4728ccf0b2982423a.idx");
        writer.Add("pack-a81e489679b7d3418f9ab594bda8ceb37dd4c695.idx");

        using var midx = new MemoryStream();
        writer.Dump(midx);

        Assert.Equal(File.ReadAllBytes(MidxPath), midx.ToArray());
    }

    // Written by git 2.56: git uses hash version 2 for SHA-256, and its SHA-1 output for testrepo.git is identical
    // to the existing fixture.
    private static readonly string Sha256MidxPath = Fixture("midx/testrepo_256.git/multi-pack-index");

    [Fact]
    public void Sha256Parse()
    {
        using var midx = new GitMultiPackIndexFile(Sha256MidxPath, GitObjectIDType.SHA256);

        var id = GitObjectID.Parse("2d851572773ae43b2bb09543fea4f36091522c46c0a9c494bded5cb3d0f302e1", GitObjectIDType.SHA256);
        Assert.Equal(GitOdbPrefixResult.Found, midx.FindEntry(in id, 64, out var entry));
        Assert.NotNull(entry);
        Assert.Equal(id, entry.Id);
        Assert.Equal("pack-b87f1f214098b19ce092afb9ef6e7643653c03e7f91faa27b767e3eb8225f0f6.idx", midx.PackFileNames[entry.PackIndex]);
        Assert.Equal(1640u, midx.ObjectCount);
    }

    [Fact]
    public void Sha256Writer()
    {
        using var writer = new GitMultiPackIndexFile.Writer(Fixture("testrepo_256.git/objects/pack"), GitObjectIDType.SHA256);

        foreach (string idx in Directory.EnumerateFiles(Fixture("testrepo_256.git/objects/pack"), "*.idx"))
        {
            writer.Add(Path.GetFileName(idx));
        }

        using var midx = new MemoryStream();
        writer.Dump(midx);

        byte[] bytes = midx.ToArray();
        Assert.Equal(2, bytes[5]);
        Assert.Equal(File.ReadAllBytes(Sha256MidxPath), bytes);
    }

    [Fact]
    public void HashVersionMustMatch()
    {
        // A SHA-256 multi-pack-index isn't read as SHA-1 (git rejects it too)
        var ex = Assert.Throws<GitObjectDatabaseException>(() => new GitMultiPackIndexFile(Sha256MidxPath, GitObjectIDType.SHA1));
        Assert.Contains("version", ex.Message);
    }

    [Fact]
    public async Task OdbCreate()
    {
        this.CreateSandbox(nameof(PackMidxTests), null);

        using var repo = await GitRepository.CloneAsync(
            Fixture("testrepo/.gitted"),
            Path.Combine(this.SandboxPath, "clone.git"),
            new GitCloneOptions { Bare = true, Local = GitCloneLocal.Local });

        string midxPath = Path.Combine(repo.RepositoryPath!, "objects/pack/multi-pack-index");
        Assert.False(File.Exists(midxPath));

        repo.ObjectDatabase.WriteMultiPackIndex();

        Assert.True(File.Exists(midxPath));
        Assert.Equal(File.ReadAllBytes(MidxPath), File.ReadAllBytes(midxPath));
    }
}

/// <summary>
/// Repositories share the packs they open (through <c>GitPackFile</c>'s cache). Serialized, as every test that opens
/// testrepo.git in place uses the same packs.
/// </summary>
[Collection(SearchPathCollection.Name)]
public class PackSharingTests
{
    [Fact]
    public void OpenTwoRepos()
    {
        string packDirectory = Path.GetFullPath(SharpGit2BasicTests.Fixture("testrepo.git/objects/pack"));
        var id = GitObjectID.Parse("a65fedf39aefe402d3bb6e24df4d4f5fe4547750", GitObjectIDType.SHA1);

        List<(string Name, int RefCount)> TestRepoPacks() =>
            [.. GitPackFile.GetCachedPacks().Where(p => p.Name.StartsWith(packDirectory, StringComparison.Ordinal))];

        using (var repo1 = GitRepository.Open(SharpGit2BasicTests.Fixture("testrepo.git")))
        using (var repo2 = GitRepository.Open(SharpGit2BasicTests.Fixture("testrepo.git")))
        {
            repo1.Objects.Lookup(in id);
            repo2.Objects.Lookup(in id);

            var packs = TestRepoPacks();

            Assert.Equal(3, packs.Count);
            Assert.All(packs, p => Assert.Equal(2, p.RefCount));
        }

        // the packs aren't kept open after the repositories go away
        Assert.Empty(TestRepoPacks());
    }
}

/// <summary>
/// The status of a real repository, read from eight threads at once. The limit of one open pack file isn't supported.
/// </summary>
public class PackThreadSafetyTests
{
    [Fact]
    public void OpenRepoInMultipleThreads()
    {
        string repoPath = Path.GetFullPath(Path.Combine(SharpGit2BasicTests.Fixture(""), ".."));

        // a full repository with history is needed
        try
        {
            using var repo = GitRepository.Open(repoPath);

            if (repo.IsShallow())
            {
                Assert.Skip("The repository is shallow");
            }
        }
        catch (GitRepositoryNotFoundException)
        {
            Assert.Skip("Not running from a clone of the repository");
        }

        var failures = new Exception?[8];
        var threads = Enumerable.Range(0, 8).Select(i => new Thread(() =>
        {
            try
            {
                using var repo = GitRepository.Open(repoPath);
                _ = repo.GetStatus();
            }
            catch (Exception ex)
            {
                failures[i] = ex;
            }
        })).ToArray();

        foreach (var thread in threads)
        {
            thread.Start();
        }

        foreach (var thread in threads)
        {
            thread.Join();
        }

        Assert.All(failures, Assert.Null);
    }
}
