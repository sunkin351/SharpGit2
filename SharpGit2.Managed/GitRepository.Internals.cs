using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.ReferenceDB;
using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Submodule;
using SharpGit2.Managed.Tree;
using SharpGit2.Managed.Worktree;

using TerraFX.Interop.Windows;

using UnixSyscall = Mono.Unix.Native.Syscall;
using StatMode = Mono.Unix.Native.FilePermissions;

namespace SharpGit2.Managed;

public sealed partial class GitRepository
{
    // internal flags
    internal const GitRepositoryInitFlags InitFlags_HasDotGit = (GitRepositoryInitFlags)(1 << 16);
    internal const GitRepositoryInitFlags InitFlags_NaturalWD = (GitRepositoryInitFlags)(1 << 17);
    internal const GitRepositoryInitFlags InitFlags_IsReinit = (GitRepositoryInitFlags)(1 << 18);

    internal const UnixFileMode InitSharedGroup = UnixFileMode.OtherRead
        | UnixFileMode.OtherExecute
        | UnixFileMode.GroupExecute
        | UnixFileMode.GroupRead
        | UnixFileMode.GroupWrite
        | UnixFileMode.UserExecute
        | UnixFileMode.UserRead
        | UnixFileMode.UserWrite
        | UnixFileMode.SetGroup;

    internal const UnixFileMode InitSharedAll = InitSharedGroup | UnixFileMode.OtherWrite;

    internal static readonly ImmutableArray<string> ReservedNamesWin32 = [".git", "GIT~1"];
    internal static readonly ImmutableArray<string> ReservedNamesPosix = [".git"];

    internal static bool FSyncGitDir { get; set; }
    internal static bool ValidateOwnership { get; set; }

    internal static bool EnableObjectCaching { get; set; }

    private static readonly (GitRepositoryItemType Parent, GitRepositoryItemType Fallback, string? Name, bool Directory)[] Items = [
        (GitRepositoryItemType.GitDir, GitRepositoryItemType._Last, null, true),
        (GitRepositoryItemType.WorkDir, GitRepositoryItemType._Last, null, true),
        (GitRepositoryItemType.CommonDir, GitRepositoryItemType._Last, null, true),
        (GitRepositoryItemType.GitDir, GitRepositoryItemType._Last, "index", false),
        (GitRepositoryItemType.CommonDir, GitRepositoryItemType.GitDir, "objects", true),
        (GitRepositoryItemType.CommonDir, GitRepositoryItemType.GitDir, "refs", true),
        (GitRepositoryItemType.CommonDir, GitRepositoryItemType.GitDir, "packed-refs", false),
        (GitRepositoryItemType.CommonDir, GitRepositoryItemType.GitDir, "remotes", true),
        (GitRepositoryItemType.CommonDir, GitRepositoryItemType.GitDir, "config", false),
        (GitRepositoryItemType.CommonDir, GitRepositoryItemType.GitDir, "info", true),
        (GitRepositoryItemType.CommonDir, GitRepositoryItemType.GitDir, "hooks", true),
        (GitRepositoryItemType.CommonDir, GitRepositoryItemType.GitDir, "logs", true),
        (GitRepositoryItemType.GitDir, GitRepositoryItemType._Last, "modules", true),
        (GitRepositoryItemType.CommonDir, GitRepositoryItemType.GitDir, "worktrees", true),
        (GitRepositoryItemType.GitDir, GitRepositoryItemType.GitDir, "config.worktree", false)
    ];

    private const string CommonDirFile = "commondir";
    private const string GitDirFile = "gitdir";

    private const string FileContentPrefix = "gitdir:";

    private const int RepoVersionDefault = 0;
    private const int RepoVersionMax = 1;

    internal static string PrettifyPath(string path, string? @base)
    {
        string result = @base != null && !Path.IsPathRooted(path)
            ? Path.GetFullPath(path, @base)
            : Path.GetFullPath(path);

        return OperatingSystem.IsWindows() ? result.Replace('\\', '/') : result;
    }

    internal static string PrettifyPath_Directory(string path, string? @base)
    {
        string result = @base != null && !Path.IsPathRooted(path)
            ? Path.GetFullPath(path, @base)
            : Path.GetFullPath(path);

        if (OperatingSystem.IsWindows())
        {
            if (!Path.EndsInDirectorySeparator(result))
            {
                result = string.Create(result.Length + 1, result, (output, input) =>
                {
                    input.Replace(output, '\\', '/');
                    output[input.Length] = '/';
                });
            }
            else
            {
                result = result.Replace('\\', '/');
            }
        }
        else if (!Path.EndsInDirectorySeparator(result))
        {
            result += "/";
        }

        return result;
    }

    private static string LookupCommonDir(ref bool separate, string repositoryPath, GitRepositoryOpenFlags flags)
    {
        string? commondir;

        if ((flags & GitRepositoryOpenFlags.FromEnvironment) != 0)
        {
            if ((commondir = Environment.GetEnvironmentVariable("GIT_COMMON_DIR")) != null)
            {
                separate = true;
                return commondir;
            }
        }

        string commonDirFile = Path.Combine(repositoryPath, CommonDirFile);
        if (!File.Exists(commonDirFile))
        {
            separate = false;
            return Path.EndsInDirectorySeparator(repositoryPath) ? repositoryPath : repositoryPath + "/";
        }

        separate = true;

        using (var common_link_buffer = new ArrayPoolBufferWriter<char>())
        {
            File.ReadAllText(commonDirFile, common_link_buffer);

            var common_link = common_link_buffer.WrittenSpan.TrimEnd();

            commondir = Path.IsPathFullyQualified(common_link)
                ? common_link.ToString()
                : Path.Join(repositoryPath, common_link);
        }

        return PrettifyPath_Directory(commondir, null);
    }

    private static bool ValidateRepoPath(ReadOnlySpan<char> path)
    {
        return GitPath.ValidateStringLengthWithSuffix(
            path,
            "objects/pack/pack-.pack.lock".Length + SHA1.HashSizeInBytes * 2);
    }

    private static bool IsValidRepositoryPath(string repoPath, GitRepositoryOpenFlags flags, out string commonPath)
    {
        var separateCommonDir = false;
        commonPath = LookupCommonDir(ref separateCommonDir, repoPath, flags);

        if (!File.Exists(Path.Combine(repoPath, Constants.GitHeadFile))
            || !Directory.Exists(Path.Combine(repoPath, "objects"))
            || !Directory.Exists(Path.Combine(repoPath, "refs")))
        {
            return false;
        }

        if (!ValidateRepoPath(commonPath) || (separateCommonDir && !ValidateRepoPath(repoPath)))
        {
            return false;
        }

        if (OperatingSystem.IsWindows())
        {
            commonPath = commonPath.Replace('\\', '/');
        }

        return true;
    }

    private volatile GitObjectDatabase? _odbField;

