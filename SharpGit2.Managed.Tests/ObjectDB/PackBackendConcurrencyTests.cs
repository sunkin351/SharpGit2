using System.Buffers;
using System.Collections.Concurrent;

using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// The pack backend is read from many threads while its packs and multi-pack-index come and go.
/// </summary>
public sealed class PackBackendConcurrencyTests : SharpGit2RepositoryTestBase
{
    private sealed record Expected(GitObjectType Type, byte[] Data, bool Churned);

    private readonly string objectsDirectory;
    private readonly string packDirectory;
    private readonly string stashDirectory;
    private readonly string[] packNames;
    private readonly Dictionary<GitObjectID, Expected> expected = [];
    private readonly List<IGitObjectDatabaseBackend> backends = [];
    private string? churnedPack;

    public PackBackendConcurrencyTests()
    {
        this.objectsDirectory = Directory.CreateTempSubdirectory("SharpGit2-PackConcurrency-").FullName;
        this.packDirectory = Path.Combine(this.objectsDirectory, "pack");
        this.stashDirectory = Path.Combine(this.objectsDirectory, "stash");
        Directory.CreateDirectory(this.packDirectory);
        Directory.CreateDirectory(this.stashDirectory);

        foreach (string file in Directory.EnumerateFiles(Fixture("testrepo.git/objects/pack")))
        {
            File.Copy(file, Path.Combine(this.packDirectory, Path.GetFileName(file)));
        }

        this.packNames = Directory.EnumerateFiles(this.packDirectory, "*.idx")
            .Select(x => Path.GetFileNameWithoutExtension(x))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var backend in this.backends)
            {
                backend.Dispose();
            }

