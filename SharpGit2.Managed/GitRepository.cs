using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

using JetBrains.Annotations;

using Microsoft.IO;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.ReferenceDB;
using SharpGit2.Managed.Worktree;

namespace SharpGit2.Managed;

[Flags, PublicAPI]
public enum GitRepositoryOpenFlags : uint
{
    /// <summary>
    /// Only open the repository if it can be found directly in the start path. Parent directories are not searched.
    /// </summary>
    NoSearch = 1,

    /// <summary>
    /// Without this flag, the search stops at filesystem boundaries, i.e. where the device changes from a directory to
    /// its parent. For example, a search starting in "/home/user/source/" will not return "/.git/" as the repository
    /// when "/" is on a different filesystem from "/home".
    /// </summary>
    CrossFileSystem = 1 << 1,

    /// <summary>
    /// Opens the repository as a bare one regardless of core.bare, and defers loading the config file, for a faster
    /// setup. Unlike <seealso cref="GitRepository.Open(string, GitRepositoryOpenFlags, string?)"/>, this can follow gitlinks.
    /// </summary>
    Bare = 1 << 2,

    /// <summary>
    /// Skips the search that appends "/.git" to the start path. The repository is opened only when the start path
    /// is itself the git directory.
    /// </summary>
    NoDotGit = 1 << 3,

    /// <summary>
    /// Finds and opens a repository the way the git command-line tools do, honoring the environment variables they read.
    ///
    /// When set, the other flags and the ceiling directories argument are ignored, and a null path is accepted: the
    /// repository is located through <c>GIT_DIR</c>, or by searching from the current directory.
    ///
    /// The search honors $GIT_CEILING_DIRECTORIES and $GIT_DISCOVERY_ACROSS_FILESYSTEM. The opened repository honors
    /// $GIT_INDEX_FILE, $GIT_NAMESPACE, $GIT_OBJECT_DIRECTORY and $GIT_ALTERNATE_OBJECT_DIRECTORIES.
    ///
    /// This flag will later also make
    /// <see cref="GitRepository.Open(string?, GitRepositoryOpenFlags, string?)"/>
    /// honor $GIT_WORK_TREE and $GIT_COMMON_DIR. For now, that method fails when either of them is set.
    /// </summary>
    FromEnvironment = 1 << 4
}


[Flags, PublicAPI]
public enum GitRepositoryInitFlags : uint
{
    /// <summary>
    /// Creates a bare repository with no working directory.
    /// </summary>
    Bare = 1,

    /// <summary>
    /// Throws <see cref="GitRepositoryExistsException"/> if the path already appears to be a git repository.
    /// </summary>
    NoReinit = 1 << 1,

    /// <summary>
    /// Normally a "/.git/" will be appended to the repo path for
    /// non-bare repos (if it is not already there), but passing this flag
    /// prevents that behavior.
    /// </summary>
    NoDotGitFolder = 1 << 2,

    /// <summary>
    /// Creates the repository path and the working directory path as needed. The ".git" directory is created regardless
    /// of this flag. With this flag, the last component of both paths is created as needed too.
    /// </summary>
    MakeDirectory = 1 << 3,

    /// <summary>
    /// Recursively creates all components of the repository and working directory paths as necessary.
    /// </summary>
    MakePath = 1 << 4,

    /// <summary>
    /// By default the repository is set up from the built-in templates. This flag switches to external templates. The
    /// template directory is taken from the options when set, otherwise from the <c>init.templatedir</c> global config,
    /// otherwise from "/usr/share/git-core/templates" if that exists.
    /// </summary>
    ExternalTemplate = 1 << 5,

    /// <summary>
    /// If an alternate working directory is specified, relative paths are used for the git directory and core.worktree.
    /// </summary>
    RelativeGitlink = 1 << 6
}

[PublicAPI]
public enum GitRepositoryItemType
{
    GitDir,
    WorkDir,
    CommonDir,
    Index,
    Objects,
    Refs,
    PackedRefs,
    Remotes,
    Config,
    Info,
    Hooks,
    Logs,
    Modules,
    WorkTrees,
    WorkTreeConfig,
    _Last
}

[PublicAPI]
public struct GitRepositoryInitOptions
{
    public GitRepositoryInitFlags Flags { get; set; }

    public UnixFileMode Mode { get; set; }

