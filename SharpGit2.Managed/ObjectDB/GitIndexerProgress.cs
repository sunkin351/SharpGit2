using JetBrains.Annotations;

namespace SharpGit2.Managed.ObjectDB;

/// <summary>
/// The progress of downloading and indexing a pack, updated as it goes.
/// </summary>
/// <remarks>
/// The counters are updated from the thread doing the work, and can be read from any thread.
/// </remarks>
[PublicAPI]
public class GitIndexerProgress
{
    /// <summary>The number of objects in the pack.</summary>
    public volatile uint TotalObjects;
    /// <summary>The number of objects indexed so far.</summary>
    public volatile uint IndexedObjects;
    /// <summary>The number of objects received so far.</summary>
    public volatile uint ReceivedObjects;
    /// <summary>The number of objects taken from the local object database to complete a thin pack.</summary>
    public volatile uint LocalObjects;
    /// <summary>The number of deltas in the pack.</summary>
    public volatile uint TotalDeltas;
    /// <summary>The number of deltas resolved so far.</summary>
    public volatile uint IndexedDeltas;

    private ulong receivedBytes;

    /// <summary>The number of bytes received so far.</summary>
    public ulong ReceivedBytes
    {
        get => Interlocked.Read(ref receivedBytes);
        set => Interlocked.Exchange(ref receivedBytes, value);
    }

    /// <summary>Adds to <see cref="ReceivedBytes"/>, atomically.</summary>
    /// <param name="byteCount">The number of bytes received.</param>
    /// <returns>The new total.</returns>
    public ulong AddReceivedBytes(ulong byteCount)
    {
        return Interlocked.Add(ref this.receivedBytes, byteCount);
    }

    /// <summary>Resets all the counters to zero.</summary>
    public void Clear()
    {
        this.TotalObjects = 0;
        this.IndexedObjects = 0;
        this.ReceivedObjects = 0;
        this.LocalObjects = 0;
        this.TotalDeltas = 0;
        this.IndexedDeltas = 0;
        this.ReceivedBytes = 0;
    }
}