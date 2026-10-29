using System.Runtime.CompilerServices;

using SharpGit2.Managed.Cache;

namespace SharpGit2.Managed;

/// <summary>
/// Library wide options that affect all library usage.
/// </summary>
public static class GitOptions
{
    #region Test Infrastructure

    /// <summary>
    /// Allows individual tests (in the SharpGit2.Managed.Tests project)
    /// to override options for their specific thread of execution
    /// </summary>
    [ThreadStatic]
    private static IOverride? _testOverrides;

    /// <summary>
    /// Issue a thread local override of the global options, or remove in the case of null.
    /// </summary>
    /// <param name="options"></param>
    internal static void OverrideForThread(IOverride? options)
    {
        _testOverrides = options;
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
    }

    #endregion

    /*public static int MemoryWindowSize
    {
        get => _testOverrides?.MemoryWindowSize ?? field;
        set;
    } = nint.Size >= 8 ? 1 * 1024 * 1024 * 1024 : 32 * 1024 * 1024;

    public static long MemoryMappedLimit
    {
        get => _testOverrides?.MemoryMappedLimit ?? field;
        set;
    } = 1024 * 1024 * (nint.Size >= 8 ? 8192 : 256);

    public static long MemoryWindowFileLimit
    {
        get => _testOverrides?.MemoryWindowFileLimit ?? field;
        set;
    } = 0;*/

    public static void SetCacheObjectLimit(GitObjectType type, int size)
    {
        GitCache.SetMaxObjectSize(type, size);
    }

    public static string? UserAgent
    {
        get => _testOverrides?.UserAgent ?? field;
        set;
    }

    public static string? UserAgentProduct
    {
        get => _testOverrides?.UserAgentProduct ?? field;
        set;
    }

    public static bool StrictInputValidation
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => _testOverrides?.StrictInputValidation ?? field;
        set;
    }

    public static bool StrictSymbolicReferenceCreation
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => _testOverrides?.StrictSymbolicReferenceCreation ?? field;
        set;
    } = true;

    public static bool SmartOffsetDelta
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => _testOverrides?.SmartOffsetDelta ?? field;
        set;
    } = true;

    public static bool FSyncGitDir
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => _testOverrides?.FSyncGitDir ?? field;
        set;
    } = false;

    public static bool StrictHashVerification
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => _testOverrides?.StrictHashVerification ?? field;
        set;
    } = true;

    public static bool UnsavedIndexSafety
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => _testOverrides?.UnsavedIndexSafety ?? field;
        set;
    } = false;

    /// <summary>
    /// The max number of objects SharpGit2 will accept in an incoming Pack file.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">If set to anything above <see cref="Int32.MaxValue"/></exception>
    public static uint MaxPackObjects
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => _testOverrides?.MaxPackObjects ?? field;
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
        get => _testOverrides?.MaxPackObjectSize ?? field;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);

            field = value;
        }
    } = int.MaxValue;

    public static bool DisablePackKeepFileChecks
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => _testOverrides?.DisablePackKeepFileChecks ?? field;
        set;
    } = false;

    public static int PackedDatabasePriority
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => _testOverrides?.PackedDatabasePriority ?? field;
        set;
    } = 2;

    public static int LooseDatabasePriority
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => _testOverrides?.LooseDatabasePriority ?? field;
        set;
    } = 1;

    public static bool ValidateOwnership
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => _testOverrides?.ValidateOwnership ?? field;
        set;
    } = true;

    public static bool StrictGitDirectoryValidation
    {
        get => _testOverrides?.StrictGitDirectoryValidation ?? field;
        set;
    } = true;

    public static int RepositoryObjectCacheSize
    {
        get;
        private set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);

            field = value;
        }
    } = 1024;
}