using System.Buffers;
using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Enumeration;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

using Mono.Unix.Native;

using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests;

public abstract class SharpGit2RepositoryTestBase : SharpGit2BasicTests, IDisposable
{
    public static readonly string TemporaryDirectory = BuildTempdirPath();

    private string? TestSandboxPath;
    protected GitRepository? Repository { get; set; }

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

    /// <summary>
    /// Closes the repository and deletes the sandbox, so that the test can make another one.
    /// </summary>
    protected void CleanupSandbox()
    {
        this.Repository?.Dispose();
        this.Repository = null;

        if (this.TestSandboxPath != null)
        {
            try
            {
                Directory.Delete(this.TestSandboxPath, true);
            }
            catch (DirectoryNotFoundException)
            {
            }

            this.TestSandboxPath = null;
        }
    }

    [MemberNotNull(nameof(Repository))]
    protected void InitSandbox(string suiteName, string? testName, string sandbox)
    {
        this.CreateSandbox(suiteName, testName);
        this.InitSandbox(sandbox);
    }

    /// <summary>
    /// The ref format sandboxes are made with, from the <c>SHARPGIT2_REF_FORMAT</c> environment variable: "files"
    /// (the default) or "reftable".
    /// </summary>
    public static string RefFormat { get; } = Environment.GetEnvironmentVariable("SHARPGIT2_REF_FORMAT") is { Length: > 0 } format
        ? format
        : "files";

    /// <summary>Whether the repository uses the given ref format.</summary>
    protected static bool RepositoryHasRefFormat(GitRepository repository, string format)
    {
        using var config = repository.GetConfigSnapshot();
        string configured = config?.TryGetEntry("extensions.refStorage", out var entry) == true && entry.Value != null ? entry.Value : "files";

        return configured == format;
    }

    [MemberNotNull(nameof(Repository))]
    protected void InitSandbox(string sandbox, params ReadOnlySpan<string> additionalSandboxes)
    {
        // In reftable mode the repository comes from its reftable seed, under the requested name;
        // additional fixtures stay as they are
        switch (RefFormat)
        {
            case "files":
                this.FixtureSandbox(sandbox, additionalSandboxes);
                break;
            case "reftable":
                string seed = Fixture(Path.Combine("reftable", sandbox));

                Assert.True(Directory.Exists(seed), $"no seed for reftable repository '{sandbox}'");

                FileSystemCopy(seed, Path.Combine(this.SandboxPath, sandbox));

                foreach (string additional in additionalSandboxes)
                {
                    FileSystemCopy(Fixture(additional), Path.Combine(this.SandboxPath, additional));
                }

                this.TestSandboxPath = Path.Combine(this.SandboxPath, sandbox);
                break;
            default:
                Assert.Fail($"Unexpected ref format '{RefFormat}'");
                break;
        }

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

        var repo = GitRepository.Open(this.TestSandboxPath, this.TestSandboxPath.EndsWith(".git") ? GitRepositoryOpenFlags.Bare : default);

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

        tempPath = Path.Combine(tempPath, "SharpGit2_XUnitTemp");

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
            tempPath = Environment.GetEnvironmentVariable("XUNIT_TMP");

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
            ReadOnlySpan<string> environmentVars = ["XUNIT_TMP", "TMPDIR", "TMP", "TEMP", "USERPROFILE"];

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

        string refPath = Path.Join(reference.Repository.RepositoryPath, reference.ReferenceName);

        return !File.Exists(refPath);
    }

    protected static IGitObjectDatabaseBackend BuildFakeBackend(IEnumerable<KeyValuePair<GitObjectID, ImmutableArray<byte>>> fakeObjects, bool supportRefresh)
    {
        return new FakeBackend(fakeObjects, supportRefresh);
    }

    public sealed class FakeBackend : IGitObjectDatabaseBackend
    {
        private readonly Dictionary<GitObjectID, ImmutableArray<byte>> objects;
        private readonly List<GitObjectID> ids;
        private readonly bool supportRefresh;

        // The calls made to each method of the fake backend
        public int ReadCalls { get; private set; }
        public int ReadHeaderCalls { get; private set; }
        public int ReadPrefixCalls { get; private set; }
        public int ReadHeaderPrefixCalls { get; private set; }
        public int ExistsCalls { get; private set; }
        public int ExistsPrefixCalls { get; private set; }
        public int RefreshCalls { get; private set; }


        public FakeBackend(IEnumerable<KeyValuePair<GitObjectID, ImmutableArray<byte>>> objects, bool supportRefresh)
        {
            this.objects = new Dictionary<GitObjectID, ImmutableArray<byte>>(objects);

            this.ids = [.. this.objects.Keys];
            this.ids.Sort();

            this.supportRefresh = supportRefresh;
        }

