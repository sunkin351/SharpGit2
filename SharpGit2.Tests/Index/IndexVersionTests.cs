using System.Diagnostics;
using System.Text;

using SharpGit2.Managed.Index;
using SharpGit2.Managed.Tests.Network.Http;

namespace SharpGit2.Managed.Tests.Index;

/// <summary>
/// Tests of index versions, plus checks that git itself reads what we write.
/// </summary>
public class IndexVersionTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public void CanReadV4()
    {
        string[] paths = ["file.tx", "file.txt", "file.txz", "foo", "zzz"];

        this.InitSandbox(nameof(IndexVersionTests), null, "indexv4");

        var index = this.Repository.Index;
        Assert.Equal(5, index.EntryCount);
        Assert.Equal(4, index.Version);

        foreach (string path in paths)
        {
            Assert.True(index.TryGetByPath(path, GitIndexStage.Normal, out _));
        }
    }

    [Fact]
    public void CanWriteV4()
    {
        string[] paths = ["foo", "foox", "foobar", "foobal", "x", "xz", "xyzzyx"];

        this.InitSandbox(nameof(IndexVersionTests), null, "empty_standard_repo");

        var index = this.Repository.Index;
        index.Version = 4;

        foreach (string path in paths)
        {
            var entry = new GitIndexEntry { Path = path, Mode = (uint)GitFileMode.Blob };
            byte[] content = [.. Encoding.UTF8.GetBytes(path), 0];

            index.AddFromBuffer(in entry, content);
        }

        Assert.Equal(paths.Length, index.EntryCount);

        index.Write();

        using var repo = GitRepository.Open(this.Repository.RepositoryPath!);
        var reread = repo.Index;

        Assert.Equal(4, reread.Version);

        foreach (string path in paths)
        {
            Assert.True(reread.TryGetByPath(path, 0, out var entry));
            Assert.Equal(path, entry.Path);
        }
    }

    [Fact]
    public void V4UsesPathCompression()
    {
        this.InitSandbox(nameof(IndexVersionTests), null, "indexv4");

        var index = this.Repository.Index;
        char[] path = new string('a', 249).ToCharArray();

        // 676 paths of 249 bytes
        for (char i = 'a'; i <= 'z'; i++)
        {
            for (char j = 'a'; j < 'z'; j++)
            {
                path[^2] = i;
                path[^1] = j;

                var entry = new GitIndexEntry { Path = new string(path), Mode = (uint)GitFileMode.Blob };
                index.AddFromBuffer(in entry, "a"u8);
            }
        }

        index.Write();

        // About 200kB without compression, 40kB with it
        Assert.True(new FileInfo(index.Path!).Length < 75000, "path compression not enabled");
    }

    [Fact]
    public void RewritingAV4IndexKeepsItUnchanged()
    {
        this.InitSandbox(nameof(IndexVersionTests), null, "indexv4");

        var index = this.Repository.Index;
        byte[] original = File.ReadAllBytes(index.Path!);

        index.Write();

        Assert.Equal(original, File.ReadAllBytes(index.Path!));
    }

    [Fact]
    public void ConvertingToV4AndBackKeepsTheIndexUnchanged()
    {
        this.CreateSandbox(nameof(IndexVersionTests), null);

        string path = Path.Combine(this.SandboxPath, "index");
        File.Copy(Fixture("gitgit.index"), path);
        byte[] original = File.ReadAllBytes(path);

        var index = GitIndex.Open(path);
        index.Version = 4;
        index.Write();

        Assert.True(new FileInfo(path).Length < original.Length, "path compression not enabled");

        var reread = GitIndex.Open(path);
        Assert.Equal(4, reread.Version);
        Assert.Equal(index.EntryCount, reread.EntryCount);

        for (int i = 0; i < index.EntryCount; i++)
        {
            Assert.Equal(index[i].Path, reread[i].Path);
            Assert.Equal(index[i].Id, reread[i].Id);
        }

        reread.Version = 2;
        reread.Write();

        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Fact]
    public void InvalidVersionsAreRejected()
    {
        var index = new GitIndex();

        Assert.Throws<ArgumentOutOfRangeException>(() => index.Version = 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => index.Version = 5);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void GitWritesTheSameIndexAsWeDo(int version)
    {
        Assert.SkipUnless(GitHttpBackendHandler.IsGitAvailable, "git is not available");

        this.InitSandbox(nameof(IndexVersionTests), null, "testrepo");

        string indexPath = this.Repository.Index.Path!;
        string gitCopy = indexPath + ".git-written";
        File.Copy(indexPath, gitCopy);

        // git rewrites its copy in the requested version
        RunGit(this.SandboxPath, gitCopy, "update-index", "--index-version", version.ToString());

        var index = this.Repository.Index;
        index.Version = version;
        index.Write();

        Assert.Equal(File.ReadAllBytes(gitCopy), File.ReadAllBytes(indexPath));
    }

    [Fact]
    public void GitReadsOurV4Index()
    {
        Assert.SkipUnless(GitHttpBackendHandler.IsGitAvailable, "git is not available");

        this.InitSandbox(nameof(IndexVersionTests), null, "testrepo");

        string indexPath = this.Repository.Index.Path!;
        string before = RunGit(this.SandboxPath, indexPath, "ls-files", "--stage");

        var index = this.Repository.Index;
        index.Version = 4;
        index.Write();

        Assert.Equal(before, RunGit(this.SandboxPath, indexPath, "ls-files", "--stage"));
    }

    internal static string RunGit(string workingDirectory, string indexFile, params string[] arguments)
    {
        var info = new ProcessStartInfo("git", arguments)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        info.Environment["GIT_INDEX_FILE"] = indexFile;
        info.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        info.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";

        using var process = Process.Start(info)!;

        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();

        Assert.True(process.ExitCode == 0, error);

        return output;
    }
}
