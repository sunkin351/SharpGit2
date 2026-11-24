using System.Buffers;
using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// The object database lets its backends be used from many threads at once, instead of taking turns.
/// </summary>
public sealed class ObjectDatabaseConcurrencyTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly string objectsDirectory = Directory.CreateTempSubdirectory("SharpGit2-OdbConcurrency-").FullName;
    private readonly List<string> extraDirectories = [];
    private readonly GitObjectDatabase odb = new(GitObjectIDType.SHA1);

    public void Dispose()
    {
        this.odb.Dispose();

        foreach (string directory in this.extraDirectories.Append(this.objectsDirectory))
        {
            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(directory, true);
        }
    }

    private IGitObjectDatabaseBackend NewLooseBackend(string directory)
    {
        return GitObjectDatabase.LooseBackend(
            directory,
            new GitObjectDatabaseLooseBackendOptions { CompressionLevel = 1, ObjectIdType = GitObjectIDType.SHA1 });
    }

    private static byte[] Content(int index) => Encoding.ASCII.GetBytes($"Object database object number {index}\n");

    [Fact(DisplayName = "Database: A read which is stuck in a backend doesn't hold up other threads")]
    public void ReadsAreNotSerialized()
    {
        var blocking = new BlockingBackend(this.NewLooseBackend(this.objectsDirectory));
        this.odb.AddBackend(blocking, 0);

        var slowId = this.odb.Write(Content(1), GitObjectType.Blob);
        var otherId = this.odb.Write(Content(2), GitObjectType.Blob);

        blocking.BlockedId = slowId;

        var stuck = Task.Run(() =>
        {
            using var destination = new ArrayPoolBufferWriter<byte>();

            return this.odb.TryRead(in slowId, destination, out _);
        }, TestContext.Current.CancellationToken);

        Assert.True(blocking.Entered.Wait(Timeout, TestContext.Current.CancellationToken), "The first read never reached the backend.");

        // All of these have to get through while the first read is still inside the backend
        var others = Task.Run(() =>
        {
            using var destination = new ArrayPoolBufferWriter<byte>();

            Assert.True(this.odb.TryRead(in otherId, destination, out _));
            Assert.True(this.odb.Exists(in otherId));
            Assert.True(this.odb.TryReadHeader(in otherId, out _, out _));
            Assert.NotNull(this.odb.Read(in otherId));

            this.odb.Write(Content(3), GitObjectType.Blob);

            this.odb.Refresh();
        }, TestContext.Current.CancellationToken);

        bool finished = others.Wait(Timeout, TestContext.Current.CancellationToken);

        blocking.Release.Set();

        Assert.True(finished, "Other lookups were held up by the one which is stuck in a backend.");
        Assert.True(stuck.Wait(Timeout, TestContext.Current.CancellationToken));
        Assert.True(stuck.Result);
    }

    [Fact(DisplayName = "Database: Lookups, writes, streams and refreshes from many threads agree")]
    public void MixedWorkload()
    {
        this.odb.AddBackend(this.NewLooseBackend(this.objectsDirectory), 0);

        const int Count = 200;
        const int Threads = 8;

        var contents = Enumerable.Range(0, Count).Select(Content).ToArray();
        var ids = contents.Select(content => GitObjectDatabase.Hash(content, GitObjectType.Blob, GitObjectIDType.SHA1)).ToArray();
        var failures = new ConcurrentQueue<Exception>();

        Parallel.For(0, Threads, new ParallelOptions { CancellationToken = TestContext.Current.CancellationToken }, thread =>
        {
            try
            {
                for (int i = 0; i < Count; i++)
                {
                    int index = (i + thread * 25) % Count;

                    // Some objects are written by several threads at the same time, some through streams
                    if ((index + thread) % 3 == 0)
                    {
                        using var stream = this.odb.OpenWriteStream(contents[index].Length, GitObjectType.Blob);
                        stream.Write(contents[index]);
                        Assert.Equal(ids[index], stream.FinalizeWrite());
                    }
                    else
                    {
                        Assert.Equal(ids[index], this.odb.Write(contents[index], GitObjectType.Blob));
                    }

                    using var destination = new ArrayPoolBufferWriter<byte>();

                    Assert.True(this.odb.TryRead(in ids[index], destination, out var type));
                    Assert.Equal(GitObjectType.Blob, type);
                    Assert.True(destination.WrittenSpan.SequenceEqual(contents[index]));

                    Assert.True(this.odb.Exists(in ids[index]));
                    Assert.Equal(GitOdbPrefixResult.Found, this.odb.ExistsPrefix(in ids[index], 10, out var found));
                    Assert.Equal(ids[index], found);

                    if (i % 20 == 0)
                    {
                        this.odb.Refresh();
                        _ = this.odb.Enumerate().Count();
                    }
                }
            }
            catch (Exception e)
            {
                failures.Enqueue(e);
            }
        });

        Assert.Empty(failures);
        Assert.Equal(Count, this.odb.Enumerate().Distinct().Count());
    }

    [Fact(DisplayName = "Database: Backends added while other threads look things up")]
    public void AddingBackendsWhileReading()
    {
        this.odb.AddBackend(this.NewLooseBackend(this.objectsDirectory), 0);

        var id = this.odb.Write(Content(1), GitObjectType.Blob);
        var failures = new ConcurrentQueue<Exception>();
        using var stop = new CancellationTokenSource();

        var readers = Enumerable.Range(0, 4).Select(reader => Task.Run(() =>
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    using var destination = new ArrayPoolBufferWriter<byte>();

                    Assert.True(this.odb.TryRead(in id, destination, out _));
                    Assert.True(this.odb.Exists(in id));
                    Assert.True(this.odb.BackendCount >= 1);
                }
            }
            catch (Exception e)
            {
                failures.Enqueue(e);
            }
        }, TestContext.Current.CancellationToken)).ToArray();

        const int Added = 40;

        for (int i = 0; i < Added; i++)
        {
            string directory = Directory.CreateTempSubdirectory("SharpGit2-OdbConcurrency-").FullName;
            this.extraDirectories.Add(directory);

            // Alternating priorities, so they land before, between and after the others
            this.odb.AddBackend(this.NewLooseBackend(directory), i % 2 == 0 ? -i : i);
        }

        stop.Cancel();
        Assert.True(Task.WaitAll(readers, Timeout));

        Assert.Empty(failures);
        Assert.Equal(Added + 1, this.odb.BackendCount);
    }

    [Fact(DisplayName = "Database: Backends added from many threads at once all end up in priority order")]
    public void AddingBackendsFromManyThreads()
    {
        const int Threads = 8;
        const int PerThread = 10;

        var priorities = new ConcurrentDictionary<IGitObjectDatabaseBackend, int>();
        var directories = Enumerable.Range(0, Threads * PerThread)
            .Select(_ => Directory.CreateTempSubdirectory("SharpGit2-OdbConcurrency-").FullName)
            .ToArray();

        this.extraDirectories.AddRange(directories);

        Parallel.For(0, Threads, new ParallelOptions { CancellationToken = TestContext.Current.CancellationToken }, thread =>
        {
            for (int i = 0; i < PerThread; i++)
            {
                var backend = this.NewLooseBackend(directories[thread * PerThread + i]);
                int priority = (thread * 7 + i * 3) % 5; // Plenty of equal ones

                priorities[backend] = priority;
                this.odb.AddBackend(backend, priority);
            }
        });

        Assert.Equal(Threads * PerThread, this.odb.BackendCount);

        var inOrder = Enumerable.Range(0, this.odb.BackendCount).Select(i => this.odb[i]).ToArray();

        Assert.Equal(inOrder.Length, inOrder.Distinct().Count()); // None were lost or doubled
        Assert.Equal(inOrder.Select(backend => priorities[backend]).OrderByDescending(priority => priority), inOrder.Select(backend => priorities[backend]));
    }

    /// <summary>
    /// Wraps a backend, and stops reads of one object inside of it until released.
    /// </summary>
    private sealed class BlockingBackend(IGitObjectDatabaseBackend inner) : IGitObjectDatabaseBackend
    {
        public GitObjectID BlockedId { get; set; }
        public ManualResetEventSlim Entered { get; } = new();
        public ManualResetEventSlim Release { get; } = new();

        public GitObjectDatabase Database { get; set; } = null!;

        public GitOdbBackendSupportedOperations SupportedOperations => inner.SupportedOperations;

        public bool TryRead(in GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type)
        {
            if (!this.BlockedId.IsZero && GitObjectID.Equals(in id, this.BlockedId))
            {
                this.Entered.Set();
                this.Release.Wait(Timeout);
            }

            return inner.TryRead(in id, destination, out type);
        }

        public GitOdbPrefixResult TryReadPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId, IBufferWriter<byte> destination, out GitObjectType type)
            => inner.TryReadPrefix(in prefixId, prefixLength, out foundId, destination, out type);

        public bool TryReadHeader(in GitObjectID id, out long size, out GitObjectType type) => inner.TryReadHeader(in id, out size, out type);

        public GitOdbPrefixResult TryReadHeaderPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId, out long size, out GitObjectType type)
            => inner.TryReadHeaderPrefix(in prefixId, prefixLength, out foundId, out size, out type);

        public bool TryReadStream(in GitObjectID id, out GitObjectType type, out long size, [NotNullWhen(true)] out Stream? stream) => inner.TryReadStream(in id, out type, out size, out stream);

        public void Write(in GitObjectID id, ReadOnlySpan<byte> objectData, GitObjectType type) => inner.Write(in id, objectData, type);

        public GitOdbStream WriteStream(long sizeHint, GitObjectType type) => inner.WriteStream(sizeHint, type);

        public bool Exists(in GitObjectID id) => inner.Exists(in id);

        public GitOdbPrefixResult ExistsPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId) => inner.ExistsPrefix(in prefixId, prefixLength, out foundId);

        public void Refresh() => inner.Refresh();

        public IGitObjectDatabaseWritePack WritePack(GitObjectDatabase objectDatabase, GitIndexerProgressCallback? progressCallback) => throw new NotSupportedException();

        public void WriteMultiPackIndex() => throw new NotSupportedException();

        public bool Freshen(in GitObjectID id) => inner.Freshen(in id);

        public IEnumerator<GitObjectID> GetEnumerator() => inner.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

        public void Dispose() => inner.Dispose();
    }
}
