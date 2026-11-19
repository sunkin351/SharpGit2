using System.Text;

using SharpGit2.Managed.Status;

namespace SharpGit2.Managed.Tests.Win32;

/// <summary>
/// Windows only: paths past MAX_PATH are rejected unless <c>core.longpaths</c> is set.
/// </summary>
public sealed class Win32LongPathTests : SharpGit2RepositoryTestBase
{
    private const int MaxPath = 260;

    private const string LongFileName = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.txt";

    [FactOnWin32]
    public async Task ErrmsgOnCheckout()
    {
        this.CreateSandbox(nameof(Win32LongPathTests), nameof(ErrmsgOnCheckout));

        // a clone destination just short of MAX_PATH, so the checked out files are too long
        string baseDir = this.SandboxPath;
        int remain = MaxPath - baseDir.Length;
        Assert.True(remain < MaxPath - 5);

        string path = Path.Combine(baseDir, new string('a', remain - 5));

        var e = await Assert.ThrowsAnyAsync<GitException>(() => GitRepository.CloneAsync(Fixture("testrepo.git"), path));
        Assert.StartsWith("path too long", e.Message, StringComparison.OrdinalIgnoreCase);
    }

    [FactOnWin32]
    public void WorkDirPathValidated()
    {
        this.InitSandbox(nameof(Win32LongPathTests), nameof(WorkDirPathValidated), "testrepo");
        var repo = this.Repository;

        repo.GetWorkingDirectoryPath("a.txt");

        // Even when the repository path is only a drive letter, this path is too long
        var e = Assert.ThrowsAny<GitException>(() => repo.GetWorkingDirectoryPath(LongFileName));
        Assert.StartsWith("path too long", e.Message, StringComparison.OrdinalIgnoreCase);

        repo.Config.Set("core.longpaths", true);
        repo.GetWorkingDirectoryPath(LongFileName);
    }

    private static void AssertLongPathStatusAndAdd(GitRepository repo, string wdData, string repoData)
    {
        string path = repo.GetWorkingDirectoryPath(LongFileName);

        File.WriteAllText(path, wdData);

        Assert.Equal(GitStatusFlags.WorkTreeNew, repo.GetFileStatus(LongFileName));

        var index = repo.Index;
        index.AddByPath(LongFileName);

        Assert.Equal(GitStatusFlags.IndexNew, repo.GetFileStatus(LongFileName));

        Assert.True(index.TryGetByPath(LongFileName, 0, out var entry));
        var blob = repo.Objects.LookupBlob(in entry.Id);
        Assert.True(blob.TryGetSpan(out var content));
        Assert.Equal(repoData, Encoding.UTF8.GetString(content));
    }

    [FactOnWin32]
    public void StatusAndAdd()
    {
        this.InitSandbox(nameof(Win32LongPathTests), nameof(StatusAndAdd), "testrepo");
        var repo = this.Repository;

        repo.Config.Set("core.longpaths", true);

        // Without content filters, the added data should be stored unchanged
        AssertLongPathStatusAndAdd(repo, "This is a long path.\r\n", "This is a long path.\r\n");
    }

    [FactOnWin32]
    public void StatusAndAddWithFilter()
    {
        this.InitSandbox(nameof(Win32LongPathTests), nameof(StatusAndAddWithFilter), "testrepo");
        var repo = this.Repository;

        repo.Config.Set("core.longpaths", true);
        repo.Config.Set("core.autocrlf", true);

        // With core.autocrlf set, the added data should have its newlines converted
        AssertLongPathStatusAndAdd(repo, "This is a long path.\r\n", "This is a long path.\n");
    }
}
