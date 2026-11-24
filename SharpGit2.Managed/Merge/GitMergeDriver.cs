using System.Diagnostics.CodeAnalysis;

using JetBrains.Annotations;

using SharpGit2.Managed.Index;

namespace SharpGit2.Managed.Merge;

/// <summary>
/// The files a merge driver merges: the sides of a path that changed on both sides of a merge.
/// </summary>
[PublicAPI]
public sealed class GitMergeDriverSource
{
    internal GitMergeDriverSource(
        GitRepository repository,
        string? defaultDriver,
        GitMergeFileOptions fileOptions,
        GitIndexEntry? ancestor,
        GitIndexEntry? ours,
        GitIndexEntry? theirs)
    {
        this.Repository = repository;
        this.DefaultDriver = defaultDriver;
        this.FileOptions = fileOptions;
        this.Ancestor = ancestor;
        this.Ours = ours;
        this.Theirs = theirs;
    }

    /// <summary>The repository of the merge.</summary>
    public GitRepository Repository { get; }

    internal string? DefaultDriver { get; }

    /// <summary>
    /// The file merge options of the merge; don't change them.
    /// </summary>
    public GitMergeFileOptions FileOptions { get; }

    /// <summary>The common ancestor, or <see langword="null"/> when there is none.</summary>
    public GitIndexEntry? Ancestor { get; }

    /// <summary>Our side, or <see langword="null"/> when it doesn't exist.</summary>
    public GitIndexEntry? Ours { get; }

    /// <summary>Their side, or <see langword="null"/> when it doesn't exist.</summary>
    public GitIndexEntry? Theirs { get; }
}

/// <summary>
/// What a merge driver did with a file: merged it, left it conflicted, or deferred to the <c>text</c> driver.
/// </summary>
[PublicAPI]
public sealed class GitMergeDriverResult
{
    private GitMergeDriverResult(GitMergeDriverStatus status, string? path, GitFileMode mode, ReadOnlyMemory<byte> content)
    {
        this.Status = status;
        this.Path = path;
        this.Mode = mode;
        this.Content = content;
    }

    /// <summary>The file stays conflicted.</summary>
    public static GitMergeDriverResult Conflict { get; } = new(GitMergeDriverStatus.Conflict, null, 0, default);

    /// <summary>The <c>text</c> driver merges the file instead.</summary>
    public static GitMergeDriverResult Passthrough { get; } = new(GitMergeDriverStatus.Passthrough, null, 0, default);

    /// <summary>
    /// The file was merged: the result goes in the index at <paramref name="path"/>, with <paramref name="mode"/>.
    /// </summary>
    public static GitMergeDriverResult Merged(string path, GitFileMode mode, ReadOnlyMemory<byte> content)
    {
        ArgumentNullException.ThrowIfNull(path);

        return new GitMergeDriverResult(GitMergeDriverStatus.Merged, path, mode, content);
    }

    /// <summary>Whether the driver merged the file, left a conflict, or deferred to the text driver.</summary>
    public GitMergeDriverStatus Status { get; }

    /// <summary>The path of the merged file (only when <see cref="Status"/> is <see cref="GitMergeDriverStatus.Merged"/>).</summary>
    public string? Path { get; }

    /// <summary>The mode of the merged file (only when <see cref="Status"/> is <see cref="GitMergeDriverStatus.Merged"/>).</summary>
    public GitFileMode Mode { get; }

    /// <summary>The contents of the merged file (only when <see cref="Status"/> is <see cref="GitMergeDriverStatus.Merged"/>).</summary>
    public ReadOnlyMemory<byte> Content { get; }
}

/// <summary>
/// The outcome of <see cref="GitMergeDriver.Apply"/>.
/// </summary>
[PublicAPI]
public enum GitMergeDriverStatus
{
    /// <summary>The file was merged.</summary>
    Merged,

    /// <summary>The file stays conflicted.</summary>
    Conflict,

    /// <summary>The <c>text</c> driver merges the file instead.</summary>
    Passthrough
}

/// <summary>
/// A merge driver: merges the contents of files that changed on both sides of a merge. A driver is chosen by the
/// <c>merge</c> attribute of the file, and registered with <see cref="GitMergeDriverRegistry"/>.
/// </summary>
[PublicAPI]
public abstract class GitMergeDriver
{
    /// <summary>
    /// Called when the driver is first used for any file (<c>initialize</c>).
    /// </summary>
    protected internal virtual void Initialize()
    {
    }

