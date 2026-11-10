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

    public static string? UserAgent
    {
        get => TestOverrides.Value?.UserAgent ?? field;
        set;
    }

    public static string? UserAgentProduct
    {
        get => TestOverrides.Value?.UserAgentProduct ?? field;
        set;
    }

    public static bool StrictInputValidation
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.StrictInputValidation ?? field;
        set;
    } = true;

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

    public static bool FSyncGitDir
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.FSyncGitDir ?? field;
        set;
    } = false;

    public static bool StrictHashVerification
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.StrictHashVerification ?? field;
        set;
    } = true;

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

    public static bool DisablePackKeepFileChecks
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.DisablePackKeepFileChecks ?? field;
        set;
    } = false;

    public static int PackedDatabasePriority
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.PackedDatabasePriority ?? field;
        set;
    } = 2;

    public static int LooseDatabasePriority
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.LooseDatabasePriority ?? field;
        set;
    } = 1;

    public static bool ValidateOwnership
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => TestOverrides.Value?.ValidateOwnership ?? field;
        set;
    } = true;

    public static bool StrictGitDirectoryValidation
    {
        get => TestOverrides.Value?.StrictGitDirectoryValidation ?? field;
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