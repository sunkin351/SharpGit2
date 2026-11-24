using System.Runtime.CompilerServices;

namespace SharpGit2.Managed;

/// <summary>
/// Library wide options that affect all library usage.
/// </summary>
public static class GitOptions
{
    #region Test Infrastructure

    /// <summary>
    /// Allows individual tests (in the SharpGit2.Managed.Tests project)
    /// to override options for their specific flow of execution
    /// </summary>
    /// <remarks>
    /// An <see cref="AsyncLocal{T}"/> rather than a thread static, so the override follows an async test across
    /// awaits and is never left behind on a thread pool thread that later runs another test.
    /// </remarks>
    private static readonly AsyncLocal<IOverride?> TestOverrides = new();

    /// <summary>
    /// Override the global options for the current flow of execution (including code it awaits or starts), or
    /// remove the override in the case of null.
    /// </summary>
    /// <param name="options"></param>
    internal static void OverrideForThread(IOverride? options)
    {
        TestOverrides.Value = options;
    }

    internal interface IOverride
    {
        //int? MemoryWindowSize => null;
        //long? MemoryMappedLimit => null;
        //long? MemoryWindowFileLimit => null;
        string? UserAgent => null;
        string? UserAgentProduct => null;
        bool? StrictInputValidation => null;
        bool? StrictSymbolicReferenceCreation => null;
        bool? SmartOffsetDelta => null;
        bool? FSyncGitDir => null;
        bool? StrictHashVerification => null;
        bool? UnsavedIndexSafety => null;
        uint? MaxPackObjects => null;
        int? MaxPackObjectSize => null;
        bool? DisablePackKeepFileChecks => null;
        int? PackedDatabasePriority => null;
        int? LooseDatabasePriority => null;
        bool? ValidateOwnership => null;
        bool? StrictGitDirectoryValidation => null;
        long? CacheObjectLimit(GitObjectType type) => null;
        int? RepositoryObjectCacheSize => null;
    }

    #endregion

    /*public static int MemoryWindowSize
    {
        get => TestOverrides.Value?.MemoryWindowSize ?? field;
        set;
    } = nint.Size >= 8 ? 1 * 1024 * 1024 * 1024 : 32 * 1024 * 1024;

    public static long MemoryMappedLimit
    {
        get => TestOverrides.Value?.MemoryMappedLimit ?? field;
        set;
    } = 1024 * 1024 * (nint.Size >= 8 ? 8192 : 256);

    public static long MemoryWindowFileLimit
    {
        get => TestOverrides.Value?.MemoryWindowFileLimit ?? field;
        set;
    } = 0;*/

    /// <summary>The comment part of the HTTP User-Agent header, after the product; <see langword="null"/> for <c>SharpGit2</c>.</summary>
    public static string? UserAgent
    {
        get => TestOverrides.Value?.UserAgent ?? field;
        set;
    }

    /// <summary>
    /// The product part of the HTTP User-Agent header; <see langword="null"/> for <c>git/2.0</c>, which some servers
    /// look for to enable the smart protocol.
    /// </summary>
    public static string? UserAgentProduct
    {
        get => TestOverrides.Value?.UserAgentProduct ?? field;
        set;
    }