    /// <summary>
    /// Called when the driver is unregistered, if it was initialized (<c>shutdown</c>).
    /// </summary>
    protected internal virtual void Shutdown()
    {
    }

    /// <summary>
    /// Merges the contents of a conflict (<c>apply</c>). Throwing aborts the merge.
    /// </summary>
    /// <param name="driverName">The name the driver was chosen by (the <c>merge</c> attribute, or the default
    /// driver); for a wildcard (<c>*</c>) driver, the name that wasn't registered.</param>
    /// <param name="source">The sides of the file.</param>
    public abstract GitMergeDriverResult Apply(string driverName, GitMergeDriverSource source);
}

/// <summary>
/// The <c>text</c> and <c>union</c> drivers: a three-way merge of the file.
/// </summary>
internal sealed class GitBuiltinMergeDriver(GitMergeFileFavor favor) : GitMergeDriver
{
    public override GitMergeDriverResult Apply(string driverName, GitMergeDriverSource source)
    {
        var fileOptions = source.FileOptions.Clone();

        if (favor != GitMergeFileFavor.Normal)
        {
            fileOptions.Favor = favor;
        }

        var result = GitMergeFile.FromIndex(source.Repository, source.Ancestor, source.Ours, source.Theirs, fileOptions);

        if (!result.Automergeable && (fileOptions.Flags & GitMergeFileFlags.AcceptConflicts) == 0)
        {
            return GitMergeDriverResult.Conflict;
        }

        string? path = GitMergeFile.BestPath(source.Ancestor?.Path, source.Ours?.Path, source.Theirs?.Path);

        uint mode = GitMergeFile.BestMode(source.Ancestor?.Mode ?? 0, source.Ours?.Mode ?? 0, source.Theirs?.Mode ?? 0);

        // There is always a best path here: a conflict without one is never merged by content.
        return GitMergeDriverResult.Merged(path!, (GitFileMode)mode, result.Content);
    }
}

/// <summary>
/// The <c>binary</c> driver: unmergeable files, always a conflict.
/// </summary>
internal sealed class GitBinaryMergeDriver : GitMergeDriver
{
    public override GitMergeDriverResult Apply(string driverName, GitMergeDriverSource source) => GitMergeDriverResult.Conflict;
}

/// <summary>
/// The merge drivers, by name. The <see cref="Text"/>, <see cref="Union"/> and <see cref="Binary"/> drivers are
/// registered from the start; a driver registered as <c>*</c> is used for names without a driver.
/// </summary>
[PublicAPI]
public static class GitMergeDriverRegistry
{
    /// <summary>The three-way merge driver (<c>text</c>).</summary>
    public const string Text = "text";

    /// <summary>The driver that always leaves a conflict (<c>binary</c>).</summary>
    public const string Binary = "binary";

    /// <summary>The driver that keeps the lines of both sides (<c>union</c>).</summary>
    public const string Union = "union";

    internal static readonly GitMergeDriver TextDriver = new GitBuiltinMergeDriver(GitMergeFileFavor.Normal);
    internal static readonly GitMergeDriver UnionDriver = new GitBuiltinMergeDriver(GitMergeFileFavor.Union);
    internal static readonly GitMergeDriver BinaryDriver = new GitBinaryMergeDriver();

    // A registry entry: a name and its driver.
    private sealed class Entry(string name, GitMergeDriver driver)
    {
        public readonly string Name = name;
        public readonly GitMergeDriver Driver = driver;
        public bool Initialized;
    }

    private static readonly ReaderWriterLockSlim RegistryLock = new();

    // Sorted by name, with ordinal comparison.
    private static readonly List<Entry> Drivers = [];

    static GitMergeDriverRegistry()
    {
        // Registers the built-in drivers.
        Insert(Text, TextDriver);
        Insert(Union, UnionDriver);
        Insert(Binary, BinaryDriver);
    }

    private static int Find(string name)
    {
        int low = 0, high = Drivers.Count - 1;

        while (low <= high)
        {
            int middle = low + ((high - low) >> 1);
            int comparison = string.CompareOrdinal(name, Drivers[middle].Name);

            if (comparison == 0)
            {
                return middle;
            }

            if (comparison < 0)
            {
                high = middle - 1;
            }
            else
            {
                low = middle + 1;
            }
        }

        return ~low;
    }

    // Adds a driver to the sorted list.
    private static void Insert(string name, GitMergeDriver driver)
    {
        int position = Find(name);

        Drivers.Insert(position < 0 ? ~position : position, new Entry(name, driver));
    }

