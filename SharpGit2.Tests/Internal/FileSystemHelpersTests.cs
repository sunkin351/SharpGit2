using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.Internal;

public sealed class FileSystemHelpersTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("SharpGit2-FileSystemHelpers-").FullName;

    public void Dispose() => Directory.Delete(this.root, true);

    [Fact(DisplayName = "FileSystemHelpers: Threads creating the same directory all succeed")]
    public void ConcurrentCreateDirectory()
    {
        for (int round = 0; round < 50; round++)
        {
            string path = Path.Combine(this.root, $"round{round}", "nested");
            using var start = new ManualResetEventSlim();

            var tasks = Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
            {
                start.Wait();
                FileSystemHelpers.CreateDirectory(
                    path,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                    DirectoryCreateOptions.Path | DirectoryCreateOptions.VerifyDirectory);
            }, TestContext.Current.CancellationToken)).ToArray();

            start.Set();
            Task.WaitAll(tasks, TestContext.Current.CancellationToken);

            Assert.True(Directory.Exists(path));
        }
    }

    [FactOnUnix(DisplayName = "FileSystemHelpers: A failure to create a directory carries the operating system's error")]
    public void FailureCarriesTheSystemError()
    {
        string file = Path.Combine(this.root, "file");
        File.WriteAllText(file, "not a directory");

        var e = Assert.Throws<GitOSException>(() => FileSystemHelpers.CreateDirectory(
            Path.Combine(file, "child"),
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
            DirectoryCreateOptions.Path));

        Assert.NotNull(e.InnerException);
    }
}