    /// <summary>
    /// Whether objects given to create commits, trees and tags are checked to exist and have the right type. Enabled by
    /// default.
    /// </summary>
    public static bool StrictInputValidation
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.StrictInputValidation ?? field;
        set;
    } = true;

    /// <summary>Whether the target of a new symbolic reference must be a valid reference name. Enabled by default.</summary>
    public static bool StrictSymbolicReferenceCreation
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.StrictSymbolicReferenceCreation ?? field;
        set;
    } = true;

    public static bool SmartOffsetDelta
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.SmartOffsetDelta ?? field;
        set;
    } = true;

    /// <summary>
    /// Whether files written in the git directory (references, index, objects, ...) are flushed to disk before being
    /// committed. Disabled by default.
    /// </summary>
    public static bool FSyncGitDir
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.FSyncGitDir ?? field;
        set;
    } = false;

    /// <summary>Whether objects read from the object database are hashed again and checked against their id. Enabled by default.</summary>
    public static bool StrictHashVerification
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.StrictHashVerification ?? field;
        set;
    } = true;

    /// <summary>
    /// Whether operations that read the index file again (such as checkout) throw <see cref="GitIndexDirtyException"/>
    /// rather than drop changes made to the index in memory and not written. Disabled by default.
    /// </summary>
    public static bool UnsavedIndexSafety
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.UnsavedIndexSafety ?? field;
        set;
    } = false;

    /// <summary>
    /// The max number of objects SharpGit2 will accept in an incoming Pack file.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">If set to anything above <see cref="Int32.MaxValue"/></exception>
    public static uint MaxPackObjects
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.MaxPackObjects ?? field;
        set
        {
            if (value > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    $"Due to .NET ecosystem limitations, (specifically it using `int` for all BCL collection `.Count` properties,) we cannot support values above `int.MaxValue` ({int.MaxValue}) at this time.");
            }

            field = value;
        }
    } = int.MaxValue;

    /// <summary>
    /// The max size, in bytes, of an object that SharpGit2 will accept from a Pack file when applying deltas.
    /// This can be used to limit the maximum memory usage when reading packs, such as when fetching from a remote.
    /// The default, and the maximum, is <see cref="Int32.MaxValue"/> (2 GiB - 1).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">If set to a negative value.</exception>
    /// <remarks>
    /// Values above <see cref="Int32.MaxValue"/> cannot be supported, because .NET buffers are indexed by <see cref="Int32"/>.
    /// </remarks>
    public static int MaxPackObjectSize
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.MaxPackObjectSize ?? field;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);

            field = value;
        }
    } = int.MaxValue;

    /// <summary>
    /// Whether to skip checking for the ".keep" file of each pack, which marks packs that must not be repacked. Disabled
    /// by default.
    /// </summary>
    public static bool DisablePackKeepFileChecks
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.DisablePackKeepFileChecks ?? field;
        set;
    } = false;

    /// <summary>
    /// The priority of the pack file backend of an object database opened from disk (see
    /// </summary>
    /// <see cref="ObjectDB.GitObjectDatabase.AddBackend"/>); 2 by default, ahead of the loose objects.
    public static int PackedDatabasePriority
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.PackedDatabasePriority ?? field;
        set;
    } = 2;

    /// <summary>
    /// The priority of the loose object backend of an object database opened from disk (see
    /// </summary>
    /// <see cref="ObjectDB.GitObjectDatabase.AddBackend"/>); 1 by default.
    public static int LooseDatabasePriority
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.LooseDatabasePriority ?? field;
        set;
    } = 1;

    /// <summary>
    /// Whether opening a repository checks that the current user owns it, honoring <c>safe.directory</c>, like git does.
    /// Enabled by default.
    /// </summary>
    public static bool ValidateOwnership
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.ValidateOwnership ?? field;
        set;
    } = true;

    /// <summary>
    /// Whether the target of a symbolic loose reference read from disk must be a valid reference name; one that isn't is
    /// reported as corrupt. Enabled by default.
    /// </summary>
    public static bool StrictGitDirectoryValidation
    {
        get => TestOverrides.Value?.StrictGitDirectoryValidation ?? field;
        set;
    } = true;

    // Indexed by GitObjectType (Commit = 1, Tree = 2, Blob = 3, Tag = 4). Managed objects can be cached freely, as
    // the compacting GC doesn't let fragmentation eat memory, so blobs are cached too (a blob over 64 KiB only holds
    // its size; its contents are streamed).
    private static readonly long[] CacheObjectLimits = [0, 16384, 16384, 16384, 16384];

    /// <summary>
    /// The size limit for caching objects of <paramref name="type"/>: an object is kept in its repository's object
    /// cache only when its size (its length in the object database) is below the limit, so 0 never caches the type.
    /// </summary>
    /// <remarks>
    /// The defaults are 16 KiB for every type.
    /// A change applies to objects cached from then on; cached objects stay. Every type can be set to 0, and
    /// <see cref="RepositoryObjectCacheSize"/> 0 disables the cache entirely.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="type"/> isn't a commit, tree, blob or tag.</exception>
    public static long GetCacheObjectLimit(GitObjectType type)
    {
        int index = CacheObjectLimitIndex(type);

        return TestOverrides.Value?.CacheObjectLimit(type) ?? Volatile.Read(ref CacheObjectLimits[index]);
    }

    /// <inheritdoc cref="GetCacheObjectLimit(GitObjectType)"/>
    /// <param name="type">The object type.</param>
    /// <param name="limit">The size, in bytes, an object must be below to be cached; 0 never caches the type.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="type"/> isn't a commit, tree, blob or tag, or <paramref name="limit"/> is negative.
    /// </exception>
    public static void SetCacheObjectLimit(GitObjectType type, long limit)
    {
        int index = CacheObjectLimitIndex(type);

        ArgumentOutOfRangeException.ThrowIfNegative(limit);

        Volatile.Write(ref CacheObjectLimits[index], limit);
    }

    private static int CacheObjectLimitIndex(GitObjectType type)
    {
        if (type is not (GitObjectType.Commit or GitObjectType.Tree or GitObjectType.Blob or GitObjectType.Tag))
        {
            throw new ArgumentOutOfRangeException(nameof(type), type, "type out of range");
        }

        return (int)type;
    }

    /// <summary>
    /// The number of objects each repository's object cache holds (a least recently used cache of looked up objects);
    /// 0 disables the cache. A repository creates its cache, with the size set at the time, on its first object lookup.
    /// </summary>
    /// <remarks>
    /// The cache is bounded by its number of objects, not their total size. Which objects are cached at all is set per type by <see cref="SetCacheObjectLimit"/>.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative, 1 or 2 (the cache holds at least 3).</exception>
    public static int RepositoryObjectCacheSize
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.RepositoryObjectCacheSize ?? field;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);

            if (value is 1 or 2)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The object cache holds at least 3 objects (or 0 to disable it).");
            }

            field = value;
        }
    } = 512;
}