    public string? WorkingDirectoryPath { get; set; }

    public string? Description { get; set; }

    public string? TemplatePath { get; set; }

    public string? InitialHead { get; set; }

    public string? OriginUrl { get; set; }

    public GitObjectIDType ObjectIDType { get; set; }

    /// <summary>The reference storage of a new repository; 0 means the default, <see cref="GitReferenceDatabaseType.Files"/>.</summary>
    public GitReferenceDatabaseType ReferenceDatabaseType { get; set; }
}

[PublicAPI]
public sealed partial class GitRepository : IDisposable
{
    internal static readonly RecyclableMemoryStreamManager StreamManager = new();

    public static GitRepository Open(string repoPath)
    {
        return Open(repoPath, GitRepositoryOpenFlags.NoSearch, null);
    }

    /// <param name="repoPath">
    /// Where to start looking. May be <see langword="null"/> with <see cref="GitRepositoryOpenFlags.FromEnvironment"/>:
    /// then <c>GIT_DIR</c>, or else the current directory.
    /// </param>
    public static GitRepository Open(string? repoPath, GitRepositoryOpenFlags flags, string? ceilingDirectories = null)
    {
        if ((flags & GitRepositoryOpenFlags.FromEnvironment) == 0)
        {
            ArgumentException.ThrowIfNullOrEmpty(repoPath);
        }

        RepoPaths paths = default;

        FindRepository(ref paths, repoPath ?? "", ceilingDirectories, flags);

        var repo = new GitRepository()
        {
            UseEnv = (flags & GitRepositoryOpenFlags.FromEnvironment) != 0,
            GitDirectory = paths.GitDirectory!
        };

        if (!string.IsNullOrEmpty(paths.GitLink))
        {
            repo.GitLink = paths.GitLink;
        }

        if (!string.IsNullOrEmpty(paths.CommonDirectory))
        {
            repo.CommonDirectory = paths.CommonDirectory;
        }

        repo.IsWorktree = repo.RepositoryIsWorktree();

        repo.ReadRepositoryFormat();

        repo.LoadGrafts();

        if ((flags & GitRepositoryOpenFlags.Bare) != 0)
        {
            repo.IsBare = true;
        }
        else
        {
            using var config = repo.GetConfigSnapshot();

            if (config != null)
            {
                repo.LoadConfigData(config);
                repo.LoadWorkDirectory(config, paths.WorkDirectory);
            }
        }

        repo.LoadNamespace();

        if (ValidateOwnership)
        {
            repo.ValidateOwnershipOperation();
        }

        return repo;
    }

    public static GitRepository OpenBare(string barePath)
    {
        string path = PrettifyPath_Directory(barePath, null);

        if (!IsValidRepositoryPath(path, default, out string commonPath))
        {
            throw new GitException("Path is not a repository!");
        }

        var repo = new GitRepository()
        {
            GitDirectory = path,
            CommonDirectory = commonPath,
            IsBare = true
        };

        repo.ReadRepositoryFormat();

        return repo;
    }

    /// <summary>
    /// Creates a repository that exists only in memory: bare, with no git directory and no working directory.
    /// </summary>
    /// <remarks>
    /// It comes with almost nothing:
    /// <list type="bullet">
    /// <item><description>no object database: set one with <see cref="SetObjectDatabase"/> (for instance holding a
    /// <see cref="GitMempackBackend"/>), until then <see cref="ObjectDatabase"/> throws;</description></item>
    /// <item><description>no index: set one with <see cref="SetIndex"/>, until then <see cref="Index"/>
    /// throws;</description></item>
    /// <item><description>no references: lookups find nothing, enumerations are empty and writes throw;</description></item>
    /// <item><description>only the global and system configuration: <see cref="Config"/> writes go to the global file,
    /// unless you set your own configuration with <see cref="SetConfig"/>.</description></item>
    /// </list>
    /// Whatever needs the git directory on disk (FETCH_HEAD, a gitlink from <see cref="SetWorkingDirectory"/>, ...)
    /// throws.
    /// </remarks>
    /// <param name="objectIdType">The object ID type; <see cref="GitObjectIDType.Default"/> is SHA-1.</param>
    public static GitRepository CreateInMemory(GitObjectIDType objectIdType = GitObjectIDType.Default) => new(objectIdType);