            try
            {
                Directory.Delete(this.objectsDirectory, true);
            }
            catch (DirectoryNotFoundException)
            {
            }
        }

        base.Dispose(disposing);
    }

    private IGitObjectDatabaseBackend OpenBackend()
    {
        var backend = GitObjectDatabase.PackBackend(this.objectsDirectory, new GitObjectDatabasePackBackendOptions(GitObjectIDType.SHA1));
        this.backends.Add(backend);
        return backend;
    }

    private HashSet<GitObjectID> ObjectsOf(string packName)
    {
        using var single = GitObjectDatabase.OnePackBackend(
            Path.Combine(this.packDirectory, packName + ".idx"),
            new GitObjectDatabasePackBackendOptions(GitObjectIDType.SHA1));

        return [.. single];
    }

    // Reads every object once, from the packs on their own, to know what the backend has to give.
    private void LoadExpected(string? churned)
    {
        this.churnedPack = churned;

        var onlyInChurned = churned == null ? [] : this.ObjectsOf(churned);
        if (churned != null)
        {
            foreach (string other in this.packNames.Where(x => x != churned))
            {
                onlyInChurned.ExceptWith(this.ObjectsOf(other));
            }
        }

        foreach (string packName in this.packNames)
        {
            using var single = GitObjectDatabase.OnePackBackend(
                Path.Combine(this.packDirectory, packName + ".idx"),
                new GitObjectDatabasePackBackendOptions(GitObjectIDType.SHA1));

            foreach (var id in single)
            {
                var writer = new ArrayBufferWriter<byte>();
                Assert.True(single.TryRead(in id, writer, out var type));
                this.expected[id] = new Expected(type, writer.WrittenSpan.ToArray(), onlyInChurned.Contains(id));
            }
        }

        Assert.Contains(this.expected.Values, x => x.Churned == (churned != null));
        Assert.Contains(this.expected.Values, x => !x.Churned);
    }

    // Reads an object in every way there is. Objects which may be missing for a while are allowed to be.
    private static void CheckObject(IGitObjectDatabaseBackend backend, GitObjectID id, Expected expected)
    {
        var writer = new ArrayBufferWriter<byte>();
        bool found = backend.TryRead(in id, writer, out var type);

        if (!found)
        {
            Assert.True(expected.Churned, $"{id} is missing");
            return;
        }

        Assert.Equal(expected.Type, type);
        Assert.True(expected.Data.AsSpan().SequenceEqual(writer.WrittenSpan), $"{id} has the wrong data");

        if (backend.TryReadHeader(in id, out long size, out var headerType))
        {
            Assert.Equal(expected.Data.Length, size);
            Assert.Equal(expected.Type, headerType);
        }
        else
        {
            Assert.True(expected.Churned, $"{id} has no header");
        }

        if (backend.TryReadStream(in id, out _, out long streamSize, out var stream))
        {
            using (stream)
            using (var copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                Assert.Equal(expected.Data.Length, streamSize);
                Assert.True(expected.Data.AsSpan().SequenceEqual(copy.ToArray()), $"{id} has the wrong streamed data");
            }
        }
        else
        {
            Assert.True(expected.Churned, $"{id} can't be streamed");
        }

        if (!backend.Exists(in id))
        {
            Assert.True(expected.Churned, $"{id} doesn't exist");
        }
    }

    /// <summary>Runs readers (and an enumerator) until the work is done. Returns what went wrong.</summary>
    private ConcurrentQueue<Exception> RunWithReaders(IGitObjectDatabaseBackend backend, Action work, Func<Exception, bool>? allowed = null)
    {
        var entries = this.expected.ToArray();
        var failures = new ConcurrentQueue<Exception>();
        using var stop = new CancellationTokenSource();
        int running = 0;

        void Guard(Action action)
        {
            try
            {
                action();
            }
            catch (Exception e) when (allowed?.Invoke(e) != true)
            {
                failures.Enqueue(e);
            }
            catch (Exception)
            {
            }
        }

        var readers = Enumerable.Range(0, 4).Select(worker => Task.Run(() =>
        {
            var random = new Random(worker);
            Interlocked.Increment(ref running);

            Guard(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    var (id, wanted) = entries[random.Next(entries.Length)];
                    CheckObject(backend, id, wanted);
                }
            });
        }, TestContext.Current.CancellationToken)).ToList();

        readers.Add(Task.Run(() =>
        {
            Interlocked.Increment(ref running);

            Guard(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    int count = 0;
                    foreach (var _ in backend)
                    {
                        ++count;
                    }

                    // Whatever is stable in the packs is always listed.
                    Assert.True(count >= entries.Count(x => !x.Value.Churned));
                }
            });
        }, TestContext.Current.CancellationToken));

        SpinWait.SpinUntil(() => Volatile.Read(ref running) == readers.Count, TimeSpan.FromSeconds(10));

        try
        {
            work();
        }
        finally
        {
            stop.Cancel();
            Task.WaitAll([.. readers], TestContext.Current.CancellationToken);
        }

        return failures;
    }

    // The index is what makes a pack visible, so it goes last when a pack appears and first when it goes (as git writes them).
    private void MovePack(string packName, string fromDirectory, string toDirectory, bool appearing)
    {
        string[] order = appearing ? [".pack", ".idx"] : [".idx", ".pack"];

        foreach (string extension in order)
        {
            File.Move(Path.Combine(fromDirectory, packName + extension), Path.Combine(toDirectory, packName + extension));
        }
    }

    [FactOnUnix(DisplayName = "Reads stay correct while a pack keeps disappearing and coming back")]
    public void ReadsWhilePackChurns()
    {
        // The multi-pack-index would make the packs it lists permanent.
        File.Delete(Path.Combine(this.packDirectory, "multi-pack-index"));

        string churned = this.packNames[0];
        this.LoadExpected(churned);

        var backend = this.OpenBackend();

        var failures = this.RunWithReaders(backend, () =>
        {
            for (int i = 0; i < 150; ++i)
            {
                this.MovePack(churned, this.packDirectory, this.stashDirectory, appearing: false);
                backend.Refresh();

                Thread.Yield();

                this.MovePack(churned, this.stashDirectory, this.packDirectory, appearing: true);
                backend.Refresh();
            }
        });

        Assert.Empty(failures);
    }

    [FactOnUnix(DisplayName = "Reads stay correct while the multi-pack-index is rewritten and removed")]
    public void ReadsWhileMultiPackIndexChurns()
    {
        string midxPath = Path.Combine(this.packDirectory, "multi-pack-index");
        File.Delete(midxPath);
        this.LoadExpected(null);

        var backend = this.OpenBackend();

        var failures = this.RunWithReaders(backend, () =>
        {
            for (int i = 0; i < 60; ++i)
            {
                backend.WriteMultiPackIndex();
                backend.Refresh();

                File.Delete(midxPath);
                backend.Refresh();
            }

            backend.WriteMultiPackIndex();
            backend.Refresh();
        });

        Assert.Empty(failures);
        Assert.True(File.Exists(midxPath));

        // And with the index in place at the end, everything is still found.
        foreach (var (id, wanted) in this.expected)
        {
            CheckObject(backend, id, wanted);
        }
    }

    [Fact(DisplayName = "Disposing the backend while it is read only fails readers with ObjectDisposedException")]
    public void DisposeWhileReading()
    {
        File.Delete(Path.Combine(this.packDirectory, "multi-pack-index"));
        this.LoadExpected(null);

        for (int round = 0; round < 10; ++round)
        {
            var backend = this.OpenBackend();

            var failures = this.RunWithReaders(
                backend,
                () =>
                {
                    Thread.Sleep(20);
                    backend.Dispose();
                },
                allowed: e => e is ObjectDisposedException);

            Assert.Empty(failures);
        }
    }

    [Fact(DisplayName = "A read racing Dispose either finds the object or throws ObjectDisposedException, never misses it")]
    public void ReadRacingDisposeNeverMisses()
    {
        // Dispose marks the backend disposed and then swaps in an empty set; a read that checked the mark just before, and
        // took the set just after, used to search the empty set and report the object missing. The window is a few
        // instructions wide, so this races many short-lived backends.
        string indexFile = Path.Combine(this.packDirectory, this.packNames[0] + ".idx");
        var id = this.ObjectsOf(this.packNames[0]).First();
        int misses = 0;

        for (int round = 0; round < 3000; ++round)
        {
            var backend = GitObjectDatabase.OnePackBackend(indexFile, new GitObjectDatabasePackBackendOptions(GitObjectIDType.SHA1));
            using var start = new Barrier(3);

            var readers = Enumerable.Range(0, 2).Select(worker => Task.Run(() =>
            {
                start.SignalAndWait(TestContext.Current.CancellationToken);

                try
                {
                    while (true)
                    {
                        if (!backend.TryRead(in id, new ArrayBufferWriter<byte>(), out _))
                        {
                            Interlocked.Increment(ref misses);
                            return;
                        }
                    }
                }
                catch (ObjectDisposedException)
                {
                }
            }, TestContext.Current.CancellationToken)).ToArray();

            start.SignalAndWait(TestContext.Current.CancellationToken);
            Thread.SpinWait(round % 64 * 10);
            backend.Dispose();

            Task.WaitAll(readers, TestContext.Current.CancellationToken);
        }

        Assert.Equal(0, misses);
    }

    [Fact(DisplayName = "Several threads refreshing at once end up with every pack once")]
    public void ConcurrentRefresh()
    {
        File.Delete(Path.Combine(this.packDirectory, "multi-pack-index"));
        this.LoadExpected(null);

        var backend = this.OpenBackend();

        Parallel.For(0, 200, _ => backend.Refresh());

        foreach (var (id, wanted) in this.expected)
        {
            CheckObject(backend, id, wanted);
        }

        // A pack listed twice would list its objects twice.
        Assert.Equal(this.expected.Count, backend.Count());
    }
}
