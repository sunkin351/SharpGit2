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

    // Read from GitOptions, the single source for these two settings.
    internal static bool FSyncGitDir => GitOptions.FSyncGitDir;
    internal static bool ValidateOwnership => GitOptions.ValidateOwnership;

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

        // HEAD is per worktree, objects and refs are in the common directory
        if (!File.Exists(Path.Combine(repoPath, Constants.GitHeadFile))
            || !Directory.Exists(Path.Combine(commonPath, "objects"))
            || !Directory.Exists(Path.Combine(commonPath, "refs")))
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

    // Ownership of the object database, reference database and configuration. The repository disposes what it owns:
    // the ones it creates itself, and the ones handed to it with repositoryOwns = true. A "borrowed" flag is only true
    // while its field holds an object the caller still owns, so a field that is null always has the flag cleared; the
    // lazy initializers rely on that and publish their (owned) object with a plain CompareExchange. Replacing and
    // releasing take the lock.
    private readonly Lock _ownershipLock = new();
    private bool _odbBorrowed, _refdbBorrowed, _configBorrowed;

    private volatile GitObjectDatabase? _odbField;

    /// <summary>
    /// The object database of the repository, loaded on first use.
    /// </summary>
    /// <seealso cref="SetObjectDatabase"/>
    public GitObjectDatabase ObjectDatabase => this._odbField ?? this.ObjectDatabaseLazyInit();

    [MethodImpl(MethodImplOptions.NoInlining)] // This is the code path that shouldn't be executed often, don't inline it.
    private GitObjectDatabase ObjectDatabaseLazyInit()
    {
        string odb_path = this.GetObjectDatabasePath();
        var odb = new GitObjectDatabase(this.ObjectIdType);
        odb.Repository = this;

        this.GetObjectDatabaseAlternates(odb);

        odb.SetCaps(GitObjectDatabaseCapabilities.FromOwner);
        odb.AddDefaultBackends(odb_path, false, 0);

        if (Interlocked.CompareExchange(ref this._odbField, odb, null) is { } existing)
        {
            odb.Dispose();
            return existing;
        }

        return odb;
    }

    /// <summary>
    /// Replaces the object database of the repository.
    /// </summary>
    /// <remarks>
    /// This is how a caller supplies the storage for an extension it supports (see <see cref="SetUserExtensions"/>):
    /// open the repository, then set a database with its own backends. The previous database is disposed if the
    /// repository owned it.
    /// </remarks>
    /// <param name="objectDatabase">The new object database; it must use the object ID type of the repository.</param>
    /// <param name="repositoryOwns">
    /// <see langword="true"/> gives the repository sole ownership of <paramref name="objectDatabase"/>: it is disposed
    /// when it is replaced or the repository is disposed. <see langword="false"/> leaves the ownership with the caller,
    /// who is responsible for disposing it, after the repository stops using it.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="objectDatabase"/> uses a different object ID type, or belongs to another repository.
    /// </exception>
    public void SetObjectDatabase(GitObjectDatabase objectDatabase, bool repositoryOwns)
    {
        ArgumentNullException.ThrowIfNull(objectDatabase);
        ObjectDisposedException.ThrowIf(this._disposed, this);

        if (objectDatabase.Options_OID_Type != this.ObjectIdType)
        {
            throw new ArgumentException(
                $"The object database uses {objectDatabase.Options_OID_Type} object IDs, but the repository uses {this.ObjectIdType}.",
                nameof(objectDatabase));
        }

        if (objectDatabase.Repository is { } owner && !ReferenceEquals(owner, this))
        {
            throw new ArgumentException("The object database belongs to another repository.", nameof(objectDatabase));
        }

        objectDatabase.Repository = this;

        if (this.SwapObjectDatabase(objectDatabase, repositoryOwns) is { } previous)
        {
            ReleaseObjectDatabase(previous);
        }
    }

    private (GitObjectDatabase Database, bool Owned)? SwapObjectDatabase(GitObjectDatabase? value, bool repositoryOwns)
    {
#pragma warning disable CS0420 // Exchanged under the lock with Interlocked, which keeps the volatile semantics
        return this.Swap(ref this._odbField, ref this._odbBorrowed, value, repositoryOwns) is { } previous
            ? (previous.Value, previous.Owned)
            : null;
#pragma warning restore CS0420
    }

    private void ReleaseObjectDatabase((GitObjectDatabase Database, bool Owned) previous)
    {
        var (database, owned) = previous;

        if (ReferenceEquals(database, this._odbField))
        {
            return;
        }

        if (ReferenceEquals(database.Repository, this))
        {
            database.Repository = null;
        }

        if (owned)
        {
            database.Dispose();
        }
    }

    /// <summary>
    /// Exchanges an owned field. Returns the previous value with whether the repository owned it, unless it's
    /// <paramref name="value"/> itself (then only the ownership changes).
    /// </summary>
    private (T Value, bool Owned)? Swap<T>(ref T? field, ref bool borrowed, T? value, bool repositoryOwns)
        where T : class
    {
        T? previous;
        bool previousBorrowed;

        lock (this._ownershipLock)
        {
            // Checked under the lock: Dispose sets the flag before it releases the fields (value = null)
            if (value != null)
            {
                ObjectDisposedException.ThrowIf(this._disposed, this);
            }

            // A null field always has the flag cleared, so a lazily created (owned) object published in the
            // meantime is still seen as owned.
            previousBorrowed = borrowed;
            previous = Interlocked.Exchange(ref field, value);
            borrowed = value != null && !repositoryOwns;
        }

        if (previous == null || ReferenceEquals(previous, value))
        {
            return null;
        }

        return (previous, !previousBorrowed);
    }

    private volatile GitReferenceDatabase? _refdbField;

    /// <summary>
    /// The reference database of the repository, loaded on first use.
    /// </summary>
    /// <seealso cref="SetReferenceDatabase"/>
    public GitReferenceDatabase ReferenceDatabase => this._refdbField ?? this.ReferenceDatabaseLazyInit();

    [MethodImpl(MethodImplOptions.NoInlining)] // This is the code path that shouldn't be executed often, don't inline it.
    private GitReferenceDatabase ReferenceDatabaseLazyInit()
    {
        var db = GitReferenceDatabase.Open(this);

        if (Interlocked.CompareExchange(ref this._refdbField, db, null) is { } existing)
        {
            db.Dispose();
            return existing;
        }

        return db;
    }

    /// <summary>
    /// Replaces the reference database of the repository.
    /// </summary>
    /// <remarks>
    /// This is how a caller supplies the storage for an extension it supports (see <see cref="SetUserExtensions"/>):
    /// open the repository, then set a database with its own <see cref="GitReferenceDatabase.Backend"/>. The previous
    /// database is disposed if the repository owned it.
    /// </remarks>
    /// <param name="referenceDatabase">
    /// The new reference database; it must have been created for this repository
    /// (<see cref="GitReferenceDatabase(GitRepository)"/>).
    /// </param>
    /// <param name="repositoryOwns">
    /// <see langword="true"/> gives the repository sole ownership of <paramref name="referenceDatabase"/>: it is
    /// disposed when it is replaced or the repository is disposed. <see langword="false"/> leaves the ownership with
    /// the caller, who is responsible for disposing it, after the repository stops using it.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="referenceDatabase"/> was created for another repository.</exception>
    public void SetReferenceDatabase(GitReferenceDatabase referenceDatabase, bool repositoryOwns)
    {
        ArgumentNullException.ThrowIfNull(referenceDatabase);
        ObjectDisposedException.ThrowIf(this._disposed, this);

        // A reference database is bound to its repository when it's created.
        if (!ReferenceEquals(referenceDatabase.Repository, this))
        {
            throw new ArgumentException("The reference database was created for another repository.", nameof(referenceDatabase));
        }

        if (this.SwapReferenceDatabase(referenceDatabase, repositoryOwns) is { } previous)
        {
            ReleaseOwned(previous);
        }
    }

    private (GitReferenceDatabase Database, bool Owned)? SwapReferenceDatabase(GitReferenceDatabase? value, bool repositoryOwns)
    {
#pragma warning disable CS0420 // Exchanged under the lock with Interlocked, which keeps the volatile semantics
        return this.Swap(ref this._refdbField, ref this._refdbBorrowed, value, repositoryOwns);
#pragma warning restore CS0420
    }

    private static void ReleaseOwned<T>((T Value, bool Owned) previous) where T : IDisposable
    {
        if (previous.Owned)
        {
            previous.Value.Dispose();
        }
    }

    private volatile GitConfig? _configField;

    /// <summary>
    /// The configuration of the repository, loaded on first use.
    /// </summary>
    /// <seealso cref="SetConfig"/>
    public GitConfig Config => this._configField ?? this.ConfigLazyInit();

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

        config.ParentRepository = this;

        if (Interlocked.CompareExchange(ref this._configField, config, null) is { } existing)
        {
            config.ParentRepository = null;
            config.Dispose();
            return existing;
        }

        return config;
    }

    /// <summary>
    /// Replaces the configuration of the repository.
    /// </summary>
    /// <remarks>The previous configuration is disposed if the repository owned it.</remarks>
    /// <param name="config">The new configuration.</param>
    /// <param name="repositoryOwns">
    /// <see langword="true"/> gives the repository sole ownership of <paramref name="config"/>: it is disposed when it
    /// is replaced or the repository is disposed. <see langword="false"/> leaves the ownership with the caller, who is
    /// responsible for disposing it, after the repository stops using it.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="config"/> belongs to another repository.</exception>
    public void SetConfig(GitConfig config, bool repositoryOwns)
    {
        ArgumentNullException.ThrowIfNull(config);
        ObjectDisposedException.ThrowIf(this._disposed, this);

        if (config.ParentRepository is { } owner && !ReferenceEquals(owner, this))
        {
            throw new ArgumentException("The configuration belongs to another repository.", nameof(config));
        }

        config.ParentRepository = this;

        var previous = this.SwapConfig(config, repositoryOwns);

        this.ConfigMapLookupCacheClear();

        if (previous is { } released)
        {
            ReleaseConfig(released);
        }
    }

    private (GitConfig Config, bool Owned)? SwapConfig(GitConfig? value, bool repositoryOwns)
    {
#pragma warning disable CS0420 // Exchanged under the lock with Interlocked, which keeps the volatile semantics
        return this.Swap(ref this._configField, ref this._configBorrowed, value, repositoryOwns);
#pragma warning restore CS0420
    }

    private void ReleaseConfig((GitConfig Config, bool Owned) previous)
    {
        var (config, owned) = previous;

        if (ReferenceEquals(config, this._configField))
        {
            return;
        }

        if (ReferenceEquals(config.ParentRepository, this))
        {
            config.ParentRepository = null;
        }

        if (owned)
        {
            config.Dispose();
        }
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
    /// <exception cref="GitUnbornBranchException">HEAD is unborn.</exception>
    internal GitTree GetHeadTree()
    {
        var head = this.GetHead() ?? throw new GitUnbornBranchException("reference 'HEAD' is unborn");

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

        // A relative gitdir is relative to the directory of the ".git" file, not the current directory
        return PrettifyPath_Directory(result, Path.GetDirectoryName(Path.GetFullPath(filePath)));
    }

    private class ValidateOwnershipData
    {
        public required string RepoPath;
        public string? tmp;
        public bool IsSafe;

        // Config callback for the safe.directory entries of a path.
        public void ValidateOwnershipCallback(GitConfigEntry entry)
        {
            string? value = entry.Value;

            if (string.IsNullOrEmpty(value))
            {
                this.IsSafe = false;
            }
            else if (value == "*")
            {
                this.IsSafe = true;
            }
            else
            {
                string tmp = value;

                // A value ending with "/*" is a prefix match; only the '*' is stripped, the slash stays
                bool isPrefix = tmp.EndsWith("/*", StringComparison.Ordinal);

                if (isPrefix)
                {
                    tmp = tmp[..^1];
                }

                if (!PathUtilities.IsRootPath(tmp))
                {
                    // The value must not have a trailing slash
                    if (tmp.Length == 0 || (!isPrefix && tmp[^1] == '/'))
                    {
                        return;
                    }

                    if (!isPrefix)
                    {
                        tmp += "/";
                    }
                }

                this.tmp = tmp;

                // Git for Windows gives a leading "%(prefix)/" a special meaning: it stands for the install prefix. A leading
                // "//" is needed for an absolute Unix-style path, because a single leading "/" used to mean the prefix. This
                // emulates that for absolute paths only, without the install prefix. WSL users can skip the rule entirely by
                // passing the literal filesystem path, "//wsl.localhost/...".
                ReadOnlySpan<char> testPath = tmp;

                if (testPath.StartsWith("%(prefix)//", StringComparison.Ordinal))
                {
                    testPath = testPath["%(prefix)/".Length..];
                }

                bool match = isPrefix
                    ? this.RepoPath.AsSpan().StartsWith(testPath, StringComparison.Ordinal)
                    : testPath.SequenceEqual(this.RepoPath);

                if (match)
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

        // The safe.directory allowlist is only consulted for a path that isn't safe already
        if (!isSafe)
        {
            ValidateOwndershipConfig(ref isSafe, validation_paths[0]!, this.UseEnv);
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
                    // Only a file named .git is a gitlink (a start path that's some other file is searched from its folder)
                    else if (st.st_mode.IsRegularFile && IsDotGitFileName(path)) // regular file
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
            throw new GitRepositoryNotFoundException($"Could not find repository at '{startPath}'!");
        }
    }

    // The path ends with "/.git"
    private static bool IsDotGitFileName(string path) =>
        path.EndsWith("/" + Constants.DotGit, StringComparison.Ordinal)
        || (OperatingSystem.IsWindows() && path.EndsWith("\\" + Constants.DotGit, StringComparison.Ordinal));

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

    private void ReadRepositoryFormat()
    {
        // Only the repository's own configuration is read here, and a missing file is fine. Conditional includes can't
        // be evaluated yet: they may depend on the format that is being read (for example "onbranch" conditions), so
        // OpenOnDisk passes no repository and they are skipped (plain includes are still read).
        string configPath = this.GetItemPath(GitRepositoryItemType.Config);
        GitConfig? config;

        try
        {
            config = GitConfig.OpenOnDisk(configPath);
        }
        catch (GitConfigNotFoundException)
        {
            config = null;
        }

        using (config)
        {
            int version = config != null ? CheckRepositoryFormatVersion(config) ?? 0 : 0;

            if (config != null)
            {
                CheckExtensions(config, version);
            }

            if (version > 0)
            {
                this.LoadObjectFormat(config!);
                this.ReferenceDatabaseType = LoadRefStorageFormat(config!);
            }
            else
            {
                this.ObjectIdType = GitObjectIDType.Default;
                this.ReferenceDatabaseType = GitReferenceDatabaseType.Files;
            }
        }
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
        // Worktrees cannot have the same commondir and gitdir
        if (this.CommonDirectory != null && this.GitDirectory != null && this.CommonDirectory == this.GitDirectory)
        {
            return false;
        }

        string gitdir_link = Path.Combine(this.GitDirectory!, "gitdir");

        return Path.Exists(gitdir_link);
    }

    internal static GitRepository WrapObjectDatabase(GitObjectDatabase odb)
    {
        Debug.Assert(Enum.IsDefined(odb.Options_OID_Type));

        var repo = new GitRepository { ObjectIdType = odb.Options_OID_Type };

        // Wrapping the object database leaves the caller its own reference; the internal callers hand theirs over.
        repo.SetObjectDatabase(odb, repositoryOwns: true);

        return repo;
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
        "preciousobjects",
        // "files" or "reftable" (LoadRefStorageFormat)
        "refstorage",
        // Worktree link files with relative paths (git worktree add --relative-paths); GitWorktree.ReadLink and
        // ReadGitFile resolve them.
        "relativeworktrees"
    ];

    // Sorted (ordinal) and without duplicates or builtin names. Replaced as a whole, so a check reads one consistent
    // list without a lock.
    private static ImmutableArray<string> s_userExtensions = [];

    /// <summary>
    /// The repository extensions that repositories may use: the ones supported by the library, minus the ones negated
    /// with <see cref="SetUserExtensions"/>, plus the ones added with it. Sorted by ordinal.
    /// </summary>
    /// <remarks>
    /// A repository at format version 1 that has an <c>extensions.&lt;name&gt;</c> entry in its configuration for an
    /// extension that isn't in this list can't be opened.
    /// </remarks>
    public static ImmutableArray<string> SupportedExtensions
    {
        get
        {
            var user = s_userExtensions;
            var builder = ImmutableArray.CreateBuilder<string>(BuiltinExtensions.Length + user.Length);

            foreach (string builtin in BuiltinExtensions)
            {
                if (!user.Contains('!' + builtin))
                {
                    builder.Add(builtin);
                }
            }

            foreach (string extension in user)
            {
                if (!extension.StartsWith('!'))
                {
                    builder.Add(extension);
                }
            }

            builder.Sort(StringComparer.Ordinal);

            return builder.DrainToImmutable();
        }
    }

    /// <summary>
    /// Sets the repository extensions the caller supports, replacing the ones set before. This is process wide.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Git refuses to work with a repository that uses an extension it doesn't understand. Adding a name here doesn't
    /// implement anything: it declares that the caller takes responsibility for the extension, so repositories using
    /// it can be opened. The caller then handles what the extension means itself, for example by only doing
    /// operations the extension doesn't affect, or by supplying its own storage with
    /// <see cref="SetObjectDatabase"/> or <see cref="SetReferenceDatabase"/> after opening the repository.
    /// </para>
    /// <para>
    /// A name prefixed with <c>!</c> negates an extension the library supports, so repositories using it are refused,
    /// e.g. <c>["!noop", "newext"]</c>. Names of supported extensions are ignored, as are duplicates. Names are
    /// compared with the configuration's lowercase keys, so they have to be lowercase to match.
    /// </para>
    /// </remarks>
    /// <param name="extensions">The extension names; an empty list restores the defaults.</param>
    public static void SetUserExtensions(IEnumerable<string> extensions)
    {
        ArgumentNullException.ThrowIfNull(extensions);

        var set = new SortedSet<string>(StringComparer.Ordinal);

        foreach (string extension in extensions)
        {
            ArgumentException.ThrowIfNullOrEmpty(extension, nameof(extensions));

            if (!BuiltinExtensions.Contains(extension))
            {
                set.Add(extension);
            }
        }

        ImmutableInterlocked.InterlockedExchange(ref s_userExtensions, [.. set]);
    }

    private static void CheckExtensions(GitConfig config, int version)
    {
        if (version < 1)
        {
            return;
        }

        var user = s_userExtensions;

        // Every entry has to be valid: the scan stops at the first error.
        foreach (var entry in config.EnumerateRegex(@"^extensions\."))
        {
            if (!IsValidExtension(entry.Name, user))
            {
                throw new GitException($"unsupported extension name {entry.Name}");
            }
        }
    }

    private static bool IsValidExtension(string entryName, ImmutableArray<string> userExtensions)
    {
        const string extensionPrefix = "extensions.";
        Debug.Assert(entryName.StartsWith(extensionPrefix, StringComparison.Ordinal));

        // Names are compared as stored: the section and the key are lowercase.
        string extension = entryName[extensionPrefix.Length..];

        // A '!' prefix explicitly disables an extension.
        // The sorted list is scanned, and the first entry that matches once its '!' is ignored decides. "!name" sorts
        // before "name", so a rejection wins when both are set.
        if (userExtensions.Contains('!' + extension))
        {
            return false;
        }

        return userExtensions.Contains(extension) || BuiltinExtensions.Contains(extension);
    }

    private void LoadObjectFormat(GitConfig config)
    {
        if (!config.TryGetEntry("extensions.objectformat", out var entry))
        {
            this.ObjectIdType = GitObjectIDType.Default;
            return;
        }

        // A bare "objectformat" key has no value. It is reported as a missing value, the way git reports it.
        if (entry.Value == null)
        {
            throw new GitException("missing value for 'extensions.objectformat'");
        }

        if (!TryParseObjectFormat(entry.Value, out var type))
        {
            throw new GitException($"unknown object format '{entry.Value}'");
        }

        this.ObjectIdType = type;
    }

    // Exact, case sensitive names only
    internal static bool TryParseObjectFormat(string name, out GitObjectIDType type)
    {
        switch (name)
        {
            case "sha1":
                type = GitObjectIDType.SHA1;
                return true;
            case "sha256":
                type = GitObjectIDType.SHA256;
                return true;
            default:
                type = default;
                return false;
        }
    }

    internal static string GetObjectFormatName(GitObjectIDType type) => type switch
    {
        GitObjectIDType.SHA1 => "sha1",
        GitObjectIDType.SHA256 => "sha256",
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    // "files" is the default refstorage format
    private static GitReferenceDatabaseType LoadRefStorageFormat(GitConfig config)
    {
        if (!config.TryGetEntry("extensions.refstorage", out var entry))
        {
            return GitReferenceDatabaseType.Files;
        }

        if (entry.Value is null)
        {
            throw new GitException("missing value for 'extensions.refstorage'");
        }

        return TryParseRefStorageFormat(entry.Value, out var type)
            ? type
            : throw new GitException($"unknown refstorage format '{entry.Value}'");
    }

    // Exact names only
    internal static bool TryParseRefStorageFormat(string name, out GitReferenceDatabaseType type)
    {
        type = name switch
        {
            "files" => GitReferenceDatabaseType.Files,
            "reftable" => GitReferenceDatabaseType.Reftable,
            _ => 0,
        };

        return type != 0;
    }

    internal static string GetRefStorageFormatName(GitReferenceDatabaseType type) => type switch
    {
        GitReferenceDatabaseType.Files => "files",
        GitReferenceDatabaseType.Reftable => "reftable",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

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
        config.Set("extensions.objectformat", GetObjectFormatName(type));

        // During repo init, some backends may be created with the default object ID type. Clear them so that they're
        // created again with the proper type.
        if (this.ObjectIdType != type)
        {
            this.ObjectIdType = type;

            if (Interlocked.Exchange(ref this._indexField, null) is { } index)
            {
                index.Owner = null;
            }

            if (this.SwapObjectDatabase(null, false) is { } odb)
            {
                ReleaseObjectDatabase(odb);
            }

            if (this.SwapReferenceDatabase(null, false) is { } refdb)
            {
                ReleaseOwned(refdb);
            }

            // The grafts and shallow roots parse ids of the repository's type, so they are reloaded with the new one (a shallow
            // SHA-256 clone writes its shallow file after this)
            this._grafts = null;
            this.shallowGrafts = null;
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

        // On platforms that don't precompose (not Apple), don't even set core.precomposeunicode
        if (GitPath.PrecomposeUnicodeSupported)
        {
            config.Set("core.precomposeunicode", GitPath.DoesDecomposeUnicode(workDir));
        }
    }

    private static void InitConfig(
        string repoDir,
        string workDir,
        GitRepositoryInitFlags flags,
        bool useEnv,
        UnixFileMode mode,
        GitObjectIDType type,
        GitReferenceDatabaseType refdbType)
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
            config.Set("extensions.objectformat", GetObjectFormatName(type));
        }

        if (refdbType != GitReferenceDatabaseType.Files)
        {
            config.Set("core.repositoryformatversion", 1);
            config.Set("extensions.refstorage", GetRefStorageFormatName(refdbType));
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
            // The error of the submodule enumeration is ignored (for example a .gitmodules with a duplicated path).
            List<GitSubmodule> submodules;

            try
            {
                submodules = GitSubmodules.Enumerate(this);
            }
            catch (Exception e) when (e is GitException or IOException or UnauthorizedAccessException)
            {
                return;
            }

            // Errors from the filesystem reinit are cleared.
            foreach (var submodule in submodules)
            {
                try
                {
                    using var smrepo = submodule.Open();

                    smrepo.ReinitFilesystem(true);
                }
                catch (Exception e) when (e is GitException or IOException or UnauthorizedAccessException)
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

        // Don't write a gitlink to the natural working directory
        if (Path.GetFileName(span).SequenceEqual(Constants.DotGit)
            && Path.GetDirectoryName(span).SequenceEqual(Path.TrimEndingDirectorySeparator(inDir.AsSpan())))
        {
            return false;
        }

        string dirpath = Path.Combine(inDir, Constants.DotGit);

        // Only something other than a file in the way is an error
        if (FileSystemHelpers.p_stat(dirpath, out var stat) && !stat.st_mode.IsRegularFile)
        {
            throw new GitException($"Cannot overwrite gitlink file into path '{inDir}'");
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
            $"{Constants.GitFileContentPrefix} {pathToRepo}\n");
        return true;
    }

    private static UnixFileMode PickDirMode(GitRepositoryInitOptions options)
    {
        const UnixFileMode AllReadWriteExecutePerms = Constants.FileModeAllPermissions;

        return options.Mode switch
        {
            // The shared modes keep S_ISGID, so new files get the directory's group
            0 => AllReadWriteExecutePerms,
            InitSharedGroup => (AllReadWriteExecutePerms & ~UnixFileMode.OtherWrite) | UnixFileMode.SetGroup,
            InitSharedAll => AllReadWriteExecutePerms | UnixFileMode.SetGroup,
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

                // The mode is applied with a chmod when one is given, as mkdir applies the umask and may drop S_ISGID
                FileSystemHelpers.CreateDirectory(tpath, mode, chmod ? DirectoryCreateOptions.Default | DirectoryCreateOptions.ChangeMode : DirectoryCreateOptions.Default);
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

        // (a directory path may end in a separator, which isn't an empty component here)
        Debug.Assert(GitPath.PathStringIsValid(null, Path.TrimEndingDirectorySeparator(givenPath.AsSpan()), default, GitPath.DefaultValidation));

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
                FileSystemHelpers.CreateDirectory(workDirPath, dirmode & ~UnixFileMode.SetGroup);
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

                FileSystemHelpers.CreateDirectory(workDirPath, dirmode & ~UnixFileMode.SetGroup);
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

        // The repository directory gets S_ISGID with a chmod, as mkdir doesn't set it
        if ((dirmode & UnixFileMode.SetGroup) != 0
            && !OperatingSystem.IsWindows()
            && ((options.Flags & (GitRepositoryInitFlags.MakeDirectory | GitRepositoryInitFlags.MakePath)) != 0 || has_dotgit))
        {
            File.SetUnixFileMode(repoPath, dirmode);
        }

        repoPath = PrettifyPath_Directory(repoPath, null);

        if (!string.IsNullOrEmpty(workDirPath))
        {
            workDirPath = PrettifyPath_Directory(workDirPath, null);
        }
    }

    // The given HEAD is forced; otherwise init.defaultbranch, or the default branch, is used. Short names are branches.
    private static string GetInitialHead(string? given, ref ReferenceDatabaseBackendInitFlags flags)
    {
        string? initialHead = given;

        if (initialHead != null)
        {
            flags |= ReferenceDatabaseBackendInitFlags.ForceHead;
        }
        else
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

        return initialHead.StartsWith(Constants.RefsDir, StringComparison.Ordinal) ? initialHead : Constants.RefsHeadsDir + initialHead;
    }

    /// <summary>
    /// Writes the HEAD that marks a directory as a git directory before its reference database is set up: HEAD and
    /// "refs/" must exist whatever the ref format.
    /// </summary>
    private static void CreateInvalidHead(string gitDir)
    {
        File.WriteAllText(Path.Combine(gitDir, Constants.GitHeadFile), $"{Constants.GitSymRef}{GitReferenceDatabase.InvalidHead}");
    }

    private static void InitCreateOrigin(GitRepository repository, string url)
    {
        GitRemote.Create(repository, Constants.GitRemoteOrigin, url, null, default);
    }

    internal void ConfigMapLookupCacheClear()
    {
        Array.Clear(this.configmap_cache);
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

            GitRepository current;

            try
            {
                current = OpenFromWorktree(wt);
            }
            catch (GitRepositoryNotFoundException)
            {
                // A worktree whose directory is gone is skipped
                continue;
            }

            using (current)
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