    public GitObjectDatabase ObjectDatabase
    {
        get => this._odbField ?? this.ObjectDatabaseLazyInit();
        internal set
        {
            Debug.Assert(value != null);

            this._odbField = value;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // This is the code path that shouldn't be executed often, don't inline it.
    private GitObjectDatabase ObjectDatabaseLazyInit()
    {
        string odb_path = this.GetObjectDatabasePath();
        var odb = new GitObjectDatabase(this.ObjectIdType);
        odb.Repository = this;

        this.GetObjectDatabaseAlternates(odb);

        odb.SetCaps(GitObjectDatabaseCapabilities.FromOwner);
        odb.AddDefaultBackends(odb_path, false, 0);

        return Interlocked.CompareExchange(ref this._odbField, odb, null) ?? odb;
    }

    private volatile GitReferenceDatabase? _refdbField;

    public GitReferenceDatabase ReferenceDatabase
    {
        get => this._refdbField ?? this.ReferenceDatabaseLazyInit();
        internal set
        {
            Debug.Assert(value != null);

            this._refdbField = value;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // This is the code path that shouldn't be executed often, don't inline it.
    private GitReferenceDatabase ReferenceDatabaseLazyInit()
    {
        var db = GitReferenceDatabase.Open(this);

        return Interlocked.CompareExchange(ref this._refdbField, db, null) ?? db;
    }

    private volatile GitConfig? _configField;

    public GitConfig Config
    {
        get => this._configField ?? this.ConfigLazyInit();
        internal set
        {
            Debug.Assert(value != null);

            this._configField = value;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // This is the code path that shouldn't be executed often, don't inline it.
    private GitConfig ConfigLazyInit()
    {
        string? system = ConfigPathSystem(this.UseEnv);
        string? global = ConfigPathGlobal(this.UseEnv);
        string? xdg = GitConfig.FindXDG();
        string? programData = GitConfig.FindProgramData();

        if (string.IsNullOrEmpty(global))
        {
            global = GitConfig.GlobalLocation;
        }

        var config = LoadConfig(
            this,
            string.IsNullOrEmpty(global) ? null : global,
            string.IsNullOrEmpty(xdg) ? null : xdg,
            string.IsNullOrEmpty(system) ? null : system,
            string.IsNullOrEmpty(programData) ? null : programData);

        return Interlocked.CompareExchange(ref this._configField, config, null) ?? config;
    }

    private volatile GitIndex? _indexField;

    /// <summary>
    /// The index of the repository, loaded on first use.
    /// </summary>
    /// <remarks>
    /// <c>GIT_INDEX_FILE</c> overrides its location when the repository was opened with
    /// <see cref="GitRepositoryOpenFlags.FromEnvironment"/>.
    /// </remarks>
    public GitIndex Index => this._indexField ?? this.IndexLazyInit();

    /// <summary>
    /// The index, or <see langword="null"/> for a repository without one (an in-memory repository).
    /// </summary>
    internal GitIndex? GetIndexIfAvailable() => this._indexField ?? (this.GitDirectory is null ? null : this.Index);

    [MethodImpl(MethodImplOptions.NoInlining)] // This is the code path that shouldn't be executed often, don't inline it.
    private GitIndex IndexLazyInit()
    {
        string? indexPath = this.UseEnv ? Environment.GetEnvironmentVariable("GIT_INDEX_FILE") : null;

        if (string.IsNullOrEmpty(indexPath))
        {
            indexPath = this.GetItemPath(GitRepositoryItemType.Index);
        }

        var index = new GitIndex(indexPath, this.ObjectIdType, this);

        index.Capabilities = GitIndexCapabilities.FromOwner;

        return Interlocked.CompareExchange(ref this._indexField, index, null) ?? index;
    }

    /// <summary>
    /// Replaces the index of the repository.
    /// </summary>
    public void SetIndex(GitIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);

        index.Owner = this;

        var previous = Interlocked.Exchange(ref this._indexField, index);

        if (previous != null && !ReferenceEquals(previous, index))
        {
            previous.Owner = null;
        }
    }

    private bool UseEnv;

    private string? Identity_Name;
    private string? Identity_Email;

    private readonly object?[] configmap_cache = new object?[15];
    private GitSubmoduleCache? _submoduleCache;

    private uint lruCounter;

    internal GitRepository() : this(GitObjectIDType.Default)
    {
    }

    internal GitRepository(GitObjectIDType type)
    {
        if (!Enum.IsDefined(type) && type != default)
        {
            throw new ArgumentOutOfRangeException(nameof(type));
        }

        this.IsBare = true;
        this.IsWorktree = false;
        this.ObjectIdType = type == default ? GitObjectIDType.SHA1 : type;
    }

    /// <summary>
    /// The tree of the commit HEAD points to.
    /// </summary>
    /// <exception cref="GitReferenceException">HEAD is unborn.</exception>
    internal GitTree GetHeadTree()
    {
        var head = this.GetHead() ?? throw new GitReferenceException("reference 'HEAD' not found");

        return (GitTree)head.Peel(GitObjectType.Tree);
    }

    internal void ValidatePathStringLength(ReadOnlySpan<char> path)
    {
        GitPath.ValidatePathLength(this, path);
    }

    internal bool IsPathStringValid(ReadOnlySpan<char> path, StatMode fileMode, GitPath.ValidationFlags flags)
    {
        return GitPath.PathStringIsValid(this, path, fileMode, flags);
    }

    private ImmutableArray<string> _reservedNames;

    internal ImmutableArray<string> GetReservedNames(bool include_ntfs)
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(6, 1))
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1))
            {
                Constants.ThrowWindowsPlatformNotSupported();
            }

            if (!this._reservedNames.IsDefault)
            {
                return this._reservedNames;
            }

            if (!this.IsBare)
            {
                HashSet<string> reservedNames = [.. ReservedNamesWin32];

                if (this.GitLink is { } gitlink)
                {
                    add_path_8dot3_name(reservedNames, gitlink);
                }

                var comparison = this.ConfigMapLookup(GitConfigMapItem.IgnoreCase) != 0
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal;

                if (this.GitDirectory is { } gitdir
                    && gitdir.StartsWith(this.WorkingDirectory!, comparison))
                {
                    add_path_8dot3_name(reservedNames, gitdir);
                }

                ImmutableInterlocked.InterlockedInitialize(ref this._reservedNames, [.. reservedNames]);
            }
            else
            {
                this._reservedNames = ReservedNamesWin32;
            }

            return this._reservedNames;

            [SupportedOSPlatform("windows6.1")]
            static unsafe void add_path_8dot3_name(HashSet<string> reserved, string path)
            {
                const int bufferLen = 266;
                char* buffer = stackalloc char[bufferLen];
                uint len;

                fixed (char* pPath = path)
                {
                    len = Windows.GetShortPathNameW(pPath, buffer, bufferLen);
                }

                if (len >= bufferLen)
                {
                    return;
                }

                var span = new ReadOnlySpan<char>(buffer, (int)len).TrimEnd('\\');

                if (span.IsEmpty)
                {
                    return;
                }

                var name = Path.GetFileName(span);

                if (name.Length > 12)
                {
                    return;
                }

                reserved.GetAlternateLookup<ReadOnlySpan<char>>().Add(name);
            }
        }
        else
        {
            return include_ntfs ? ReservedNamesWin32 : ReservedNamesPosix;
        }
    }

