using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

using JetBrains.Annotations;

using Microsoft.IO;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ReferenceDB;
using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Submodule;
using SharpGit2.Managed.Tree;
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
    /// Returns <see cref="GitError.Exists"/> if the path already looks like a git repository.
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

    public static GitRepository Open(string repoPath, GitRepositoryOpenFlags flags, string? ceilingDirectories = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(repoPath);

        RepoPaths paths = default;

        FindRepository(ref paths, repoPath, ceilingDirectories, flags);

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

#if GIT_EXPERIMENTAL_SHA256
        if (options.ObjectIDType != 0)
            oid_type = options.ObjectIDType;
#endif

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

            bool necessary = WriteGitlink(path, this.GitDirectory, false);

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

    private string GitDirectory;
    internal string? CommonDirectory;

    public string? Namespace { get; private set; }
    public string RepositoryPath => this.GitDirectory;

    public string? IdentityName { get; private set; }
    public string? IdentityEmail { get; private set; }

    public void SetIdentity(string name, string email)
    {
        this.IdentityName = name;
        this.IdentityEmail = email;
    }

    internal GitObjectIDType ObjectIdType { get; private set; } = GitObjectIDType.Default;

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

        return new GitReference(resolved.ReferenceName, resolved.DirectTarget, resolved.peel, database);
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

        throw new GitException($"Could not find path for item {item}!");
    }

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
            && reference.IsBranch
            && reference.BranchIsCheckedOut())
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

    public BranchCollection Branches => new(this);

    [PublicAPI]
    public readonly struct BranchCollection(GitRepository parentRepository)
    {
        private readonly ReferenceCollection _collection = parentRepository.References;

        public GitReference Create(string branchName, GitCommit target, bool force)
        {
            return parentRepository.BranchCreate(branchName, target, force);
        }

        public GitReference Create(string branchName, GitAnnotatedCommit target, bool force)
        {
            return parentRepository.BranchCreate(branchName, target, force);
        }

        public IEnumerable<(GitBranch, GitBranchType)> EnumerateBranches(GitBranchType type)
        {
            return parentRepository.BranchEnumerate(type);
        }

        public GitReference? Lookup(string branchName, GitBranchType type)
        {
            return parentRepository.BranchLookup(branchName, type);
        }

        public string? GetUpstreamName(string referenceName)
        {
            return parentRepository.BranchUpstreamName(referenceName);
        }

        public string? GetRemoteName(string referenceName)
        {
            return parentRepository.BranchRemoteName(referenceName);
        }

        public string? GetUpstreamRemote(string referenceName)
        {
            return parentRepository.BranchUpstreamRemote(referenceName);
        }

        public string? GetUpstreamMerge(string referenceName)
        {
            return parentRepository.BranchUpstreamMerge(referenceName);
        }
    }

    public ObjectCollection Objects => new(this);

    [PublicAPI]
    public readonly struct ObjectCollection(GitRepository parentRepository)
    {
        public GitObject Lookup(in GitObjectID id, GitObjectType type = GitObjectType.Any)
        {
            return parentRepository.ObjectLookup(in id, type);
        }

        public GitObject LookupPrefix(in GitObjectID id, ushort prefixLength, GitObjectType type = GitObjectType.Any)
        {
            return parentRepository.ObjectLookupPrefix(in id, prefixLength, type);
        }

        public bool TryLookup(in GitObjectID id, [NotNullWhen(true)] out GitObject? resultObject, GitObjectType type = GitObjectType.Any)
        {
            return parentRepository.TryObjectLookup(in id, type, out resultObject);
        }

        public bool TryLookupPrefix(in GitObjectID id, ushort prefixLength, [NotNullWhen(true)] out GitObject? resultObject, GitObjectType type = GitObjectType.Any)
        {
            return parentRepository.TryObjectLookupPrefix(in id, prefixLength, type, out resultObject);
        }

        public GitBlob LookupBlob(in GitObjectID id)
        {
            return (GitBlob)parentRepository.ObjectLookup(in id, GitObjectType.Blob);
        }

        public GitCommit LookupCommit(in GitObjectID id)
        {
            return (GitCommit)parentRepository.ObjectLookup(in id, GitObjectType.Commit);
        }

        public GitTag LookupTag(in GitObjectID id)
        {
            return (GitTag)parentRepository.ObjectLookup(in id, GitObjectType.Tag);
        }

        public GitTree LookupTree(in GitObjectID id)
        {
            return (GitTree)parentRepository.ObjectLookup(in id, GitObjectType.Tree);
        }

        public GitBlob LookupBlobPrefix(in GitObjectID id, ushort prefixLength)
        {
            return (GitBlob)parentRepository.ObjectLookupPrefix(in id, prefixLength, GitObjectType.Blob);
        }

        public GitCommit LookupCommitPrefix(in GitObjectID id, ushort prefixLength)
        {
            return (GitCommit)parentRepository.ObjectLookupPrefix(in id, prefixLength, GitObjectType.Commit);
        }

        public GitTag LookupTagPrefix(in GitObjectID id, ushort prefixLength)
        {
            return (GitTag)parentRepository.ObjectLookupPrefix(in id, prefixLength, GitObjectType.Tag);
        }

        public GitTree LookupTreePrefix(in GitObjectID id, ushort prefixLength)
        {
            return (GitTree)parentRepository.ObjectLookupPrefix(in id, prefixLength, GitObjectType.Tree);
        }
    }

    public ReferenceCollection References => new(this);

    // This isn't decorated with anything like `IReadOnlyCollection<T>` because this is backed by the filesystem
    // instead of managed memory.
    [PublicAPI]
    public readonly struct ReferenceCollection(GitRepository parentRepository) : IEnumerable<GitReference>
    {
        /// <summary>
        /// Whether any reference exists in this repository. This is an optimization point for <c>IsEmpty()</c>.
        /// </summary>
        /// <returns><see langword="true"/> if any references exist in this repository, otherwise <see langword="false"/></returns>
        public bool Any()
        {
            return parentRepository.ReferencesEnumerateNames(null).Any();
        }

        public GitReference Create(
            string referenceName,
            in GitObjectID id,
            bool force,
            string? logMessage = null)
        {
            return parentRepository.ReferenceCreate(referenceName, in id, force, logMessage);
        }

        public GitReference Create(
            string referenceName,
            string symbolicTarget,
            bool force,
            string? logMessage = null)
        {
            return parentRepository.ReferenceCreate(referenceName, symbolicTarget, force, logMessage);
        }

        public GitReference CreateMatching(
            string referenceName,
            in GitObjectID id,
            bool force,
            in GitObjectID oldId,
            string? logMessage = null)
        {
            return parentRepository.ReferenceCreateMatching(referenceName, in id, force, in oldId, logMessage);
        }

        public GitReference CreateMatching(
            string referenceName,
            string symbolicTarget,
            bool force,
            string oldTarget,
            string? logMessage = null)
        {
            return parentRepository.ReferenceCreateMatching(
                referenceName,
                symbolicTarget,
                force,
                oldTarget,
                logMessage);
        }

        /// <summary>
        /// Looks up a reference by its name.
        /// </summary>
        /// <param name="referenceName"></param>
        /// <returns></returns>
        public GitReference Lookup(string referenceName)
        {
            return parentRepository.ReferenceLookup(referenceName);
        }

        public bool TryLookup(string? referenceName, [NotNullWhen(true)] out GitReference? reference)
        {
            if (referenceName == null)
            {
                reference = null;
                return false;
            }

            return parentRepository.ReferenceTryLookup(referenceName, out reference) && reference != null;
        }

        /// <summary>
        /// Looks up a reference by its name, resolving symbolic references.
        /// </summary>
        /// <param name="referenceName"></param>
        /// <param name="maxDereference"></param>
        /// <returns></returns>
        internal GitReference? LookupResolved(string referenceName, int maxDereference = -1)
        {
            return parentRepository.ReferenceLookupResolved(referenceName, maxDereference);
        }

        public GitReference? LookupByDWIM(string shorthand)
        {
            return parentRepository.ReferenceLookupByDWIM(shorthand);
        }

        /// <summary>
        /// Attempt lookup by "Do what I mean"
        /// </summary>
        /// <param name="shorthand"></param>
        /// <param name="reference"></param>
        /// <returns></returns>
        public bool TryLookupByDwim(string shorthand, [NotNullWhen(true)] out GitReference? reference)
        {
            return parentRepository.TryReferenceLookupByDWIM(shorthand, out reference);
        }

        public bool Exists(string referenceName)
        {
            return parentRepository.ReferenceExists(referenceName);
        }

        internal void UpdateTerminal(
            string referenceName,
            in GitObjectID oid,
            GitSignature? signature,
            string logMessage)
        {
            parentRepository.ReferenceUpdateTerminal(referenceName, oid, signature, logMessage);
        }

        internal void UpdateForCommit(
            GitReference? reference,
            string referenceName,
            in GitObjectID id,
            string? operation)
        {
            parentRepository.ReferenceUpdateForCommit(reference, referenceName, in id, operation);
        }

        public void Remove(string referenceName)
        {
            parentRepository.ReferenceDelete(referenceName);
        }

        public bool TryNameToId(string referenceName, out GitObjectID id)
        {
            return parentRepository.ReferenceTryNameToID(referenceName, out id);
        }

        public GitObjectID NameToId(string referenceName)
        {
            return parentRepository.ReferenceNameToID(referenceName, true);
        }

        public IEnumerator<GitReference> GetEnumerator()
        {
            return parentRepository.ReferencesEnumerate(null).GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return this.GetEnumerator();
        }

        public IEnumerable<GitReference> EnumerateReferences()
        {
            return parentRepository.ReferencesEnumerate(null);
        }

        public IEnumerable<GitReference> EnumerateReferences(string? glob)
        {
            return parentRepository.ReferencesEnumerate(glob);
        }

        public IEnumerable<string> EnumerateReferenceNames()
        {
            return parentRepository.ReferencesEnumerateNames(null);
        }

        public IEnumerable<string> EnumerateReferenceNames(string? glob)
        {
            return parentRepository.ReferencesEnumerateNames(glob);
        }

        public bool HasLog(string referenceName)
        {
            return parentRepository.ReferenceHasLog(referenceName);
        }

        public void EnsureLog(string referenceName)
        {
            parentRepository.ReferenceEnsureLog(referenceName);
        }
    }

    public SubmoduleCollection Submodules => new(this);

    public readonly struct SubmoduleCollection(GitRepository parentRepository) : IEnumerable<GitSubmodule>
    {
        public IEnumerator<GitSubmodule> GetEnumerator()
        {
            throw new NotImplementedException();
        }

        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
    }

    public TagCollection Tags => new(this);

    [PublicAPI]
    public readonly struct TagCollection(GitRepository parentRepository) : IEnumerable<string>
    {
        public GitReference Create(
            string tagName,
            GitObject target,
            GitSignature tagger,
            string? message,
            bool allowReferenceOverwrite)
        {
            return parentRepository.TagCreate(tagName, target, tagger, message, allowReferenceOverwrite, true);
        }

        public GitReference CreateLightweight(
            string tagName,
            GitObject target,
            GitSignature tagger,
            bool allowReferenceOverwrite)
        {
            return parentRepository.TagCreate(tagName, target, tagger, null, allowReferenceOverwrite, false);
        }

        public void Delete(string tagName) => parentRepository.TagDelete(tagName);

        public IEnumerator<string> GetEnumerator() => parentRepository.EnumerateTags().GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
    }

    /// <summary>
    /// The linked worktrees of the repository: the ones of its parent repository when it's a worktree itself.
    /// </summary>
    public WorktreeCollection Worktrees => new(this);

    /// <summary>
    /// The linked worktrees of a repository (see <see cref="Worktrees"/>).
    /// </summary>
    [PublicAPI]
    public readonly struct WorktreeCollection(GitRepository parentRepository)
    {
        /// <summary>
        /// The names of the worktrees: the directories of <c>.git/worktrees/</c> that look like worktrees (with
        /// "commondir", "gitdir" and "HEAD" files). The main working directory isn't one.
        /// </summary>
        public IEnumerable<string> EnumerateNames()
        {
            return parentRepository.WorktreeEnumerateNames();
        }

        /// <summary>
        /// The worktree named <paramref name="name"/>.
        /// </summary>
        /// <returns><see langword="null"/> if there's no worktree with that name.</returns>
        /// <exception cref="ArgumentException"><paramref name="name"/> isn't a single valid path component.</exception>
        /// <exception cref="GitWorktreeException">The worktree's directory exists, but isn't a valid worktree.</exception>
        public GitWorktree? Lookup(string name)
        {
            return parentRepository.WorktreeLookup(name);
        }

        /// <summary>
        /// Creates the worktree <paramref name="name"/> with its working directory at <paramref name="path"/>, which
        /// must not exist, and checks out its branch there.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A failed add removes the directories it created, like git does: the worktree's git directory in ".git/worktrees/"
        /// and its working directory. The name can then be reused.
        /// </para>
        /// <para>
        /// The branch is created before anything else, and, like git, a failed add <b>keeps</b> a branch it created.
        /// Retrying with the same name and no <see cref="GitWorktreeAddOptions.Reference"/> then fails because that branch
        /// exists, unless <see cref="GitWorktreeAddOptions.CheckoutExisting"/> is set (or the branch is deleted first).
        /// </para>
        /// </remarks>
        /// <param name="name">The name of the worktree, a single path component (like git, which names it after the last
        /// component of the path).</param>
        /// <param name="path">The working directory to create.</param>
        /// <param name="options">What to check out and how, or <see langword="null"/> for the defaults: a new branch named
        /// <paramref name="name"/> at the commit of HEAD.</param>
        /// <exception cref="ArgumentException"><paramref name="name"/> isn't a single valid path component.</exception>
        /// <exception cref="GitWorktreeException">
        /// <see cref="GitWorktreeAddOptions.Reference"/> isn't a branch, the branch is checked out in another worktree,
        /// or HEAD has no commit to create the branch at.
        /// </exception>
        /// <exception cref="OperationCanceledException">The checkout notify callback canceled the checkout.</exception>
        public GitWorktree Add(string name, string path, GitWorktreeAddOptions? options = null)
        {
            return parentRepository.WorktreeAdd(name, path, options);
        }
    }

    public RemoteCollection Remotes => new(this);

    [PublicAPI]
    public readonly struct RemoteCollection(GitRepository parentRepository) : IEnumerable<GitRemote>
    {
        public IEnumerator<GitRemote> GetEnumerator()
        {
            return parentRepository.RemoteEnumerate().GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

        /// <summary>
        /// The names of all remotes, sorted.
        /// </summary>
        public IEnumerable<string> EnumerateNames()
        {
            return parentRepository.RemoteEnumerateNames();
        }

        /// <summary>
        /// Create a new remote for this repository
        /// </summary>
        /// <param name="remoteName"></param>
        /// <param name="url">A </param>
        /// <param name="fetchSpec"></param>
        /// <param name="flags"></param>
        /// <returns>The newly created remote object</returns>
        /// <exception cref="GitExistsException">Thrown when a remote of name <paramref name="remoteName"/> already exists</exception>
        /// <exception cref="ArgumentNullException">When <paramref name="url"/> is passed as null</exception>
        public GitRemote Create(string remoteName, string url, string? fetchSpec = null, GitRemoteCreateFlags flags = default)
        {
            return parentRepository.RemoteCreate(remoteName, url, fetchSpec, flags);
        }

        public GitRemote Lookup(string remoteName)
        {
            return parentRepository.RemoteLookup(remoteName);
        }

        public bool TryLookup(string remoteName, [NotNullWhen(true)] out GitRemote? remote)
        {
            return parentRepository.RemoteTryLookup(remoteName, out remote);
        }

        /// <summary>
        /// Renames a remote: moves its configuration, its remote-tracking references and the upstream settings
        /// of branches that track it.
        /// </summary>
        /// <returns>
        /// The fetch refspecs that are not in the default form ("+refs/heads/*:refs/remotes/&lt;name&gt;/*") and
        /// so were left unchanged; the caller may want to update them by hand.
        /// </returns>
        /// <exception cref="GitRemoteNotFoundException">No remote of name <paramref name="remoteName"/> exists.</exception>
        /// <exception cref="ArgumentException"><paramref name="newName"/> is not a valid remote name.</exception>
        /// <exception cref="GitExistsException">A remote of name <paramref name="newName"/> already exists.</exception>
        public IReadOnlyList<string> Rename(string remoteName, string newName)
        {
            return parentRepository.RemoteRename(remoteName, newName);
        }

        /// <summary>
        /// Deletes a remote: its configuration, its remote-tracking references and the upstream settings of
        /// branches that track it.
        /// </summary>
        /// <exception cref="GitRemoteNotFoundException">No remote of name <paramref name="remoteName"/> exists.</exception>
        public void Delete(string remoteName)
        {
            parentRepository.RemoteDelete(remoteName);
        }

        /// <summary>
        /// Appends a push refspec to the remote's configuration.
        /// </summary>
        public void AddPush(string remoteName, string refSpec)
        {
            parentRepository.RemoteAddSpec(remoteName, refSpec, false);
        }

        /// <summary>
        /// Sets whether tags are downloaded when fetching from the remote.
        /// </summary>
        public void SetAutoTag(string remoteName, GitRemoteAutoTagOption value)
        {
            parentRepository.RemoteSetAutoTag(remoteName, value);
        }

        /// <summary>
        /// Sets the remote's fetch URL in the configuration, or removes it when <paramref name="url"/> is null.
        /// </summary>
        public void SetUrl(string remoteName, string? url)
        {
            parentRepository.RemoteSetUrl(remoteName, url);
        }

        /// <summary>
        /// Sets the remote's push URL in the configuration, or removes it when <paramref name="url"/> is null.
        /// </summary>
        public void SetPushUrl(string remoteName, string? url)
        {
            parentRepository.RemoteSetPushUrl(remoteName, url);
        }

        /// <summary>
        /// Appends a fetch refspec to the remote's configuration.
        /// </summary>
        public void AddFetch(string remoteName, string refSpec)
        {
            parentRepository.RemoteAddSpec(remoteName, refSpec, true);
        }
    }

    public ReferenceLogCollection ReferenceLogs => new(this);

    public readonly struct ReferenceLogCollection(GitRepository parentRepository)
    {
        /// <summary>
        /// Reads the reflog of a reference; a reference without one gets an empty log.
        /// </summary>
        /// <remarks>
        /// The log is a snapshot: change it with <see cref="GitReferenceLog.Append"/> and
        /// <see cref="GitReferenceLog.Drop"/>, then persist it with <see cref="GitReferenceLog.Write"/>.
        /// </remarks>
        public GitReferenceLog Read(string referenceName)
        {
            return parentRepository.ReferenceDatabase.ReadReferenceLog(referenceName);
        }

        /// <summary>
        /// Moves the reflog of <paramref name="oldName"/> to <paramref name="newName"/>, replacing any reflog there.
        /// Does nothing when <paramref name="oldName"/> has no reflog. The reference itself isn't renamed.
        /// </summary>
        /// <exception cref="GitInvalidReferenceNameException"><paramref name="newName"/> isn't a valid reference name.</exception>
        public void Rename(string oldName, string newName)
        {
            parentRepository.ReferenceDatabase.RenameReferenceLog(oldName, newName);
        }

        /// <summary>
        /// Deletes the reflog of a reference, if it has one. The reference itself isn't deleted.
        /// </summary>
        public void Delete(string referenceName)
        {
            parentRepository.ReferenceDatabase.DeleteReferenceLog(referenceName);
        }
    }
}