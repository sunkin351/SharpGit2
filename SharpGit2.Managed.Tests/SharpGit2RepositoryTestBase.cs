using System.Diagnostics.CodeAnalysis;
using System.IO.Enumeration;
using System.Numerics;
using System.Text;

using Mono.Unix.Native;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests;

public abstract class SharpGit2RepositoryTestBase : SharpGit2BasicTests, IDisposable
{
    public static readonly string TemporaryDirectory = BuildTempdirPath();

    private string? TestSandboxPath;
    protected GitRepository? Repository { get; private set; }

    public void Dispose()
    {
        this.Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.Repository?.Dispose();
            this.Repository = null;
        }

        if (this.TestSandboxPath != null)
        {
            try
            {
                Directory.Delete(this.TestSandboxPath!, true);
            }
            catch (DirectoryNotFoundException)
            {
            }
        }
    }

    [MemberNotNull(nameof(Repository))]
    protected void InitSandbox(string suiteName, string? testName, string sandbox)
    {
        this.CreateSandbox(suiteName, testName);
        this.InitSandbox(sandbox);
    }

    [MemberNotNull(nameof(Repository))]
    protected void InitSandbox(string sandbox, params ReadOnlySpan<string> additionalSandboxes)
    {
        this.FixtureSandbox(sandbox, additionalSandboxes);

        string sourcePath = Path.Combine(this.TestSandboxPath, ".gitted");
        if (Path.Exists(sourcePath))
        {
            string destination = Path.Combine(this.TestSandboxPath, ".git");
            FileSystemRename(sourcePath, destination);
        }

        sourcePath = Path.Combine(this.TestSandboxPath, "gitattributes");
        if (Path.Exists(sourcePath))
        {
            string destination = Path.Combine(this.TestSandboxPath, ".gitattributes");
            FileSystemRename(sourcePath, destination);
        }

        sourcePath = Path.Combine(this.TestSandboxPath, "gitignore");
        if (Path.Exists(sourcePath))
        {
            string destination = Path.Combine(this.TestSandboxPath, ".gitignore");
            FileSystemRename(sourcePath, destination);
        }

        var repo = GitRepository.Open(this.TestSandboxPath);

        repo.ReinitFilesystem(false);

        this.Repository = repo;
    }

    protected void CreateSandbox(string suiteName, string? testName)
    {
        Assert.Null(this.TestSandboxPath);

        string temp = TemporaryDirectory;
        var builder = new StringBuilder(
            temp,
            (int)Math.Max(64, BitOperations.RoundUpToPowerOf2((uint)temp.Length + 1)));

        if (!Path.EndsInDirectorySeparator(temp))
        {
            builder.Append('/');
        }

        foreach (char c in suiteName)
        {
            builder.Append(c == ':' ? '_' : c);
        }

        builder.Append("__");

        if (testName == null)
        {
            builder.Append(Random.Shared.GetHexString(6, true));
        }
        else
        {
            foreach (char c in testName)
            {
                builder.Append(c == ':' ? '_' : c);
            }
        }

        var path = builder.ToString();

        Assert.False(path.ContainsAny(Path.GetInvalidPathChars()));

        FileSystemHelpers.CreateDirectory(
            path,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        this.TestSandboxPath = path;
    }

    public static void FileSystemCopy(string source, string destination)
    {
        Assert.True(Path.Exists(source), "Source path must exist!");

        var sourceAttributes = File.GetAttributes(source);
        bool destinationParentExists = Path.Exists(destination);
        string destinationFile = destination;

        if (destinationParentExists)
        {
            Assert.True(
                (File.GetAttributes(destination) & FileAttributes.Directory) != 0,
                "Destination must be a directory!");

            if ((sourceAttributes & FileAttributes.Directory) == 0)
            {
                destinationFile = Path.Combine(destination, Path.GetFileName(source));
            }
        }

        if ((sourceAttributes & FileAttributes.Directory) != 0)
        {
            FileSystemCopyDirectory(source, destination);
        }
        else
        {
            if (!destinationParentExists)
            {
                FileSystemHelpers.CreateDirectory(
                    destination,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            File.Copy(source, destinationFile);

            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(File.GetUnixFileMode(source), File.GetUnixFileMode(destination));
            }
        }
    }

    private static readonly EnumerationOptions _fsEnumerationOptions = new()
    {
        RecurseSubdirectories = true,
        AttributesToSkip = FileAttributes.None
    };

    public static void FileSystemCopyDirectory(string sourcePath, string destinationPath)
    {
        Directory.CreateDirectory(destinationPath);

        var enumerable =
            new FileSystemEnumerable<(bool, string)>(
                sourcePath,
                (ref entry) => (entry.IsDirectory, entry.ToFullPath()),
                _fsEnumerationOptions);

        foreach ((bool isDir, string source) in enumerable)
        {
            string destination = Path.Combine(destinationPath, Path.GetRelativePath(sourcePath, source));

            if (isDir)
            {
                if (OperatingSystem.IsWindows())
                {
                    Directory.CreateDirectory(destination);
                }
                else
                {
                    Directory.CreateDirectory(destination, File.GetUnixFileMode(source));
                }
            }
            else
            {
                File.Copy(source, destination);

                if (!OperatingSystem.IsWindows())
                {
                    Assert.Equal(File.GetUnixFileMode(source), File.GetUnixFileMode(destination));
                }
            }
        }
    }

    public static void FileSystemRename(string oldName, string newName)
    {
        if (Stdlib.rename(oldName, newName) != 0)
        {
            var err = Stdlib.GetLastError();

            throw new GitOSException(Stdlib.strerror(err));
        }
    }

    public static string FixtureBaseName(string fixtureName)
    {
        int idx = fixtureName.LastIndexOf('/');
        return idx < 0 ? fixtureName : fixtureName.Substring(idx + 1);
    }

    [MemberNotNull(nameof(TestSandboxPath))]
    public void FixtureSandbox(string fixtureName, params ReadOnlySpan<string> additionalFixtures)
    {
        FileSystemCopy(Fixture(fixtureName), Path.Combine(this.SandboxPath, fixtureName));

        foreach (string additional in additionalFixtures)
        {
            FileSystemCopy(Fixture(additional), Path.Combine(this.SandboxPath, additional));
        }

        this.TestSandboxPath = Path.Combine(this.SandboxPath, fixtureName);
    }

    public string SandboxPath
    {
        get
        {
            Assert.NotNull(this.TestSandboxPath);
            return this.TestSandboxPath;
        }
    }

    private static string BuildTempdirPath()
    {
        string tempPath = FindTmpPath();

        // Unlike the original implementation, we don't follow symlinks to find the real path. 
        tempPath = Path.GetFullPath(tempPath);

        tempPath = Path.Combine(tempPath, "clar_tmp_XXXXXX");

        if (OperatingSystem.IsWindows())
        {
            tempPath = tempPath.Replace('\\', '/');
        }

        FileSystemHelpers.CreateDirectory(
            tempPath,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        return tempPath;
    }

    private static string FindTmpPath()
    {
        string? tempPath;
        if (OperatingSystem.IsWindows())
        {
            tempPath = Environment.GetEnvironmentVariable("CLAR_TMP");

            if (!string.IsNullOrEmpty(tempPath) && Directory.Exists(tempPath))
            {
                return tempPath;
            }

            tempPath = Path.GetTempPath();
            if (Directory.Exists(tempPath))
            {
                return tempPath;
            }
        }
        else
        {
            ReadOnlySpan<string> environmentVars = ["CLAR_TMP", "TMPDIR", "TMP", "TEMP", "USERPROFILE"];

            foreach (string variable in environmentVars)
            {
                string? value = Environment.GetEnvironmentVariable(variable);
                if (string.IsNullOrEmpty(value))
                {
                    continue;
                }

                if (Directory.Exists(value) && Syscall.access(value, AccessModes.W_OK) == 0)
                {
                    return value;
                }
            }

            const string UnixTmpDir = "/tmp/";
            if (Directory.Exists(UnixTmpDir) && Syscall.access(UnixTmpDir, AccessModes.W_OK) == 0)
            {
                return UnixTmpDir;
            }
        }

        // This system is not our friend. Try using the current directory.
        tempPath = Environment.CurrentDirectory;
        if (OperatingSystem.IsWindows() || Syscall.access(tempPath, AccessModes.W_OK) == 0)
        {
            return tempPath;
        }

        throw new DirectoryNotFoundException("Could not find a suitable temporary directory!");
    }

    protected static bool IsPackedReference(GitReference reference)
    {
        Assert.NotNull(reference);

        string refPath = Path.Join(reference.Owner.RepositoryPath, reference.ReferenceName);

        return !File.Exists(refPath);
    }
}