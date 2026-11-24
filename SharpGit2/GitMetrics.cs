using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;

namespace SharpGit2.Managed;

internal static class GitMetrics
{
    private static readonly Meter _meter = new("SharpGit2");

    internal static readonly Counter<int> MakeDirectoryCalls = _meter.CreateCounter<int>(
        "sharpgit2.directory_creation_calls",
        null,
        "The number of directories SharpGit2 tried to create.");

    internal static readonly Counter<int> StatCalls = _meter.CreateCounter<int>(
        "sharpgit2.stat_calls",
        null,
        "The number of times SharpGit2 looked up a file's status (stat or lstat).");

    internal static readonly Counter<int> ChangeModeCalls = _meter.CreateCounter<int>(
        "sharpgit2.chmod_calls",
        null,
        "The number of times SharpGit2 changed a file's mode.");

    private static int PackFileMemoryMaps = 0;
    private static long PackFileMappedBytes = 0;

    internal static void AddMappedAllocation(long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);

        Interlocked.Increment(ref PackFileMemoryMaps);
        Interlocked.Add(ref PackFileMappedBytes, bytes);
    }

    internal static void RemoveMappedAllocation(long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);

        Interlocked.Decrement(ref PackFileMemoryMaps);
        Interlocked.Add(ref PackFileMappedBytes, -bytes);
    }

    [ModuleInitializer]
    internal static void Initialize()
    {
        _meter.CreateObservableUpDownCounter(
            "sharpgit2.objects.pack_backend.memory_maps",
            () => Volatile.Read(ref PackFileMemoryMaps),
            null,
            "The total number of mapped memory regions all object database pack backends are using.");

        _meter.CreateObservableUpDownCounter(
            "sharpgit2.objects.pack_backend.mapped_bytes",
            () => Volatile.Read(ref PackFileMappedBytes),
            "byte",
            "The total number of bytes currently mapped by all object database pack backends.");
    }
}