    internal bool TryConfigMapLookup(GitConfigMapItem map, out bool value)
    {
        throw new NotImplementedException();
    }

    internal int ConfigMapLookup(GitConfigMapItem item)
    {
        return this.Config.ConfigMapLookup(item);
    }

    /// <summary>
    /// Drops the cached attribute and ignore files, macros and settings, so they're read again. Needed after changing
    /// <c>core.attributesfile</c> or <c>core.excludesfile</c>.
    /// </summary>
    public void FlushAttributeCache()
    {
        // Potential for doing this in a less expensive mannor. (Complete Reinitialization is expensive)
        this._attributeCache = null;
    }

    private void LoadConfigData(GitConfig config)
    {
        this.IsBare = config.GetBoolean("core.bare") is bool isBare && isBare && !this.IsWorktree;
    }

    private void LoadWorkDirectory(GitConfig config, string? parentPath)
    {
        if (this.IsBare)
        {
            return;
        }

        string? value = null;
        if (this.UseEnv)
        {
            value = Environment.GetEnvironmentVariable("GIT_WORK_TREE");
        }

        if (value is null)
        {
            var ce = config.LookupEntry("core.worktree", false);

            if (ce?.Value != null)
            {
                value = ce.Value;
            }
        }

        if (this.IsWorktree)
        {
            string gitlink = GitWorktree.ReadLink(this.GitDirectory, Constants.GitDirFile)!;

            this.WorkingDirectory = string.Concat(Path.GetDirectoryName(gitlink.AsSpan()), "/");
        }
        else if (value is not null)
        {
            if (value.Length == 0)
            {
                throw new GitException("Working Directory cannot be set to an empty path!");
            }

            this.WorkingDirectory = PrettifyPath_Directory(value, this.GitDirectory);
        }
        else if (parentPath is not null && Directory.Exists(parentPath))
        {
            this.WorkingDirectory = parentPath;
        }
        else
        {
            var worktree = Path.GetDirectoryName(this.GitDirectory.AsSpan().TrimEnd('/'));
            if (worktree.IsEmpty)
            {
                throw new GitWorktreeException("Invalid worktree path!");
            }

            this.WorkingDirectory = string.Concat(worktree, "/");
        }
    }

