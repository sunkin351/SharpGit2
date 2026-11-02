using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.ObjectDB.Backends.Pack;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Looking objects up in a pack and reading them must work from many threads at once, and a pack which is freed
/// while it is read from must fail in an orderly way.
/// </summary>
public sealed class PackFileConcurrencyTests : SharpGit2BasicTests
{
    private static readonly string[] PackNames =
        Directory.EnumerateFiles(Fixture("testrepo.git/objects/pack"), "*.idx").Order(StringComparer.Ordinal).ToArray();

    private static GitPackFile OpenPack(string indexPath)
    {
        // Not taken from the shared pack cache, so freeing it can't affect other tests.
        return new GitPackFile(indexPath, GitObjectIDType.SHA1);
    }

    [Fact(DisplayName = "Lookups and reads from many threads give the same results as from one")]
    public void ConcurrentReadsMatchSequentialReads()
    {
        foreach (string indexPath in PackNames)
        {
            var pack = OpenPack(indexPath);

            try
            {
                var entries = pack.EnumerateEntryOffsets().ToArray();
                Assert.NotEmpty(entries);

                var expected = new Dictionary<GitObjectID, byte[]>();
                foreach (var (offset, id) in entries)
                {
                    var writer = new ArrayBufferWriter<byte>();
                    pack.Unpack(offset, writer);
                    expected[id] = writer.WrittenSpan.ToArray();
                }

                var failures = new ConcurrentQueue<string>();

                Parallel.For(0, 8 * entries.Length, i =>
                {
                    var (offset, id) = entries[i % entries.Length];

                    var result = pack.FindEntry(in id, (ushort)GitObjectIDType.SHA1.HexSize, out var entry);

                    if (result != GitOdbPrefixResult.Found || entry.Offset != offset)
                    {
                        failures.Enqueue($"Lookup of {id} gave {result} at {entry.Offset}, expected {offset}");
                        return;
                    }

                    var writer = new ArrayBufferWriter<byte>();
                    pack.Unpack(entry.Offset, writer);

                    if (!writer.WrittenSpan.SequenceEqual(expected[id]))
                    {
                        failures.Enqueue($"Unpacking {id} gave different data");
                    }
                });

                Assert.Empty(failures);
            }
            finally
            {
                pack.Free(false);
            }
        }
    }

    [Fact(DisplayName = "Many threads can open a pack for the first time at once")]
    public void ConcurrentFirstOpen()
    {
        for (int round = 0; round < 20; ++round)
        {
            var pack = OpenPack(PackNames[0]);

            try
            {
                var counts = new ConcurrentBag<int>();

                Parallel.For(0, 16, _ =>
                {
                    counts.Add(pack.EnumerateEntryOffsets().Count());
                });

                Assert.Single(counts.Distinct());
                Assert.True(counts.First() > 0);
            }
            finally
            {
                pack.Free(false);
            }
        }
    }

    [Fact(DisplayName = "A pack which is freed while it is read from only fails with ObjectDisposedException")]
    [SuppressMessage("ReSharper", "AccessToDisposedClosure")]
    public async Task FreeWhileReading()
    {
        var cancelToken = TestContext.Current.CancellationToken;

        for (int round = 0; round < 20; ++round)
        {
            cancelToken.ThrowIfCancellationRequested();

            using var started = new CountdownEvent(4);

            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var threadPoolRegister = ThreadPool.RegisterWaitForSingleObject(
                started.WaitHandle,
                static (state, _) =>
                {
                    ((TaskCompletionSource)state!).TrySetResult();
                },
                tcs,
                Timeout.Infinite,
                executeOnlyOnce: true);

            GitPackFile? pack = null;
            try
            {
                var unexpected = new ConcurrentQueue<Exception>();

                pack = OpenPack(PackNames[0]);

                var entries = pack.EnumerateEntryOffsets().ToArray();

                var readers = Enumerable.Range(0, 4).Select(worker => Task.Run(() =>
                {
                    started.Signal();

                    try
                    {
                        for (int i = 0; i < 2000; ++i)
                        {
                            if (cancelToken.IsCancellationRequested)
                            {
                                return;
                            }

                            var (offset, id) = entries[i % entries.Length];
                            pack.FindEntry(in id, (ushort)GitObjectIDType.SHA1.HexSize, out _);
                            pack.Unpack(offset, new ArrayBufferWriter<byte>());
                        }
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                    catch (Exception e)
                    {
                        unexpected.Enqueue(e);
                    }
                }, cancelToken)).ToArray();

                await tcs.Task.WaitAsync(cancelToken);
                pack.Free(false);

                cancelToken.ThrowIfCancellationRequested();

                await Task.WhenAll(readers);

                Assert.Empty(unexpected);
            }
            finally
            {
                pack?.Free(false);

                threadPoolRegister.Unregister(null);
            }
        }
    }
}
