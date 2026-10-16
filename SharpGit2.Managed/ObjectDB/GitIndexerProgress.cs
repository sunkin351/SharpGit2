using JetBrains.Annotations;

namespace SharpGit2.Managed.ObjectDB;

[PublicAPI]
public class GitIndexerProgress
{
    public volatile uint TotalObjects;
    public volatile uint IndexedObjects;
    public volatile uint ReceivedObjects;
    public volatile uint LocalObjects;
    public volatile uint TotalDeltas;
    public volatile uint IndexedDeltas;

    private ulong receivedBytes;

    public ulong ReceivedBytes
    {
        get => Interlocked.Read(ref receivedBytes);
        set => Interlocked.Exchange(ref receivedBytes, value);
    }

    public ulong AddReceivedBytes(ulong byteCount)
    {
        return Interlocked.Add(ref this.receivedBytes, byteCount);
    }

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