    private static void CreateHEAD(string gitDir, string refname)
    {
        ArgumentNullException.ThrowIfNull(gitDir);
        ArgumentNullException.ThrowIfNull(refname);

        using var stream = new FileStream(Path.Combine(gitDir, Constants.GitHeadFile), FileMode.Create, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(stream, Constants.UTF8NoBOM);

        writer.Write("ref: ");

        // A short name is a branch.
        if (!refname.StartsWith(Constants.RefsDir, StringComparison.Ordinal))
        {
            writer.Write(Constants.RefsHeadsDir);
        }

        writer.Write(refname);
        writer.Write('\n');
    }

    private static int FindCeilingDirOffset(string path, ReadOnlySpan<char> ceilingDirectories)
    {
        int minLen = Path.GetPathRoot(path.AsSpan()).Length;

        if (ceilingDirectories.IsEmpty || minLen == 0)
        {
            return minLen;
        }

        var maxLen = 0;

        foreach (var range in ceilingDirectories.Split(Constants.PathListSeparator))
        {
            var dirPath = ceilingDirectories[range];

            if (dirPath.Length == 0 || Path.GetPathRoot(dirPath).IsEmpty)
            {
                continue;
            }

            var ceilingDirString = dirPath.ToString();
            ReadOnlySpan<char> realPath = GitPath.RealPath(ceilingDirString);

            if (realPath.EndsWith('/'))
            {
                realPath = realPath[..^1];
            }

            if (path.AsSpan().StartsWith(realPath)
                && ((uint)realPath.Length >= (uint)path.Length || path[realPath.Length] == '/')
                && realPath.Length > maxLen)
            {
                maxLen = realPath.Length;
            }
        }

        return Math.Max(minLen, maxLen);
    }

    private static string ReadGitFile(string filePath)
    {
        using var buffer = new ArrayPoolBufferWriter<char>();

        File.ReadAllText(filePath, buffer); // Extension static method

        var file = buffer.WrittenSpan;

        if (!file.StartsWith(Constants.GitFileContentPrefix))
        {
            throw new GitException($"The `.git` file at {filePath} is malformed!");
        }

        file = file.Slice(Constants.GitFileContentPrefix.Length).Trim();

        var result = string.Create(file.Length, file, (output, input) =>
        {
            // Because apparently some people on Windows save backslashed paths.
            input.Replace(output, '\\', '/');
        });

        return PrettifyPath_Directory(result, null);
    }

    private class ValidateOwnershipData
    {
        public required string RepoPath;
        public string? tmp;
        public bool IsSafe;

        public void ValidateOwnershipCallback(GitConfigEntry entry)
        {
            if (entry.Value == "")
            {
                this.IsSafe = false;
            }
            else if (entry.Value == "*")
            {
                this.IsSafe = true;
            }
            else
            {
                string tmp = this.tmp = entry.Value!;

                if (!Path.IsPathRooted(tmp))
                {
                    if (tmp.Length == 0 || tmp[^1] == '/')
                    {
                        return;
                    }

                    this.tmp = tmp += "/";
                }

                string test_path = tmp;

                // Git for Windows gives a leading "%(prefix)/" a special meaning: it stands for the install prefix. A leading
                // "//" is needed for an absolute Unix-style path, because a single leading "/" used to mean the prefix. This
                // emulates that for absolute paths only, without the install prefix. WSL users can skip the rule entirely by
                // passing the literal filesystem path, "//wsl.localhost/...".

                bool result = (test_path.StartsWith("%(prefix)//") ? test_path.AsSpan(10) : test_path).SequenceEqual(this.RepoPath);

                if (result)
                {
                    this.IsSafe = true;
                }
            }
        }
    }

    private static void ValidateOwndershipConfig(ref bool isSafe, string path, bool useEnv)
    {
        GitConfig config;
        try
        {
            config = LoadGlobalConfig(useEnv);
        }
        catch
        {
            return;
        }

        var ownershipData = new ValidateOwnershipData() { RepoPath = path, IsSafe = isSafe };

        try
        {
            foreach (var entry in config.EnumerateMultiVar("safe.directory"))
            {
                ownershipData.ValidateOwnershipCallback(entry);
            }

            isSafe = ownershipData.IsSafe;
        }
        catch (KeyNotFoundException)
        {
        }
    }

    private static unsafe void ValidateOwnershipPath(ref bool isSafe, string path)
    {
        var ownerLevel = GitPath.PathOwnerType.CurrentUser
             | GitPath.PathOwnerType.UserIsAdministrator
             | GitPath.PathOwnerType.RunningSudo;

        if (path is not null)
        {
            try
            {
                isSafe = GitPath.OwnerIs(path, ownerLevel);
            }
            catch (FileNotFoundException)
            {
                isSafe = true;
            }
        }
    }

    private void ValidateOwnershipOperation()
    {
        Span<string?> validation_paths = [null, null, null];
        int validation_len = 0;

        bool isSafe = false;

        if (this.WorkingDirectory != null)
        {
            validation_paths[validation_len++] = this.WorkingDirectory;
        }

        if (this.GitLink != null)
        {
            validation_paths[validation_len++] = this.GitLink;
        }

        validation_paths[validation_len++] = this.GitDirectory;

        string? path = null;

        for (int i = 0; i < validation_len; ++i)
        {
            path = validation_paths[i];

            ValidateOwnershipPath(ref isSafe, path);

            if (!isSafe)
            {
                break;
            }
        }

        if (isSafe)
        {
            ValidateOwndershipConfig(ref isSafe, validation_paths[0], this.UseEnv);
        }

        if (!isSafe)
        {
            throw new GitException($"Repository path '{path}' is not owned by the current user.");
        }
    }

    public struct RepoPaths
    {
        public string? GitDirectory;
        public string? WorkDirectory;
        public string? GitLink;
        public string? CommonDirectory;
    }

    public static unsafe void FindRepositoryTraverse(
        ref RepoPaths @out,
        string startPath,
        string? ceilingDirectories,
        GitRepositoryOpenFlags flags)
    {
        @out.GitDirectory = null;

        string path = Path.GetFullPath(startPath);

        // Each iteration first checks for a `.git` directory inside the current directory, then checks whether the
        // directory itself is a repository.
        //
        // For example, starting at /a/b/c, the candidates are checked in this order:
        // /a/b/c/.git, /a/b/c, /a/b/.git, /a/b, /a/.git, /a
        //
        // With the Bare or NoDotGit open flags (GitRepositoryOpenFlags), the start path is taken to be /a/b/c.git, so
        // ".git" is not appended on the first pass. minIterations is the number of passes that remain before moving
        // further up counts as a search.
        bool indotgit = false;
        int minIterations = 2;
        int ceilingOffset = 0;

        if ((flags & (GitRepositoryOpenFlags.Bare | GitRepositoryOpenFlags.NoDotGit)) != 0)
        {
            indotgit = true;
            minIterations = 1;
        }

        ulong initial_device = 0;

        while (true)
        {
            if ((flags & GitRepositoryOpenFlags.NoDotGit) == 0)
            {
                if (!indotgit)
                {
                    path = Path.Join(path, Constants.DotGit);
                }

                indotgit = !indotgit;
            }

            if (OperatingSystem.IsWindows())
            {
                if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1))
                {
                    throw new PlatformNotSupportedException("Windows versions below NT 6.1 are unsupported!");
                }

                FileAttributes attributes;
                fixed (char* pPath = path)
                {
                    attributes = (FileAttributes)Windows.GetFileAttributesW(pPath);
                }

                if ((uint)attributes != Windows.INVALID_FILE_ATTRIBUTES)
                {
                    // Value returned is identical to the System.IO.FileAttributes enumeration
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        if (IsValidRepositoryPath(path, flags, out string common_link))
                        {
                            @out.GitDirectory = path.Replace('\\', '/') + "/";
                            @out.GitLink = GitWorktree.ReadLink(path, Constants.GitDirFile);
                            @out.CommonDirectory = common_link;
                            break;
                        }
                    }
                    else if ((attributes & FileAttributes.Normal) != 0 && Path.GetFileName(path.AsSpan()).SequenceEqual(Constants.DotGit)) // GetFullPath on windows uses \ for all directory separators
                    {
                        string repoLink = ReadGitFile(path);

                        if (IsValidRepositoryPath(repoLink, flags, out string common_link))
                        {
                            @out.GitDirectory = repoLink;
                            @out.GitLink = path;
                            @out.CommonDirectory = common_link;
                        }

                        break;
                    }
                }
            }
            else
            {
                if (FileSystemHelpers.p_lstat(path, out var st))
                {
                    if (initial_device == 0)
                    {
                        initial_device = st.st_dev;
                    }
                    else if (st.st_dev != initial_device &&
                             (flags & GitRepositoryOpenFlags.CrossFileSystem) == 0)
                    {
                        break;
                    }

                    if (st.st_mode.IsDirectory) // directory
                    {
                        if (IsValidRepositoryPath(path, flags, out string common_link))
                        {
                            @out.GitDirectory = path + "/";
                            @out.GitLink = GitWorktree.ReadLink(path, Constants.GitDirFile);
                            @out.CommonDirectory = common_link;
                            break;
                        }
                    }
                    else if (st.st_mode.IsRegularFile) // regular file
                    {
                        string repoLink = ReadGitFile(path);

                        if (IsValidRepositoryPath(repoLink, flags, out string common_link))
                        {
                            @out.GitDirectory = repoLink;
                            @out.GitLink = path;
                            @out.CommonDirectory = common_link;
                        }

                        break;
                    }
                }
            }

            // Move up one directory. If we're in the .git directory, the parent itself is searched next. Otherwise the .git
            // directory of the parent is searched next (it is checked at the top of the loop).
            path = Path.GetDirectoryName(path)!;

            // Once the directory (and its .git, if applicable) has been checked, find the ceiling for a search.
            if (minIterations > 0 && --minIterations == 0)
            {
                ceilingOffset = FindCeilingDirOffset(path, ceilingDirectories);
            }