    /// <summary>
    /// Creates a repository in memory (like <see cref="CreateInMemory"/>) around an existing object database, which
    /// decides its object ID type.
    /// </summary>
    /// <param name="objectDatabase">The object database.</param>
    /// <param name="repositoryOwns">
    /// <see langword="true"/> gives the repository sole ownership of <paramref name="objectDatabase"/>: it is disposed
    /// with the repository. <see langword="false"/> leaves the ownership with the caller, who is responsible for disposing
    /// it, after the repository stops using it.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="objectDatabase"/> belongs to another repository.</exception>
    public static GitRepository WrapObjectDatabase(GitObjectDatabase objectDatabase, bool repositoryOwns)
    {
        ArgumentNullException.ThrowIfNull(objectDatabase);
        Debug.Assert(Enum.IsDefined(objectDatabase.Options_OID_Type));

        var repo = new GitRepository(objectDatabase.Options_OID_Type);

        try
        {
            repo.SetObjectDatabase(objectDatabase, repositoryOwns);
        }
        catch
        {
            repo.Dispose();
            throw;
        }

        return repo;
    }

    /// <summary>
    /// Opens the repository of the linked worktree <paramref name="worktree"/>, through the ".git" file of its working
    /// directory.
    /// </summary>
    /// <exception cref="GitWorktreeException">The worktree's "gitdir" file doesn't point to a ".git" file.</exception>
    /// <exception cref="GitException">The worktree can't be opened (its files or the parent repository are missing).</exception>
    public static GitRepository OpenFromWorktree(GitWorktree worktree)
    {
        ArgumentNullException.ThrowIfNull(worktree);

        string path = worktree.GitLinkPath;

        // The gitdir file of the worktree must point to the ".git" file of its working directory
        if (path.Length <= Constants.DotGit.Length || !path.EndsWith(Constants.DotGit, StringComparison.OrdinalIgnoreCase))
        {
            throw new GitWorktreeException($"Worktree gitlink '{path}' does not point to a '.git' file!");
        }

        return Open(path[..^4]);
    }

    public static string? Discover(string startPath, bool acrossFS = true, string? ceilingDirectories = null)
    {
        var flags = acrossFS ? GitRepositoryOpenFlags.CrossFileSystem : default;
        RepoPaths paths = default;

        FindRepository(ref paths, startPath, ceilingDirectories, flags);

        return paths.GitDirectory;
    }

    public static GitRepository InitRepository(string path, bool isBare)
    {
        GitRepositoryInitOptions options = new()
        {
            Flags = GitRepositoryInitFlags.MakePath // Original project does not love this default
                | (isBare ? GitRepositoryInitFlags.Bare : 0)
        };

        return InitRepository_Internal(path, ref options);
    }

    public static GitRepository InitRepository(string path, in GitRepositoryInitOptions options)
    {
        var copy = options; // Internal methods are expected to modify this, so make a copy

        return InitRepository_Internal(path, ref copy);
    }

