namespace SharpGit2.Managed.Submodule;

/// <summary>
/// How a submodule is updated (the <c>submodule.&lt;name&gt;.update</c> setting).
/// </summary>
public enum GitSubmoduleUpdateType
{
    /// <summary>Not a value of the setting: only used to reset an override to the configured value.</summary>
    Default = 0,

    /// <summary>The commit recorded in the superproject is checked out in the submodule (detached HEAD).</summary>
    Checkout,

    /// <summary>The current branch of the submodule is rebased onto the commit recorded in the superproject.</summary>
    Rebase,

    /// <summary>The commit recorded in the superproject is merged into the current branch of the submodule.</summary>
    Merge,

    /// <summary>The submodule isn't updated.</summary>
    None
}

/// <summary>
/// Which changes of a submodule are ignored by status (the <c>submodule.&lt;name&gt;.ignore</c> setting).
/// </summary>
public enum GitSubmoduleIgnoreType
{
    /// <summary>Use the submodule's configured value.</summary>
    Unspecified = -1,

    /// <summary>Any change, including untracked files in the submodule, makes it modified.</summary>
    None = 1,

    /// <summary>Untracked files in the submodule don't make it modified.</summary>
    Untracked,

    /// <summary>Only a moved submodule HEAD makes it modified: its working directory isn't looked at.</summary>
    Dirty,

    /// <summary>The submodule is never modified.</summary>
    All
}

/// <summary>
/// Whether fetching recurses into a submodule (the <c>submodule.&lt;name&gt;.fetchRecurseSubmodules</c> setting).
/// </summary>
public enum GitSubmoduleRecurseType
{
    /// <summary>Never fetch the submodule.</summary>
    No = 0,
    /// <summary>Always fetch the submodule.</summary>
    Yes,
    /// <summary>Fetch the submodule when the superproject fetched commits that change it.</summary>
    OnDemand
}

/// <summary>
/// Where a submodule was found, and how it's modified.
/// </summary>
/// <remarks>
/// <para>
/// The <c>In*</c> flags say where the submodule was found: the superproject's HEAD tree, its index, its configuration
/// (<c>.gitmodules</c>) and its working directory (a <c>.git</c> in the submodule's directory).
/// </para>
/// <para>
/// The <c>Index*</c> flags compare the superproject's HEAD tree with its index, the <c>WorkDir*</c> flags its index
/// with the submodule's checked out commit. <see cref="WorkDirIndexModified"/> and <see cref="WorkDirWorkDirModified"/>
/// are only returned when ignoring <see cref="GitSubmoduleIgnoreType.None"/> or
/// <see cref="GitSubmoduleIgnoreType.Untracked"/>, <see cref="WorkDirUntracked"/> only for
/// <see cref="GitSubmoduleIgnoreType.None"/>.
/// </para>
/// </remarks>
[Flags]
public enum GitSubmoduleStatus : uint
{
    /// <summary>Nothing found, nothing modified.</summary>
    None = 0,

    /// <summary>The submodule is in the superproject's HEAD tree.</summary>
    InHead = 1u << 0,
    /// <summary>The submodule is in the superproject's index.</summary>
    InIndex = 1u << 1,
    /// <summary>The submodule is in the superproject's configuration (<c>.gitmodules</c>).</summary>
    InConfig = 1u << 2,
    /// <summary>The submodule's directory has a <c>.git</c>.</summary>
    InWorkDir = 1u << 3,

    /// <summary>In the index, not in HEAD.</summary>
    IndexAdded = 1u << 4,

    /// <summary>In HEAD, not in the index.</summary>
    IndexDeleted = 1u << 5,

    /// <summary>The commits in HEAD and the index differ.</summary>
    IndexModified = 1u << 6,

    /// <summary>The submodule's directory exists, but has no repository (it was never initialized).</summary>
    WorkDirUninitialized = 1u << 7,

    /// <summary>In the working directory, not in the index.</summary>
    WorkDirAdded = 1u << 8,

    /// <summary>In the index, not in the working directory.</summary>
    WorkDirDeleted = 1u << 9,

    /// <summary>The commit in the index differs from the one checked out in the submodule.</summary>
    WorkDirModified = 1u << 10,

    /// <summary>The submodule's own index has changes.</summary>
    WorkDirIndexModified = 1u << 11,