    /// <summary>
    /// Registers <paramref name="driver"/> as <paramref name="name"/>, to be used for files whose <c>merge</c>
    /// attribute is that name.
    /// </summary>
    /// <exception cref="InvalidOperationException">A driver is already registered with that name.</exception>
    public static void Register(string name, GitMergeDriver driver)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(driver);

        RegistryLock.EnterWriteLock();

        try
        {
            if (Find(name) >= 0)
            {
                throw new InvalidOperationException($"attempt to reregister existing driver '{name}'");
            }

            Insert(name, driver);
        }
        finally
        {
            RegistryLock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Removes the driver registered as <paramref name="name"/>, and shuts it down if it was used.
    /// </summary>
    /// <exception cref="KeyNotFoundException">No driver is registered with that name.</exception>
    public static void Unregister(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        Entry entry;

        RegistryLock.EnterWriteLock();

        try
        {
            int position = Find(name);

            if (position < 0)
            {
                throw new KeyNotFoundException($"cannot find merge driver '{name}' to unregister");
            }

            entry = Drivers[position];
            Drivers.RemoveAt(position);

            if (entry.Initialized)
            {
                entry.Driver.Shutdown();
                entry.Initialized = false;
            }
        }
        finally
        {
            RegistryLock.ExitWriteLock();
        }
    }

    /// <summary>
    /// The driver registered as <paramref name="name"/>, initialized on its first lookup.
    /// </summary>
    /// <returns><see langword="false"/> when no driver has that name.</returns>
    public static bool TryLookup(string name, [NotNullWhen(true)] out GitMergeDriver? driver)
    {
        ArgumentNullException.ThrowIfNull(name);

        Entry? entry;

        RegistryLock.EnterReadLock();

        try
        {
            int position = Find(name);
            entry = position >= 0 ? Drivers[position] : null;
        }
        finally
        {
            RegistryLock.ExitReadLock();
        }

        if (entry == null)
        {
            driver = null;
            return false;
        }

        if (!entry.Initialized)
        {
            entry.Driver.Initialize();
            entry.Initialized = true;
        }

        driver = entry.Driver;
        return true;
    }

    /// <summary>
    /// Looks up a driver by a name that merge chose itself (not from the configuration): the built-in <c>text</c> and
    /// <c>binary</c> drivers, without looking in the registry.
    /// </summary>
    private static GitMergeDriver? LookupInternal(string name, bool builtinName)
    {
        if (builtinName)
        {
            if (ReferenceEquals(name, Text))
            {
                return TextDriver;
            }

            if (ReferenceEquals(name, Binary))
            {
                return BinaryDriver;
            }
        }

        return TryLookup(name, out var driver) ? driver : null;
    }

    /// <summary>
    /// The driver name from the <c>merge</c> attribute of <paramref name="path"/>.
    /// </summary>
    /// <param name="builtinName">The name is one merge chose itself (set: <c>text</c>, unset: <c>binary</c>, or
    /// unspecified without a default driver: <c>text</c>).</param>
    /// <param name="repository">The repository whose attributes are read.</param>
    /// <param name="path">The path of the file.</param>
    /// <param name="defaultDriver">The default driver (<c>merge.default</c>), or <see langword="null"/>.</param>
    private static string NameForPath(GitRepository repository, string? path, string? defaultDriver, out bool builtinName)
    {
        // There is always a path here, so the attribute lookup never gets null.
        var value = repository.GetAttribute(path!, "merge");

        builtinName = false;

        // Set: the built-in three-way merge (text) driver.
        if (value.IsTrue)
        {
            builtinName = true;
            return Text;
        }

        // unset: do not merge ("binary")
        if (value.IsFalse)
        {
            builtinName = true;
            return Binary;
        }

        if (value.IsUnspecified && defaultDriver != null)
        {
            return defaultDriver;
        }

        if (value.IsUnspecified)
        {
            builtinName = true;
            return Text;
        }

        return value.String!;
    }

    /// <summary>
    /// The driver for the file of <paramref name="source"/>, by the name it's chosen by, or the wildcard driver;
    /// <see langword="null"/> when there's neither.
    /// </summary>
    internal static GitMergeDriver? ForSource(GitMergeDriverSource source, out string name)
    {
        string? path = GitMergeFile.BestPath(source.Ancestor?.Path, source.Ours?.Path, source.Theirs?.Path);

        name = NameForPath(source.Repository, path, source.DefaultDriver, out bool builtinName);

        // Looks up the driver by name, falling back to the wildcard driver (*).
        return LookupInternal(name, builtinName) ?? LookupInternal("*", false);
    }
}