    private static GitRepository InitRepository_Internal(
        string path,
        ref GitRepositoryInitOptions options,
        bool useEnvironment = false)
    {
        var oid_type = GitObjectIDType.Default;

        if (options.ObjectIDType != 0)
            oid_type = options.ObjectIDType;

        var refdbType = options.ReferenceDatabaseType != 0 ? options.ReferenceDatabaseType : GitReferenceDatabaseType.Files;
        string? initialHead = null;
        var refdbInitFlags = (ReferenceDatabaseBackendInitFlags)0;

        InitDirectories(path, ref options, out string repoPath, out string? workdirpath);

        if ((options.Flags & GitRepositoryInitFlags.Bare) != 0)
        {
            workdirpath = null;
        }

        if (IsValidRepositoryPath(
                repoPath,
                useEnvironment ? GitRepositoryOpenFlags.FromEnvironment : default,
                out string commonPath))
        {
            if ((options.Flags & GitRepositoryInitFlags.NoReinit) != 0)
            {
                throw new GitException($"Attempted to reinitialize '{path}'");
            }

            options.Flags |= InitFlags_IsReinit;

            InitConfig(repoPath, workdirpath, options.Flags, useEnvironment, options.Mode, oid_type, refdbType);

            // Reinitializing only resets HEAD when a new target is given
            if (options.InitialHead != null)
            {
                initialHead = GetInitialHead(options.InitialHead, ref refdbInitFlags);
            }
        }
        else
        {
            InitStructure(repoPath, workdirpath, ref options);
            InitConfig(repoPath, workdirpath, options.Flags, useEnvironment, options.Mode, oid_type, refdbType);

            // HEAD and "refs/" must exist whatever the ref format, or the directory isn't recognized as a repository.
            // A HEAD from the template stays; the invalid one written here is for the backend to overwrite.
            if (!File.Exists(Path.Combine(repoPath, Constants.GitHeadFile)))
            {
                CreateInvalidHead(repoPath);
                refdbInitFlags |= ReferenceDatabaseBackendInitFlags.ForceHead;
            }

            FileSystemHelpers.CreateDirectory(Path.Combine(repoPath, Constants.RefsDir), PickDirMode(options));

            // Computed even with a HEAD file, which e.g. reftables don't use: the backend checks for an existing HEAD
            initialHead = GetInitialHead(options.InitialHead, ref refdbInitFlags);
        }

        var repo = Open(repoPath);

        try
        {
            repo.ReferenceDatabase.Initialize(initialHead, options.Mode, refdbInitFlags);
        }
        catch
        {
            repo.Dispose();
            throw;
        }

        if (options.OriginUrl != null)
        {
            InitCreateOrigin(repo, options.OriginUrl);
        }

        return repo;
    }

    public bool IsBare { get; private set; }
    /// <summary>
    /// Whether the repository is a linked worktree (its git directory is in <c>.git/worktrees/</c> of another
    /// repository).
    /// </summary>
    public bool IsWorktree { get; private set; }

    /// <summary>The ".git" file pointing to the git directory, if the repository was opened through one.</summary>
    internal string? GitLink { get; private set; }

    public string? WorkingDirectory { get; private set; }