    /// <summary>The submodule's working directory has modified files.</summary>
    WorkDirWorkDirModified = 1u << 12,

    /// <summary>The submodule's working directory has untracked files.</summary>
    WorkDirUntracked = 1u << 13,

    /// <summary>The location flags.</summary>
    InFlags = InHead | InIndex | InConfig | InWorkDir,

    /// <summary>The index flags.</summary>
    IndexFlags = IndexAdded | IndexDeleted | IndexModified,

    /// <summary>The working directory flags.</summary>
    WorkDirFlags = WorkDirUninitialized | WorkDirAdded | WorkDirDeleted | WorkDirModified | WorkDirIndexModified
                   | WorkDirWorkDirModified | WorkDirUntracked
}

/// <summary>
/// The checks of <see cref="GitSubmoduleStatus"/>.
/// </summary>
public static class GitSubmoduleStatusExtensions
{
    extension(GitSubmoduleStatus status)
    {
        /// <summary>Nothing but location flags are set.</summary>
        public bool IsUnmodified => (status & ~GitSubmoduleStatus.InFlags) == 0;

        /// <summary>No index flags are set.</summary>
        public bool IsIndexUnmodified => (status & GitSubmoduleStatus.IndexFlags) == 0;

        /// <summary>
        /// No working directory flags are set, except <see cref="GitSubmoduleStatus.WorkDirUninitialized"/>.
        /// </summary>
        public bool IsWorkDirUnmodified
            => (status & (GitSubmoduleStatus.WorkDirFlags & ~GitSubmoduleStatus.WorkDirUninitialized)) == 0;

        /// <summary>
        /// The submodule's working directory has changes: its index, modified or untracked files.
        /// </summary>
        public bool IsWorkDirDirty
            => (status & (GitSubmoduleStatus.WorkDirIndexModified | GitSubmoduleStatus.WorkDirWorkDirModified
                          | GitSubmoduleStatus.WorkDirUntracked)) != 0;
    }
}

/// <summary>
/// A submodule of a repository: its configuration (from <c>.gitmodules</c>) and the commits recorded for it in the
/// superproject's HEAD and index, and checked out in its working directory.
/// </summary>
/// <remarks>
/// An instance is live data that isn't refreshed on its own: <see cref="Reload"/> reads it again, and
/// <see cref="GitRepository.SubmoduleCollection.GetStatus"/> refreshes the commits. Changing the configuration
/// through the repository doesn't change the instances that were already looked up.
/// </remarks>
public sealed class GitSubmodule
{
    // Internal flags, above the public GitSubmoduleStatus bits
    internal const uint WorkDirScanned = 1u << 20;
    internal const uint HeadIdValid = 1u << 21;
    internal const uint IndexIdValid = 1u << 22;
    internal const uint WorkDirIdValid = 1u << 23;
    internal const uint HeadNotSubmodule = 1u << 24;
    internal const uint IndexNotSubmodule = 1u << 25;
    internal const uint WorkDirNotSubmodule = 1u << 26;
    internal const uint IndexMultipleEntries = 1u << 27;

    // Clears the internal flags
    internal static uint ClearInternal(uint flags) => flags & ~(0xFFFFFFFFu << 20);

    internal string name;
    internal string path;
    internal string? url;
    internal string? branch;

    internal GitSubmoduleUpdateType update;
    internal GitSubmoduleUpdateType updateDefault;
    internal GitSubmoduleIgnoreType ignore;
    internal GitSubmoduleIgnoreType ignoreDefault;
    internal GitSubmoduleRecurseType fetchRecurse;
    internal GitSubmoduleRecurseType fetchRecurseDefault;

    internal uint flags;
    internal GitObjectID headId;
    internal GitObjectID indexId;
    internal GitObjectID workDirId;

    /// <summary>
    /// Creates a submodule with the given name and the default settings. Its path starts as its name.
    /// </summary>
    internal GitSubmodule(GitRepository repository, string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            throw new GitSubmoduleException("invalid submodule name");
        }