        public IEnumerator<GitObjectID> GetEnumerator()
        {
            return this.objects.Keys.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

        /// <summary>Whether the backend was disposed (its database disposes it).</summary>
        public bool Disposed { get; private set; }

        public void Dispose()
        {
            this.Disposed = true;
        }

        public GitObjectDatabase Database { get; set; }

        public GitOdbBackendSupportedOperations SupportedOperations
        {
            get
            {
                var capabilities = GitOdbBackendSupportedOperations.ReadHeader
                                   | GitOdbBackendSupportedOperations.ReadPrefix
                                   | GitOdbBackendSupportedOperations.Exists
                                   | GitOdbBackendSupportedOperations.ExistsPrefix;

                if (this.supportRefresh)
                    capabilities |= GitOdbBackendSupportedOperations.Refresh;

                return capabilities;
            }
        }

        public bool TryRead(in GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type)
        {
            this.ReadCalls += 1;
            return this.ReadCore(in id, destination, out type);
        }

        private bool ReadCore(in GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type)
        {
            if (this.objects.TryGetValue(id, out var value))
            {
                destination.Write(value.AsSpan());
                type = GitObjectType.Blob;
                return true;
            }

            type = default;
            return false;
        }

        public GitOdbPrefixResult TryReadPrefix(
            in GitObjectID prefixId,
            ushort prefixLength,
            out GitObjectID foundId,
            IBufferWriter<byte> destination,
            out GitObjectType type)
        {
            this.ReadPrefixCalls += 1;

            var result = this.TryFindPrefix(prefixId, prefixLength, out foundId);

            if (result == GitOdbPrefixResult.Found)
            {
                bool success = this.ReadCore(in foundId, destination, out type);
                Debug.Assert(success);
            }
            else
            {
                type = default;
            }

            return result;
        }

        public bool TryReadHeader(in GitObjectID id, out long size, out GitObjectType type)
        {
            this.ReadHeaderCalls += 1;
            return this.ReadHeaderCore(in id, out size, out type);
        }

        private bool ReadHeaderCore(in GitObjectID id, out long size, out GitObjectType type)
        {
            if (this.objects.TryGetValue(id, out var value))
            {
                size = value.Length;
                type = GitObjectType.Blob;
                return true;
            }

            size = 0;
            type = default;
            return false;
        }

        public GitOdbPrefixResult TryReadHeaderPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId, out long size, out GitObjectType type)
        {
            this.ReadHeaderPrefixCalls += 1;

            var result = this.TryFindPrefix(in prefixId, prefixLength, out foundId);

            if (result == GitOdbPrefixResult.Found)
            {
                bool success = this.ReadHeaderCore(in foundId, out size, out type);
                Debug.Assert(success);
            }
            else
            {
                size = 0;
                type = default;
            }

            return result;
        }

        public bool TryReadStream(in GitObjectID id, out GitObjectType type, out long size, [NotNullWhen(true)] out Stream? stream)
        {
            throw new NotSupportedException();
        }

        public void Write(in GitObjectID id, ReadOnlySpan<byte> objectData, GitObjectType type)
        {
            throw new NotSupportedException();
        }

        public GitOdbStream WriteStream(long sizeHint, GitObjectType type)
        {
            throw new NotSupportedException();
        }

        public bool Exists(in GitObjectID id)
        {
            this.ExistsCalls += 1;
            return this.objects.ContainsKey(id);
        }

        public GitOdbPrefixResult ExistsPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId)
        {
            this.ExistsPrefixCalls += 1;

            return this.TryFindPrefix(in prefixId, prefixLength, out foundId);
        }

        public void Refresh()
        {
            this.RefreshCalls += 1;
        }

        public IGitObjectDatabaseWritePack WritePack(GitObjectDatabase objectDatabase, GitIndexerProgressCallback? progressCallback)
        {
            throw new NotSupportedException();
        }

        public void WriteMultiPackIndex()
        {
            throw new NotSupportedException();
        }

        public bool Freshen(in GitObjectID id)
        {
            throw new NotSupportedException();
        }

        private GitOdbPrefixResult TryFindPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId)
        {
            foundId = default;

            var span = CollectionsMarshal.AsSpan(this.ids);

            int idx = span.BinarySearch(GitObjectID.CopyPrefix(in prefixId, prefixLength));

            if (idx < 0)
            {
                idx = ~idx;

                if (idx >= span.Length)
                {
                    return GitOdbPrefixResult.NotFound;
                }
            }

            if (GitObjectID.RawEqualsCompare(in prefixId, span[idx].Id, prefixLength))
            {
                if (idx + 1 >= span.Length || !GitObjectID.RawEqualsCompare(in prefixId, span[idx + 1].Id, prefixLength))
                {
                    foundId = span[idx];
                    return GitOdbPrefixResult.Found;
                }

                return GitOdbPrefixResult.Ambiguous;
            }

            return GitOdbPrefixResult.NotFound;
        }
    }
}