    private volatile bool _disposed = false;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, true))
        {
            return;
        }

        // Only what the repository owns is disposed (see SetObjectDatabase, SetReferenceDatabase and SetConfig)
        if (this.SwapConfig(null, false) is { } config)
        {
            this.ReleaseConfig(config);
        }

        if (this.SwapReferenceDatabase(null, false) is { } refdb)
        {
            ReleaseOwned(refdb);
        }

        Interlocked.Exchange(ref this._indexField, null);
        this._submoduleCache = null;

        if (this.SwapObjectDatabase(null, false) is { } odb)
        {
            this.ReleaseObjectDatabase(odb);
        }
    }

    public void SetWorkingDirectory(string workingDirectory, bool updateGitLink)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);

        string path = PrettifyPath_Directory(workingDirectory, null);

        if (this.WorkingDirectory == path)
        {
            return;
        }

        if (updateGitLink)
        {
            var config = this.Config;

            bool necessary = WriteGitlink(path, this.RequireGitDirectory(), false);

            if (necessary)
            {
                config.Set("core.worktree", path);
            }
            else
            {
                config.DeleteEntry("core.worktree");
            }

            config.Set("core.bare", false);
        }

        this.WorkingDirectory = path;
        this.IsBare = false;
    }

    /// <summary>
    /// Turns the repository into a bare one: sets <c>core.bare</c>, removes <c>core.worktree</c> and forgets the
    /// working directory. The working directory's files (and a gitlink pointing here) are left alone.
    /// </summary>
    public void SetBare()
    {
        if (this.IsBare)
        {
            return;
        }

        var config = this.Config;

        config.Set("core.bare", true);
        config.UpdateEntry("core.worktree", null, true, true);

        this.WorkingDirectory = null;
        this.IsBare = true;
    }

    private string? GitDirectory;
    internal string? CommonDirectory;

    /// <summary>
    /// The namespace references are kept in (<c>refs/namespaces/&lt;name&gt;/</c>), from <c>GIT_NAMESPACE</c> or
    /// <see cref="SetNamespace"/>; <see langword="null"/> for none.
    /// </summary>
    public string? Namespace { get; private set; }

    /// <summary>
    /// Sets the namespace references are kept in, or clears it with <see langword="null"/>.
    /// </summary>
    /// <remarks>
    /// The namespace is read when the reference database is opened, so it applies to a database opened
    /// afterwards: set it before the first reference access. The reftable backend doesn't support namespaces and
    /// throws <see cref="GitReferenceException"/> when it's opened with one.
    /// </remarks>
    /// <param name="namespace">A namespace like <c>foo</c> or <c>foo/bar</c> (nested namespaces).</param>
    public void SetNamespace(string? @namespace)
    {
        this.Namespace = @namespace;
    }
    public string? RepositoryPath => this.GitDirectory;

    public string? IdentityName { get; private set; }
    public string? IdentityEmail { get; private set; }

    public void SetIdentity(string name, string email)
    {
        this.IdentityName = name;
        this.IdentityEmail = email;
    }

    /// <summary>
    /// The object format of the repository, from <c>extensions.objectformat</c>. Every object ID in the
    /// repository has this type.
    /// </summary>
    public GitObjectIDType ObjectIdType { get; private set; } = GitObjectIDType.Default;

    /// <summary>How the repository stores its references, from <c>extensions.refStorage</c>.</summary>
    internal GitReferenceDatabaseType ReferenceDatabaseType { get; private set; } = GitReferenceDatabaseType.Files;

    /// <summary>
    /// Retrieves and resolves the reference HEAD points to.
    /// </summary>
    /// <returns>
    /// <see langword="null"/> when HEAD points to a non-existent branch, or a valid <see cref="GitReference"/> object.
    /// </returns>
    public GitReference? GetHead()
    {
        var head = this.References.Lookup(Constants.GitHeadFile);

        Debug.Assert(head != null, "HEAD reference was null somehow!");

        if (head.ReferenceType == GitReferenceType.Direct)
        {
            return head;
        }

        return this.References.LookupResolved(head.SymbolicTarget!, -1);
    }

    /// <summary>
    /// Whether HEAD points directly at a commit instead of at a branch.
    /// </summary>
    public bool IsHeadDetached => this.References.TryLookup(Constants.GitHeadFile, out var head) && head.ReferenceType == GitReferenceType.Direct;

    public bool IsHeadUnborn => this.GetHead() == null; // TODO: Optimize this to be cheaper (`this.GetHead()` allocates, among other things)

    /// <summary>
    /// Retrieves and resolves HEAD of the linked worktree <paramref name="worktreeName"/>.
    /// </summary>
    /// <returns>
    /// <see langword="null"/> when the worktree's HEAD points to a branch without commits. A branch (shared by all
    /// worktrees) is returned as a reference of this repository; a detached HEAD, or a worktree-specific reference, is
    /// returned without a repository (a snapshot: <see cref="GitReference.Repository"/> throws), as the worktree's
    /// repository isn't kept open.
    /// </returns>
    /// <exception cref="GitWorktreeException">There's no valid worktree named <paramref name="worktreeName"/>.</exception>
    public GitReference? GetHeadForWorktree(string worktreeName)
    {
        (var head, var resolved) = this.LookupHeadForWorktree(worktreeName);

        if (resolved == null)
        {
            return null;
        }

        var database = resolved.ReferenceType == GitReferenceType.Direct
                       && head.ReferenceType == GitReferenceType.Symbolic
                       && !GitReferenceDatabaseFileSystemBackend.IsPerWorktreeRef(resolved.ReferenceName)
            ? this.ReferenceDatabase
            : null;

        return GitReference.Create(resolved.ReferenceName, resolved.DirectTarget, resolved.peel, database);
    }

    /// <summary>
    /// Whether HEAD of the linked worktree <paramref name="worktreeName"/> points directly at a commit instead of at a
    /// branch.
    /// </summary>
    /// <exception cref="GitWorktreeException">There's no valid worktree named <paramref name="worktreeName"/>.</exception>
    public bool IsHeadDetachedForWorktree(string worktreeName)
    {
        return this.LookupHeadForWorktree(worktreeName).Head.ReferenceType != GitReferenceType.Symbolic;
    }

    private (GitReference Head, GitReference? Resolved) LookupHeadForWorktree(string worktreeName)
    {
        ArgumentException.ThrowIfNullOrEmpty(worktreeName);

        var worktree = this.WorktreeLookup(worktreeName)
                       ?? throw new GitWorktreeException($"Worktree '{worktreeName}' not found!");

        using var repo = OpenFromWorktree(worktree);

        var head = repo.References.Lookup(Constants.GitHeadFile);

        var resolved = head.ReferenceType == GitReferenceType.Direct
            ? head
            : repo.References.LookupResolved(head.SymbolicTarget!, -1);

        return (head, resolved);
    }

    public string GetItemPath(GitRepositoryItemType item)
    {
        if (this.TryGetItemPath(item, out string? path))
        {
            return path;
        }

        throw this.GitDirectory is null
            ? new GitException("the repository has no git directory (it's in memory)")
            : new GitException($"Could not find path for item {item}!");
    }

    /// <summary>
    /// The git directory, for what needs it on disk. A repository without one (<see cref="CreateInMemory"/>,
    /// <see cref="WrapObjectDatabase"/>) throws, rather than working relative to the current directory.
    /// </summary>
    /// <exception cref="GitException">The repository has no git directory.</exception>
    internal string RequireGitDirectory() =>
        this.GitDirectory ?? throw new GitException("the repository has no git directory (it's in memory)");

    public bool TryGetItemPath(GitRepositoryItemType item, [NotNullWhen(true)] out string? path)
    {
        (var parent, var fallback, string? name, bool isDir) = Items[(int)item];

        string? parentPath = ResolvedParentPath(this, parent, fallback);

        if (parentPath == null)
        {
            path = null;
            return false;
        }

        Debug.Assert(parentPath.Length > 0);

        if (name != null || isDir)
        {
            // $"{parentPath}/{name}{(name != null && isDir ? "/" : "")}" but more efficient
            var handler = new DefaultInterpolatedStringHandler(0, 4, null, stackalloc char[256]);

            handler.AppendFormatted(parentPath);

            if (!Path.EndsInDirectorySeparator(parentPath))
            {
                handler.AppendFormatted("/");
            }

            if (name != null)
            {
                handler.AppendFormatted(name);

                if (isDir)
                {
                    handler.AppendFormatted("/");
                }
            }

            parentPath = handler.ToStringAndClear();
        }

        path = parentPath;
        return true;

        static string? ResolvedParentPath(
            GitRepository repo,
            GitRepositoryItemType item,
            GitRepositoryItemType fallback)
        {
            string? parent = item switch
            {
                GitRepositoryItemType.GitDir => repo.RepositoryPath,
                GitRepositoryItemType.WorkDir => repo.WorkingDirectory,
                GitRepositoryItemType.CommonDir => repo.CommonDirectory,
                _ => throw new ArgumentException("Invalid item directory!")
            };

            if (parent == null && fallback != GitRepositoryItemType._Last)
            {
                parent = fallback switch
                {
                    GitRepositoryItemType.GitDir => repo.RepositoryPath,
                    GitRepositoryItemType.WorkDir => repo.WorkingDirectory,
                    GitRepositoryItemType.CommonDir => repo.CommonDirectory,
                    _ => throw new ArgumentException("Invalid item directory!")
                };
            }

            return parent;
        }
    }

    public GitConfig? GetConfigSnapshot()
    {
        return this.Config.CreateSnapshot();
    }

    public bool IsEmpty()
    {
        var head = this.ReferenceLookup(Constants.GitHeadFile);

        Debug.Assert(head != null, "HEAD reference was null somehow!");

        string initialBranch = this.GetInitialBranch();

        return head.ReferenceType == GitReferenceType.Symbolic
               && head.SymbolicTarget == initialBranch
               && !this.References.Any();
    }

    public string GetInitialBranch()
    {
        string branch;
        if (this.Config.TryGetEntry("init.defaultbranch", out var entry) && !string.IsNullOrEmpty(entry.Value))
        {
            branch = Constants.RefsHeadsDir + entry.Value;

            if (!GitReference.IsReferenceNameValid(branch))
            {
                throw new GitConfigException("The value of init.defaultbranch is not a valid branch name!");
            }
        }
        else
        {
            branch = Constants.RefsHeadsDir + Constants.GitDefaultBranch;
            Debug.Assert(GitReference.IsReferenceNameValid(branch), "Default branch name is not a valid branch name!");
        }

        return branch;
    }

    /// <summary>
    /// Makes HEAD point to <paramref name="referenceName"/>. A branch (even one that does not exist yet, which makes
    /// HEAD unborn) is pointed to symbolically; any other reference detaches HEAD at the commit it points to.
    /// </summary>
    /// <remarks>This does not update the index or the working directory.</remarks>
    /// <exception cref="GitException">The branch is checked out in a linked worktree.</exception>
    public void SetHead(string referenceName)
    {
        ArgumentNullException.ThrowIfNull(referenceName);

        var current = this.References.Lookup(Constants.GitHeadFile);
        string logMessage = CheckoutMessage(current, referenceName);

        this.References.TryLookup(referenceName, out var reference);

        if (reference != null
            && current.ReferenceType == GitReferenceType.Symbolic
            && current.SymbolicTarget != reference.ReferenceName
            && reference is GitLocalBranch { IsCheckedOut: true })
        {
            throw new GitException(
                $"cannot set HEAD to reference '{reference.ReferenceName}' as it is the current HEAD of a linked repository.");
        }

        if (reference != null)
        {
            if (reference.IsBranch)
            {
                this.References.Create(Constants.GitHeadFile, reference.ReferenceName, true, logMessage);
            }
            else
            {
                this.Detach(reference.DirectTarget, reference.IsTag || reference.IsRemote ? referenceName : null);
            }
        }
        else if (GitReference.ReferenceNameIsBranch(referenceName))
        {
            this.References.Create(Constants.GitHeadFile, referenceName, true, logMessage);
        }
        else
        {
            // Only a branch may be unborn; anything else that doesn't exist is reported as not found
            throw new GitReferenceNotFoundException($"The reference '{referenceName}' could not be found!");
        }
    }

    /// <summary>
    /// Detaches HEAD at the commit <paramref name="committish"/> peels to.
    /// </summary>
    public void SetHeadDetached(in GitObjectID committish)
    {
        this.Detach(committish, null);
    }

    /// <summary>
    /// Detaches HEAD at the commit of <paramref name="committish"/>; the reflog names it the way it was looked up
    /// (for example the revspec it was parsed from).
    /// </summary>
    public void SetHeadDetached(GitAnnotatedCommit committish)
    {
        ArgumentNullException.ThrowIfNull(committish);

        this.Detach(committish.Id, committish.Description);
    }

    /// <summary>
    /// Detaches HEAD at the commit it points to (through its branch).
    /// </summary>
    /// <exception cref="GitUnbornBranchException">HEAD points to a branch without commits.</exception>
    public void DetachHead()
    {
        var current = this.References.Lookup(Constants.GitHeadFile);

        var oldHead = this.GetHead()
                      ?? throw new GitUnbornBranchException($"reference '{current.SymbolicTarget}' not found");

        var commit = this.Objects.Lookup(in oldHead.DirectTarget, GitObjectType.Commit);

        string logMessage = CheckoutMessage(current, commit.ObjectID.ToString());

        this.References.Create(Constants.GitHeadFile, in oldHead.DirectTarget, true, logMessage);
    }

    /// <summary>
    /// Detaches HEAD at the commit the object peels to. The reflog names it by <paramref name="newName"/>, or by its id
    /// when there is no name.
    /// </summary>
    private void Detach(in GitObjectID id, string? newName)
    {
        var current = this.References.Lookup(Constants.GitHeadFile);

        var peeled = this.Objects.Lookup(in id).Peel(GitObjectType.Commit);

        string logMessage = CheckoutMessage(current, newName ?? peeled.ObjectID.ToString());

        this.References.Create(Constants.GitHeadFile, in peeled.ObjectID, true, logMessage);
    }

    /// <summary>
    /// The reflog message of a checkout that moves HEAD: "checkout: moving from &lt;old&gt; to &lt;new&gt;".
    /// </summary>
    private static string CheckoutMessage(GitReference old, string newName)
    {
        string from = old.ReferenceType == GitReferenceType.Symbolic
            ? GitReference.GetShorthand(old.SymbolicTarget!)
            : old.DirectTarget.ToString();

        string to = GitReference.ReferenceNameIsBranch(newName) || GitReference.ReferenceNameIsTag(newName) || GitReference.ReferenceNameIsRemote(newName)
            ? GitReference.GetShorthand(newName)
            : newName;

        return $"checkout: moving from {from} to {to}";
    }

    public GitObject? RevParseSingle(string spec)
    {
        return GitRevParse.RevParse(this, spec).Item1;
    }
}