        this.Repository = repository;
        this.name = this.path = name;
        this.ignore = this.ignoreDefault = GitSubmoduleIgnoreType.None;
        this.update = this.updateDefault = GitSubmoduleUpdateType.Checkout;
        this.fetchRecurse = this.fetchRecurseDefault = GitSubmoduleRecurseType.No;
    }

    /// <summary>
    /// The repository that contains the submodule.
    /// </summary>
    public GitRepository Repository { get; }

    /// <summary>
    /// The name of the submodule.
    /// </summary>
    public string Name => this.name;

    /// <summary>
    /// The path of the submodule, relative to the working directory. Usually the same as the name.
    /// </summary>
    public string Path => this.path;

    /// <summary>
    /// The URL of the submodule as configured, which may be relative; see
    /// <see cref="GitRepository.SubmoduleCollection.ResolveUrl"/>.
    /// </summary>
    public string? Url => this.url;

    /// <summary>
    /// The branch of the submodule's remote to follow.
    /// </summary>
    public string? Branch => this.branch;

    /// <summary>
    /// Which changes are ignored by status; never <see cref="GitSubmoduleIgnoreType.Unspecified"/>.
    /// </summary>
    public GitSubmoduleIgnoreType Ignore
        => this.ignore < GitSubmoduleIgnoreType.None ? GitSubmoduleIgnoreType.None : this.ignore;

    /// <summary>
    /// How the submodule is updated; never <see cref="GitSubmoduleUpdateType.Default"/>.
    /// </summary>
    public GitSubmoduleUpdateType UpdateStrategy
        => this.update < GitSubmoduleUpdateType.Checkout ? GitSubmoduleUpdateType.Checkout : this.update;

    /// <summary>
    /// Whether fetching recurses into the submodule.
    /// </summary>
    public GitSubmoduleRecurseType FetchRecurseSubmodules => this.fetchRecurse;

    /// <summary>
    /// The commit recorded for the submodule in the superproject's HEAD tree, if any.
    /// </summary>
    public GitObjectID? HeadId => (this.flags & HeadIdValid) != 0 ? this.headId : null;

    /// <summary>
    /// The commit recorded for the submodule in the superproject's index, if any.
    /// </summary>
    public GitObjectID? IndexId => (this.flags & IndexIdValid) != 0 ? this.indexId : null;

    /// <summary>
    /// The commit checked out in the submodule's working directory, if it has a repository with a HEAD. The first read
    /// opens the submodule's repository.
    /// </summary>
    public GitObjectID? WorkDirId => GitSubmodules.WorkDirId(this);

    /// <summary>
    /// Where the submodule was found: the <c>In*</c> flags of <see cref="GitSubmoduleStatus"/>. Unlike the status, it
    /// doesn't look at the working directory or refresh anything.
    /// </summary>
    public GitSubmoduleStatus Location => GitSubmodules.Location(this);

    /// <summary>
    /// Opens the submodule's repository. This also refreshes <see cref="WorkDirId"/>.
    /// </summary>
    /// <returns>The repository, which the caller disposes.</returns>
    /// <exception cref="GitBareRepositoryException">The superproject is bare.</exception>
    /// <exception cref="GitException">The submodule has no repository (it isn't initialized, for example).</exception>
    public GitRepository Open() => GitSubmodules.Open(this, bare: false);

    /// <summary>
    /// Reads the submodule's configuration, and where it is, again.
    /// </summary>
    /// <remarks>
    /// A setting that was removed from the configuration keeps its loaded value.
    /// </remarks>
    /// <exception cref="GitSubmoduleInvalidConfigException">The name or the configured path isn't valid.</exception>
    public void Reload() => GitSubmodules.Reload(this);

    /// <summary>
    /// Adds the commit checked out in the submodule to the superproject's index, with the commit's time as the entry's
    /// times.
    /// </summary>
    /// <param name="writeIndex">Whether to write the index afterwards.</param>
    /// <exception cref="GitSubmoduleException">The submodule has no working directory, or no HEAD.</exception>
    public void AddToIndex(bool writeIndex) => GitSubmodules.AddToIndex(this, writeIndex);

    /// <summary>
    /// Copies the submodule's URL (resolved like <see cref="GitRepository.SubmoduleCollection.ResolveUrl"/>) and update
    /// strategy (unless it's the default) from <c>.gitmodules</c> to the repository's configuration, like
    /// <c>git submodule init</c>.
    /// </summary>
    /// <param name="overwrite">Whether to replace values that are already set.</param>
    /// <exception cref="GitSubmoduleException">The submodule has no URL, or it can't be resolved.</exception>
    public void Init(bool overwrite) => GitSubmodules.Init(this, overwrite);

    /// <summary>
    /// Copies the submodule's URL (resolved) to the repository's configuration, if it's set there, and to the remote of
    /// the submodule's repository, if it's checked out, like <c>git submodule sync</c>. The remote is the one of the
    /// upstream of the submodule's current branch, or "origin".
    /// </summary>
    /// <exception cref="GitSubmoduleException">The submodule has no URL, or it can't be resolved.</exception>
    public void Sync() => GitSubmodules.Sync(this);

    /// <summary>
    /// Makes the submodule's repository, with the URL from the repository's configuration (see <see cref="Init"/>) as
    /// its "origin". Nothing is fetched.
    /// </summary>
    /// <param name="useGitLink">
    /// Whether the repository goes in <c>.git/modules/&lt;path&gt;</c>, with a gitlink in the submodule's directory
    /// (like git), instead of in <c>&lt;path&gt;/.git</c>.
    /// </param>
    /// <returns>The new repository, which the caller disposes.</returns>
    /// <exception cref="GitConfigNotFoundException">The submodule wasn't initialized (no URL in the configuration).</exception>
    /// <exception cref="GitExistsException">The repository already exists.</exception>
    public GitRepository RepositoryInit(bool useGitLink) => GitSubmodules.RepositoryInit(this, useGitLink);

    /// <summary>
    /// Finishes adding a submodule (see <see cref="GitRepository.SubmoduleCollection.AddSetup"/>): adds
    /// <c>.gitmodules</c> and the submodule's commit to the index, and writes it.
    /// </summary>
    /// <exception cref="GitSubmoduleException">The submodule has no HEAD (nothing was cloned or fetched into it).</exception>
    public void AddFinalize() => GitSubmodules.AddFinalize(this);

    /// <summary>
    /// Clones the submodule's remote into the repository made by
    /// <see cref="GitRepository.SubmoduleCollection.AddSetup"/>, and checks it out. Then finish adding the submodule
    /// with <see cref="AddFinalize"/>.
    /// </summary>
    /// <param name="options">The checkout and fetch options; <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">Cancels the clone.</param>
    /// <returns>The submodule's repository, which the caller disposes.</returns>
    /// <remarks>
    /// A failed clone leaves the submodule's working directory as it was, including the checkout of a previous clone.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The submodule's repository isn't empty (it was cloned already).</exception>
    /// <exception cref="GitException">
    /// The submodule has no repository (see <see cref="GitRepository.SubmoduleCollection.AddSetup"/>).
    /// </exception>
    public Task<GitRepository> CloneAsync(GitSubmoduleUpdateOptions? options = null, CancellationToken cancellationToken = default)
        => GitSubmodules.CloneAsync(this, options, cancellationToken);

    /// <summary>
    /// Updates the submodule to the commit recorded in the superproject's index, like <c>git submodule update</c>: an
    /// uninitialized submodule is cloned (into <c>.git/modules/&lt;path&gt;</c>), an initialized one checked out, after
    /// fetching the commit if it's missing (see <see cref="GitSubmoduleUpdateOptions.AllowFetch"/>). Its HEAD is detached
    /// at the commit.
    /// </summary>
    /// <param name="init">Whether to initialize the submodule (see <see cref="Init"/>) if it isn't yet.</param>
    /// <param name="options">The checkout and fetch options; <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">Cancels the clone or the fetch.</param>
    /// <remarks>
    /// A submodule that is only in the configuration (not in HEAD, the index or the working directory) is skipped.
    /// </remarks>
    /// <exception cref="GitSubmoduleException">
    /// The submodule isn't initialized (and <paramref name="init"/> isn't set), or the index has no commit for it.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was canceled, or <see cref="Checkout.GitCheckoutOptions.Notify"/> canceled the checkout.
    /// </exception>
    public Task UpdateAsync(bool init, GitSubmoduleUpdateOptions? options = null, CancellationToken cancellationToken = default)
        => GitSubmodules.UpdateAsync(this, init, options, cancellationToken);

    /// <summary>Returns the name of the submodule.</summary>
    public override string ToString() => this.name;
}