            if (minIterations == 0 && ((uint)ceilingOffset >= (uint)path.Length
                                       || (flags & GitRepositoryOpenFlags.NoSearch) != 0))
            {
                break;
            }
        }

        if ((flags & GitRepositoryOpenFlags.Bare) == 0)
        {
            if (string.IsNullOrEmpty(@out.GitDirectory))
            {
                @out.WorkDirectory = null;
            }
            else
            {
                ReadOnlySpan<char> pathSpan = path;
                pathSpan = Path.GetDirectoryName(pathSpan);

                @out.WorkDirectory = string.Create(pathSpan.Length + 1, pathSpan, (output, input) =>
                {
                    if (OperatingSystem.IsWindows())
                    {
                        input.Replace(output, '\\', '/');
                    }
                    else
                    {
                        input.CopyTo(output);
                    }

                    output[input.Length] = '/';
                });
            }
        }

        if (string.IsNullOrEmpty(@out.GitDirectory))
        {
            throw new GitException($"Could not find repository at '{startPath}'!");
        }
    }

    private static void FindRepository(
        ref RepoPaths @out,
        string startPath,
        string? ceilingDirectories,
        GitRepositoryOpenFlags flags)
    {
        if ((flags & GitRepositoryOpenFlags.FromEnvironment) != 0)
        {
            if (string.IsNullOrEmpty(startPath))
            {
                string? tmpPath = Environment.GetEnvironmentVariable("GIT_DIR");

                if (tmpPath != null)
                {
                    startPath = tmpPath;
                    flags |= GitRepositoryOpenFlags.NoSearch | GitRepositoryOpenFlags.NoDotGit;
                }
                else
                {
                    startPath = ".";
                }
            }

            if (string.IsNullOrEmpty(ceilingDirectories))
            {
                ceilingDirectories = Environment.GetEnvironmentVariable("GIT_CEILING_DIRECTORIES");
            }

            string? acrossFSStr = Environment.GetEnvironmentVariable("GIT_DISCOVERY_ACROSS_FILESYSTEM");

            if (bool.TryParse(acrossFSStr, out bool acrossFs) && acrossFs)
            {
                flags |= GitRepositoryOpenFlags.CrossFileSystem;
            }
        }

        FindRepositoryTraverse(ref @out, startPath, ceilingDirectories, flags);
    }

    private GitConfig? ObtainConfigAndSetOIDType()
    {
        var config = this.GetConfigSnapshot();
        int version = 0;

        if (config != null)
        {
            version = CheckRepositoryFormatVersion(config) ?? 0;

            CheckExtensions(config, version);
        }

        if (version > 0)
        {
            this.LoadObjectFormat(config!);
        }
        else
        {
            this.ObjectIdType = GitObjectIDType.Default;
        }

        return config;
    }

    private static bool HasConfigWorktree(GitConfig config)
    {
        return config.GetBoolean("extensions.worktreeconfig") ?? false;
    }

    private static GitConfig LoadConfig(
        GitRepository? repo,
        string? globalConfigPath,
        string? xdgConfigPath,
        string? systemConfigPath,
        string? programdataPath)
    {
        var config = new GitConfig();

        try
        {
            if (repo != null)
            {
                if (repo.TryGetItemPath(GitRepositoryItemType.Config, out string? configPath))
                {
                    AddLevel(config, configPath, GitConfigLevel.Local, repo);
                }

                if (HasConfigWorktree(config)
                    && repo.TryGetItemPath(GitRepositoryItemType.WorkTreeConfig, out configPath))
                {
                    AddLevel(config, configPath, GitConfigLevel.Worktree, repo);
                }
            }

            AddLevel(config, globalConfigPath, GitConfigLevel.Global, repo);
            AddLevel(config, xdgConfigPath, GitConfigLevel.XDG, repo);
            AddLevel(config, systemConfigPath, GitConfigLevel.System, repo);
            AddLevel(config, programdataPath, GitConfigLevel.ProgramData, repo);

            config.SetWriteOrder([GitConfigLevel.Local]);
        }
        catch
        {
            config.Dispose();
            throw;
        }

        return config;

        // A file that is unreadable (not found) is skipped rather than failing the load.
        static void AddLevel(GitConfig config, string? path, GitConfigLevel level, GitRepository? repo)
        {
            if (path == null)
            {
                return;
            }

            try
            {
                config.AddFileOnDisk(path, level, repo, false);
            }
            catch (GitConfigNotFoundException)
            {
            }
        }
    }

    private static string? ConfigPathSystem(bool useEnv)
    {
        if (useEnv)
        {
            if (bool.TryParse(Environment.GetEnvironmentVariable("GIT_CONFIG_NOSYSTEM"), out bool no_system)
                && no_system)
            {
                return null;
            }

            string? system = Environment.GetEnvironmentVariable("GIT_CONFIG_SYSTEM");
            if (system != null)
            {
                return system;
            }
        }

        return GitConfig.FindSystem();
    }

    private static string? ConfigPathGlobal(bool useEnv)
    {
        if (useEnv)
        {
            string? global = Environment.GetEnvironmentVariable("GIT_CONFIG_GLOBAL");

            if (global != null)
            {
                return global;
            }
        }

        return GitConfig.FindGlobal();
    }

    private void LoadNamespace()
    {
        if (!this.UseEnv)
        {
            return;
        }

        this.Namespace = Environment.GetEnvironmentVariable("GIT_NAMESPACE");
    }

    private bool RepositoryIsWorktree()
    {
        if (this.CommonDirectory != null && this.GitDirectory != null && this.CommonDirectory != this.GitDirectory)
        {
            return false;
        }

        string gitdir_link = Path.Combine(this.GitDirectory!, "gitdir");

        return Path.Exists(gitdir_link);
    }

    internal static GitRepository WrapObjectDatabase(GitObjectDatabase odb)
    {
        Debug.Assert(Enum.IsDefined(odb.Options_OID_Type));

        return new GitRepository { ObjectIdType = odb.Options_OID_Type, ObjectDatabase = odb };
    }

    private static int? CheckRepositoryFormatVersion(GitConfig config)
    {
        int? version = config.GetInt32("core.repositoryformatversion");

        if (version == null)
        {
            return null;
        }

        // assume success from here forward
        if (version < 0)
        {
            throw new GitException("Invalid repository version!");
        }

        if (version > Constants.GitRepositoryMaxVersion)
        {
            throw new GitException($"Unsupported repository version {version}; Only versions up to {Constants.GitRepositoryMaxVersion} are supported.");
        }

        return version;
    }

    private static readonly ImmutableArray<string> BuiltinExtensions = [
        "noop",
        "objectformat",
        "worktreeconfig",
        "preciousobjects"
    ];

    private static readonly HashSet<string> UserExtensions = [];

    private static void CheckExtensions(GitConfig config, int version)
    {
        if (version < 1)
        {
            return;
        }

        foreach (var entry in config.EnumerateRegex(@"^extensions\."))
        {
            const string extensionPrefix = "extensions.";
            Debug.Assert(entry.Name.StartsWith(extensionPrefix));

            var configExtension = entry.Name.AsSpan(extensionPrefix.Length);

            foreach (var extension in UserExtensions)
            {
                var extensionSpan = extension.AsSpan();
                bool reject = extensionSpan.StartsWith('!');
                if (reject)
                {
                    extensionSpan = extensionSpan[1..];
                }

                if (configExtension.SequenceEqual(extensionSpan))
                {
                    if (reject)
                    {
                        throw new GitException($"Unsupported extension name {entry.Name}");
                    }

                    return;
                }
            }

            foreach (var extension in BuiltinExtensions)
            {
                if (entry.Name == $"extensions.{extension}")
                {
                    return;
                }
            }
        }
    }

    private void LoadObjectFormat(GitConfig config)
    {
        if (!config.TryGetEntry("extensions.objectformat", out var entry))
        {
            this.ObjectIdType = GitObjectIDType.Default;
            return;
        }

        if (!Enum.TryParse<GitObjectIDType>(entry.Value, true, out var type))
        {
            throw new GitException($"Unknown object format '{entry.Value}'");
        }

        this.ObjectIdType = type;
    }

    private static GitConfig LoadGlobalConfig(bool useEnv)
    {
        string? system = ConfigPathSystem(useEnv),
            global = ConfigPathGlobal(useEnv),
            xdg = GitConfig.FindXDG(),
            programdata = GitConfig.FindProgramData();

        return LoadConfig(null, global, xdg, system, programdata);
    }

    private string GetObjectDatabasePath()
    {
        string? path = this.UseEnv ? Environment.GetEnvironmentVariable("GIT_OBJECT_DIRECTORY") : null;

        path ??= this.GetItemPath(GitRepositoryItemType.Objects);

        return path;
    }

    private void GetObjectDatabaseAlternates(GitObjectDatabase odb)
    {
        if (!this.UseEnv)
        {
            return;
        }

        ReadOnlySpan<char> alternates = Environment.GetEnvironmentVariable("GIT_ALTERNATE_OBJECT_DIRECTORIES");

        if (alternates.IsEmpty)
        {
            return;
        }

        foreach (var altRange in alternates.Split(Constants.PathListSeparator))
        {
            string alt = PathUtilities.PathStringPool.GetOrAdd(alternates[altRange]);

            odb.AddDiskAlternate(alt);
        }
    }

    internal void SetObjectFormat(GitObjectIDType type)
    {
        // Older clients may reject the `objectformat` extension even when it names a format they understand (SHA1).
        // Write it only when a non-default object format is in use.
        if (type == GitObjectIDType.Default)
        {
            return;
        }

        if (!this.IsEmpty() && this.ObjectIdType != type)
        {
            throw new InvalidOperationException("Cannot change Object ID Type of existing Repository.");
        }

        var config = this.Config;

        config.Set("core.repositoryformatversion", 1);
        config.Set("extensions.objectformat", type.ToString().ToLowerInvariant());

        // During repo init, some backends may be created with the default object ID type. Clear them so that they're
        // created again with the proper type.
        if (this.ObjectIdType != type)
        {
            this.ObjectIdType = type;
            this._indexField = null;
            this._odbField = null;
            this._refdbField = null;
        }
    }

    internal static IEnumerable<string> Extensions => BuiltinExtensions.Concat(UserExtensions).Distinct().Order();

    internal static void SetExtensions(IEnumerable<string> extensions)
    {
        var userExtensions = UserExtensions;
        userExtensions.Clear();

        foreach (string ext in extensions)
        {
            if (BuiltinExtensions.Contains(ext))
            {
                continue;
            }

            userExtensions.Add(ext);
        }
    }

    private static bool IsChangeModeSupported(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        if (UnixSyscall.lstat(path, out var st1) < 0)
        {
            return false;
        }

        if (UnixSyscall.chmod(path, st1.st_mode ^ StatMode.S_IXUSR) < 0)
        {
            return false;
        }

        if (UnixSyscall.lstat(path, out var st2) < 0)
        {
            return false;
        }

        return st1.st_mode != st2.st_mode;
    }

    private static bool IsFilesystemCaseInsensitive(string gitdirPath)
    {
        return Path.Exists(Path.Combine(gitdirPath, "CoNfIg"));
    }

    private static bool AreSymlinksSupported(string workDirectory, bool useEnv)
    {
        // On Windows, symlinks have to be opted into, like Git for Windows does. The system configuration is examined for
        // core.symlinks set to true. If found, the filesystem is then checked to see whether symlinks are actually
        // supported for the current user. If it isn't set, symlink support is neither tested nor enabled.
        if (OperatingSystem.IsWindows())
        {
            var config = LoadGlobalConfig(useEnv);

            if (config.GetBoolean("core.symlinks") != true)
            {
                return false;
            }
        }

        return GitPath.SupportsSymlinks(workDirectory);
    }

    private static void CreateEmptyFile(string filename, UnixFileMode mode)
    {
        using var handle = File.OpenHandle(filename, FileMode.Create, FileAccess.Write, FileShare.None);

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(handle, mode);
        }
    }

    private static GitConfig LocalConfig(GitRepository? repo, string repoDir, out string configDir)
    {
        string configPath = GitPath.PosixJoin(repoDir, GitConfig.FileNameInRepo);
        configDir = configPath;

        if (!File.Exists(configPath))
        {
            CreateEmptyFile(configPath, GitConfig.FileMode);
        }

        if (repo == null)
        {
            return GitConfig.OpenOnDisk(configPath);
        }

        var parent = repo.Config;

        if (!parent.TryOpenLevel(GitConfigLevel.Local, out var result))
        {
            parent.AddFileOnDisk(configPath, GitConfigLevel.Local, repo, false);

            result = parent.OpenLevel(GitConfigLevel.Local);
        }

        return result;
    }

    private static void InitFileSystemConfigs(
        GitConfig config,
        string configPath,
        string repoDir,
        string? workDir,
        bool updateIgnoreCase,
        bool useEnv)
    {
        workDir ??= repoDir;

        config.Set("core.filemode", IsChangeModeSupported(configPath));

        if (!AreSymlinksSupported(workDir, useEnv))
        {
            config.Set("core.symlinks", false);
        }
        else
        {
            config.DeleteEntry("core.symlinks");
        }

        if (updateIgnoreCase)
        {
            if (IsFilesystemCaseInsensitive(repoDir))
            {
                config.Set("core.ignorecase", true);
            }
            else
            {
                config.DeleteEntry("core.ignorecase");
            }
        }

#if GIT_I18N_ICONV
        config.Set("core.precomposeunicode", GitPath.DoesDecomposeUnicode(workDir));
#endif
    }

    private static void InitConfig(
        string repoDir,
        string workDir,
        GitRepositoryInitFlags flags,
        bool useEnv,
        UnixFileMode mode,
        GitObjectIDType type)
    {
        bool isBare = (flags & GitRepositoryInitFlags.Bare) != 0;
        int version = Constants.RepositoryVersionDefault;

        var config = LocalConfig(null, repoDir, out string configPath);

        if ((flags & InitFlags_IsReinit) == InitFlags_IsReinit)
        {
            version = CheckRepositoryFormatVersion(config) ?? Constants.RepositoryVersionDefault;
        }

        CheckExtensions(config, version);

        config.Set("core.bare", isBare);
        config.Set("core.repositoryformatversion", version);

        InitFileSystemConfigs(config, configPath, repoDir, workDir, (flags & InitFlags_IsReinit) == 0, useEnv);
        if (!isBare)
        {
            config.Set("core.logallrefupdates", true);

            if ((flags & InitFlags_NaturalWD) == 0)
            {
                string worktreePath = workDir;

                if ((flags & GitRepositoryInitFlags.RelativeGitlink) != 0)
                {
                    worktreePath = Path.GetRelativePath(repoDir, worktreePath);
                }

                if (OperatingSystem.IsWindows())
                {
                    worktreePath = worktreePath.Replace('\\', '/');
                }

                config.Set("core.worktree", worktreePath);
            }
            else if ((flags & InitFlags_IsReinit) != 0)
            {
                config.DeleteEntry("core.worktree");
            }
        }

        if (mode == InitSharedGroup)
        {
            config.Set("core.sharedrepository", 1);
            config.Set("receive.denyNonFastforwards", true);
        }
        else if (mode == InitSharedAll)
        {
            config.Set("core.sharedrepository", 2);
            config.Set("receive.denyNonFastforwards", true);
        }

        if (type != GitObjectIDType.Default)
        {
            config.Set("core.repositoryformatversion", 1);
            config.Set("extensions.objectformat", type.ToString().ToLowerInvariant());
        }
    }

    internal void ReinitFilesystem(bool recurse)
    {
        string repoDir = this.GitDirectory;

        var config = LocalConfig(this, repoDir, out string path);

        InitFileSystemConfigs(config, path, repoDir, this.WorkingDirectory, true, this.UseEnv);

        Array.Clear(this.configmap_cache);

        if (!this.IsBare && recurse)
        {
            foreach (var submodule in this.Submodules)
            {
                try
                {
                    var smrepo = submodule.Open();

                    smrepo.ReinitFilesystem(true);
                }
                catch
                {
                }
            }
        }
    }

    private static void WriteTemplate(
        string gitdir,
        bool allow_overwrite,
        string file,
        UnixFileMode mode,
        bool hidden,
        string content)
    {
        using var handle = File.OpenHandle(
            Path.Combine(gitdir, file),
            allow_overwrite ? FileMode.Create : FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None);

        if (OperatingSystem.IsWindows())
        {
            var attributes = File.GetAttributes(handle);

            var newAttributes = hidden ? attributes | FileAttributes.Hidden : attributes & ~FileAttributes.Hidden;

            if (attributes != newAttributes)
            {
                File.SetAttributes(handle, newAttributes);
            }
        }
        else
        {
            File.SetUnixFileMode(handle, mode);
        }

        using var writer = new StreamWriter(new FileStream(handle, FileAccess.Write), Constants.UTF8NoBOM);

        writer.Write(content);
    }

    private static bool WriteGitlink(string inDir, string toRepo, bool useRelativePath)
    {
        var span = Path.TrimEndingDirectorySeparator(toRepo.AsSpan());
        if (Path.GetFileName(span).SequenceEqual(Constants.DotGit)
            && Path.GetDirectoryName(span).SequenceEqual(inDir))

            // don't write gitlink to natural workdir
        {
            return false;
        }

        string dirpath = Path.Combine(inDir, Constants.DotGit);

        if (OperatingSystem.IsWindows())
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1))
            {
                Constants.ThrowWindowsPlatformNotSupported();
            }

            var attributes = GitPath.Win32GetFileAttributes(dirpath);

            if (attributes == null || (attributes & FileAttributes.Normal) == 0)
            {
                throw new GitException($"Cannot overwrite gitlink file into path '{inDir}'");
            }
        }
        else
        {
            if (UnixSyscall.lstat(dirpath, out var stat) != 0 || !stat.st_mode.IsRegularFile)
            {
                throw new GitException($"Cannot overwrite gitlink file into path '{inDir}'");
            }
        }

        string pathToRepo = toRepo;

        if (useRelativePath)
        {
            pathToRepo = Path.GetRelativePath(inDir, pathToRepo);
        }

        WriteTemplate(
            inDir,
            true,
            Constants.DotGit,
            Constants.DefaultFileMode,
            true,
            $"{Constants.GitFileContentPrefix} {pathToRepo}");
        return true;
    }

    private static UnixFileMode PickDirMode(GitRepositoryInitOptions options)
    {
        const UnixFileMode AllReadWriteExecutePerms = Constants.FileModeAllPermissions;

        return options.Mode switch
        {
            0 => AllReadWriteExecutePerms,
            InitSharedGroup => AllReadWriteExecutePerms & ~UnixFileMode.OtherWrite,
            InitSharedAll => AllReadWriteExecutePerms,
            _ => options.Mode
        };
    }

    private static void InitStructure(string repoDir, string workDir, ref GitRepositoryInitOptions options)
    {
        var mode = PickDirMode(options);
        bool chmod = options.Mode != 0;

        if (OperatingSystem.IsWindows() && (options.Flags & InitFlags_HasDotGit) != 0)
        {
            try
            {
                var attributes = File.GetAttributes(repoDir);

                if ((attributes & FileAttributes.Hidden) == 0)
                {
                    File.SetAttributes(repoDir, attributes | FileAttributes.Hidden);
                }
            }
            catch (Exception e)
            {
                throw new GitOSException("Failed to mark Git repository folder as hidden!", e);
            }
        }

        if ((options.Flags & GitRepositoryInitFlags.Bare) == 0 && (options.Flags & InitFlags_NaturalWD) == 0)
        {
            WriteGitlink(workDir, repoDir, (options.Flags & GitRepositoryInitFlags.RelativeGitlink) != 0);
        }

        bool externalTemplate = options.TemplatePath != null
            || (options.Flags & GitRepositoryInitFlags.ExternalTemplate) != 0;

        if (externalTemplate)
        {
            string? tdir;
            bool default_template = false;

            try
            {
                if ((tdir = options.TemplatePath) == null)
                {
                    try
                    {
                        using var config = GitConfig.OpenDefault();

                        tdir = config.GetString("init.templatedir");
                    }
                    catch
                    {
                        // ignore all errors and continue
                    }

                    if (tdir == null)
                    {
                        tdir = SystemDirectory.FindTemplateDirectory(false);
                        default_template = true;
                    }
                }

                if (!string.IsNullOrEmpty(tdir))
                {
                    var copyFlags = GitPath.CopyDirectoryFlags.CopySymlinks
                        | GitPath.CopyDirectoryFlags.SimpleTargetMode
                        | GitPath.CopyDirectoryFlags.CopyDotFiles;

                    if (options.Mode != 0)
                    {
                        copyFlags |= GitPath.CopyDirectoryFlags.ChangeModeDirectories;
                    }

                    GitPath.CopyRecursive(tdir, repoDir, copyFlags, mode);
                }
            }
            catch (Exception e)
            {
                if (!default_template && e is not FileNotFoundException)
                {
                    throw;
                }

                externalTemplate = false;
            }
        }

        foreach ((string path, var templateMode, string? content) in RepoTemplates)
        {
            if (content == null)
            {
                string tpath = Path.Combine(repoDir, path);
                FileSystemHelpers.CreateDirectory(tpath, mode);
            }
            else if (!externalTemplate)
            {
                string? desc = path == DescFile ? options.Description : null;

                WriteTemplate(repoDir, false, path, templateMode, false, desc ?? content);
            }
        }
    }

    private static void MakeDirParent(string path, UnixFileMode mode, bool skip2)
    {
        var parent = Path.GetDirectoryName(path.AsSpan());

        if (skip2)
        {
            parent = Path.GetDirectoryName(parent);
        }

        string tmpPath = GitPath.PathPool.GetOrAdd(parent);

        _ = OperatingSystem.IsWindows()
            ? Directory.CreateDirectory(tmpPath)
            : Directory.CreateDirectory(tmpPath, mode & ~UnixFileMode.OtherWrite);
    }

    private static void InitDirectories(
        string givenPath,
        ref GitRepositoryInitOptions options,
        out string repoPath,
        out string? workDirPath)
    {
        givenPath = GitPath.PathPool.GetOrAdd(Path.GetFullPath(givenPath).Replace('\\', '/'));

        Debug.Assert(GitPath.PathStringIsValid(null, givenPath, default, GitPath.DefaultValidation));

        bool isBare = (options.Flags & GitRepositoryInitFlags.Bare) != 0;

        bool has_dotgit = Path.GetFileName(givenPath.AsSpan().TrimEnd('/')).SequenceEqual(Constants.DotGit);

        if (!isBare && options.WorkingDirectoryPath == null && !has_dotgit)
        {
            repoPath = GitPath.PathPool.GetOrAdd(GitPath.PosixJoin(givenPath, Constants.DotGit));

            has_dotgit = true;
        }
        else
        {
            repoPath = givenPath;
        }

        if (has_dotgit)
        {
            options.Flags |= InitFlags_HasDotGit;
        }

        if (!isBare)
        {
            if (options.WorkingDirectoryPath != null)
            {
                workDirPath = Path.Combine(repoPath, options.WorkingDirectoryPath);
            }
            else if (has_dotgit)
            {
                workDirPath = GitPath.PathPool.GetOrAdd(Path.GetDirectoryName(repoPath.AsSpan()));
            }
            else
            {
                throw new GitException("Cannot pick working directory for non-bare repository that isn't a '.git' directory!");
            }
        }
        else
        {
            workDirPath = null;
        }

        bool natural_wd;
        {
            ReadOnlySpan<char> rpath = repoPath, wpath = workDirPath;

            natural_wd = has_dotgit
                && !wpath.IsEmpty
                && rpath.StartsWith(wpath)
                && rpath.Slice(wpath.Length).SequenceEqual("/" + Constants.DotGit);
        }


        if (natural_wd)
        {
            options.Flags |= InitFlags_NaturalWD;
        }

        var dirmode = PickDirMode(options);

        if ((options.Flags & GitRepositoryInitFlags.MakePath) != 0)
        {
            /* create path #4 */
            if (!string.IsNullOrEmpty(workDirPath))
            {
                FileSystemHelpers.CreateDirectory(workDirPath, dirmode);
            }

            if (!natural_wd)
            {
                FileSystemHelpers.CreateDirectory(repoPath, dirmode);
            }
        }
        else if ((options.Flags & GitRepositoryInitFlags.MakeDirectory) != 0)
        {
            if (!string.IsNullOrEmpty(workDirPath))
            {
                string parent = Path.GetDirectoryName(workDirPath)!;
                if (!Directory.Exists(parent))
                {
                    throw new DirectoryNotFoundException($"The directory '{parent}' does not exist!");
                }

                FileSystemHelpers.CreateDirectory(workDirPath, dirmode);
            }

            if (!natural_wd)
            {
                string parent = Path.GetDirectoryName(repoPath)!;
                if (!Directory.Exists(parent))
                {
                    throw new DirectoryNotFoundException($"The directory '{parent}' does not exist!");
                }

                FileSystemHelpers.CreateDirectory(repoPath, dirmode);
            }
        }

        if (has_dotgit)
        {
            if ((options.Flags & (GitRepositoryInitFlags.MakeDirectory | GitRepositoryInitFlags.MakePath)) == 0)
            {
                string parent = Path.GetDirectoryName(repoPath)!;

                if (!Directory.Exists(parent))
                {
                    throw new DirectoryNotFoundException($"The directory '{parent}' does not exist!");
                }
            }

            FileSystemHelpers.CreateDirectory(repoPath, dirmode);
        }

        repoPath = PrettifyPath_Directory(repoPath, null);

        if (!string.IsNullOrEmpty(workDirPath))
        {
            workDirPath = PrettifyPath_Directory(workDirPath, null);
        }
    }

    private static void InitHead(string repoDir, string? given)
    {
        string headPath = Path.Combine(repoDir, Constants.GitHeadFile);
        if (File.Exists(headPath) && given == null)
        {
            return;
        }

        string? initialHead = given;

        if (initialHead == null)
        {
            // Falls back to the default branch if the default config can't be opened or read
            try
            {
                using var config = GitConfig.OpenDefault();
                string? configBranch = config.GetString("init.defaultbranch");

                if (!string.IsNullOrEmpty(configBranch))
                {
                    initialHead = configBranch;
                }
            }
            catch (GitConfigException)
            {
            }
        }

        initialHead ??= Constants.GitDefaultBranch;

        CreateHEAD(repoDir, initialHead);
    }

    private static void InitCreateOrigin(GitRepository repository, string url)
    {
        GitRemote.Create(repository, Constants.GitRemoteOrigin, url, null, default);
    }

    internal void ConfigMapLookupCacheClear()
    {
        throw new NotImplementedException();
    }

    internal bool IsValidObjectId(in GitObjectID oid, GitObjectType type)
    {
        if (!GitOptions.StrictInputValidation)
            return true;

        if (this.ObjectDatabase.TryReadHeader(in oid, out _, out var actualType))
        {
            return type == GitObjectType.Any || type == actualType;
        }

        return false;
    }

    internal IEnumerable<GitRepository> EnumerateWorktreesInternal()
    {
        if (this.CommonDirectory == null)
        {
            yield return this;
            yield break;
        }

        using (var current = Open(this.CommonDirectory))
        {
            yield return current;
        }

        foreach (string name in this.WorktreeEnumerateNames())
        {
            var wt = this.WorktreeLookup(name);

            if (wt == null)
            {
                continue;
            }

            using (var current = OpenFromWorktree(wt))
            {
                yield return current;
            }
        }
    }

    internal int AbbreviationLength()
    {
        int length = this.ConfigMapLookup(GitConfigMapItem.Abbrev);

        if (length < GitConfigMapValues.AbbrevMinimum)
        {
            throw new GitConfigException($"Invalid Object ID Abbreviation setting: {length}");
        }

        int maxHexSize = this.ObjectIdType.HexSize;
        return length == GitConfigMapValues.AbbrevFalse ? maxHexSize : Math.Min(length, maxHexSize);
    }
}