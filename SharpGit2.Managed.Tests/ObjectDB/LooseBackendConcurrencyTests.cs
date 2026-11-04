using System.Collections.Concurrent;
using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// The loose backend is used from many threads, while objects and their fan-out directories come and go.
/// </summary>
public sealed class LooseBackendConcurrencyTests : IDisposable
{
    private readonly string objectsDirectory = Path.Combine(Path.GetTempPath(), $"{nameof(LooseBackendConcurrencyTests)}_{Guid.NewGuid():N}");
    private readonly IGitObjectDatabaseBackend backend;

    public LooseBackendConcurrencyTests()
    {
        Directory.CreateDirectory(this.objectsDirectory);

        this.backend = GitObjectDatabase.LooseBackend(
            this.objectsDirectory,
            new GitObjectDatabaseLooseBackendOptions { CompressionLevel = 1, ObjectIdType = GitObjectIDType.SHA1 });
    }

    public void Dispose()
    {
        this.backend.Dispose();

        foreach (string file in Directory.EnumerateFiles(this.objectsDirectory, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(this.objectsDirectory, true);
    }

    private static byte[] Content(int index) => Encoding.ASCII.GetBytes($"Loose object number {index}\n");

    private static string ObjectPath(string objectsDirectory, GitObjectID id)
    {
        string hex = id.ToString();

        return Path.Join(objectsDirectory, hex.AsSpan(..2), hex.AsSpan(2..));
    }

    [Fact(DisplayName = "Loose: Reads of objects that vanish along with their directories never throw")]
    public void ReadsRacingWithRemovals()
    {
        const int ObjectCount = 48;

        var ids = new GitObjectID[ObjectCount];
        var contents = new byte[ObjectCount][];

        for (int i = 0; i < ObjectCount; i++)
        {
            contents[i] = Content(i);
            ids[i] = GitObjectDatabase.Hash(contents[i], GitObjectType.Blob, GitObjectIDType.SHA1);
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var failures = new ConcurrentQueue<Exception>();

        // Keeps writing the objects, then removing them together with their directories, as a prune would
        var remover = Task.Run(() =>
        {
            try
            {
                while (!cts.IsCancellationRequested)
                {
                    for (int i = 0; i < ObjectCount; i++)
                    {
                        this.backend.Write(in ids[i], contents[i], GitObjectType.Blob);
                    }

                    for (int i = 0; i < ObjectCount; i++)
                    {
                        string path = ObjectPath(this.objectsDirectory, ids[i]);

                        try
                        {
                            File.Delete(path);
                            Directory.Delete(Path.GetDirectoryName(path)!);
                        }
                        catch (IOException)
                        {
                            // Other objects still in the directory, or a reader holds the file open (Windows)
                        }
                    }
                }
            }
            catch (Exception e)
            {
                failures.Enqueue(e);
            }
        });

        var readers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            try
            {
                while (!cts.IsCancellationRequested)
                {
                    for (int i = 0; i < ObjectCount; i++)
                    {
                        this.ReadEverything(in ids[i], contents[i]);
                    }
                }
            }
            catch (Exception e)
            {
                failures.Enqueue(e);
            }
        })).ToArray();

        Task.WaitAll([remover, .. readers], TimeSpan.FromSeconds(30));

        Assert.Empty(failures);
    }

    private void ReadEverything(in GitObjectID id, byte[] content)
    {
        this.backend.Exists(in id);
        this.backend.ExistsPrefix(in id, 8, out _);

        using (var destination = new ArrayPoolBufferWriter<byte>())
        {
            if (this.backend.TryRead(in id, destination, out var type))
            {
                Assert.Equal(GitObjectType.Blob, type);
                Assert.True(destination.WrittenSpan.SequenceEqual(content));
            }
        }

        using (var destination = new ArrayPoolBufferWriter<byte>())
        {
            if (this.backend.TryReadPrefix(in id, 8, out var found, destination, out _) == GitOdbPrefixResult.Found)
            {
                Assert.Equal(id, found);
            }
        }

        if (this.backend.TryReadHeader(in id, out long size, out _))
        {
            Assert.Equal(content.Length, size);
        }

        this.backend.TryReadHeaderPrefix(in id, 8, out _, out _, out _);

        if (this.backend.TryReadStream(in id, out _, out _, out var stream))
        {
            using (stream)
            {
                stream.CopyTo(Stream.Null);
            }
        }
    }

    [Fact(DisplayName = "Loose: Parallel writes of distinct and identical objects all land, without leftovers")]
    public void ParallelWrites()
    {
        const int Distinct = 64;
        const int Threads = 8;

        var contents = Enumerable.Range(0, Distinct).Select(Content).ToArray();
        var ids = contents.Select(content => GitObjectDatabase.Hash(content, GitObjectType.Blob, GitObjectIDType.SHA1)).ToArray();

        // Every thread writes every object, in a different order, so identical objects are committed at the same time
        Parallel.For(0, Threads, thread =>
        {
            for (int i = 0; i < Distinct; i++)
            {
                int index = (i + thread * 7) % Distinct;

                this.backend.Write(in ids[index], contents[index], GitObjectType.Blob);
            }
        });

        for (int i = 0; i < Distinct; i++)
        {
            using var destination = new ArrayPoolBufferWriter<byte>();

            Assert.True(this.backend.TryRead(in ids[i], destination, out _));
            Assert.True(destination.WrittenSpan.SequenceEqual(contents[i]));
        }

        // Nothing but the objects remains: temporary files are gone
        Assert.Empty(Directory.EnumerateFiles(this.objectsDirectory, "*", SearchOption.TopDirectoryOnly));
        Assert.Equal(Distinct, Directory.EnumerateFiles(this.objectsDirectory, "*", SearchOption.AllDirectories).Count());
    }
}
