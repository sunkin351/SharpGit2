namespace SharpGit2.Managed.Tests.Objects;

/// <summary>
/// The repository's object cache is a least recently used cache of parsed objects only (no raw ODB objects), so the
/// cache count test counts what its parsed lookups add. The thread tests run as they are.
/// </summary>
public class ObjectCacheTests
{
    private static readonly (GitObjectType Type, string Sha, int Size)[] Data =
    [
        // HEAD
        (GitObjectType.Blob, "a8233120f6ad708f843d861ce2b7228ec4e3dec6", 10), // README
        (GitObjectType.Blob, "3697d64be941a53d4ae8f6a271e4e3fa56b022cc", 8), // branch_file.txt
        (GitObjectType.Blob, "a71586c1dfe8a71c6cbf6c129f404c5642ff31bd", 12), // new.txt

        // refs/heads/subtrees
        (GitObjectType.Blob, "1385f264afb75a56a5bec74243be9b367ba4ca08", 4), // README
        (GitObjectType.Tree, "f1425cef211cc08caa31e7b545ffb232acb098c3", 90), // ab
        (GitObjectType.Blob, "d6c93164c249c8000205dd4ec5cbca1b516d487f", 6), // ab/4.txt
        (GitObjectType.Tree, "9a03079b8a8ee85a0bee58bf9be3da8b62414ed4", 33), // ab/c
        (GitObjectType.Blob, "270b8ea76056d5cad83af921837702d3e3c2924d", 6), // ab/c/3.txt
        (GitObjectType.Tree, "b6361fc6a97178d8fc8639fdeed71c775ab52593", 63), // ab/de
        (GitObjectType.Blob, "e7b4ad382349ff96dd8199000580b9b1e2042eb0", 6), // ab/de/2.txt
        (GitObjectType.Tree, "3259a6bd5b57fb9c1281bb7ed3167b50f224cb54", 33), // ab/de/fgh
        (GitObjectType.Blob, "1f67fc4386b2d171e0d21be1c447e12660561f9b", 6), // ab/de/fgh/1.txt
        (GitObjectType.Blob, "45b983be36b73c0788dc9cbcb76cbb80fc7bb057", 3), // branch_file.txt
        (GitObjectType.Blob, "fa49b077972391ad58037050f2a75f74e3671e92", 9), // new.txt

        // refs/heads/chomped
        (GitObjectType.Blob, "0266163a49e280c4f5ed1e08facd36a2bd716bcf", 51), // readme.txt
    ];

    private const int Repeat = 20;
    private const int ThreadCount = 50;

    private static GitObjectID Id(int i) => GitObjectID.Parse(Data[i].Sha, GitObjectIDType.SHA1);

    private sealed class CacheLimitOverride(GitObjectType type, long limit) : GitOptions.IOverride
    {
        // 4 KiB for commits, trees and tags and nothing for blobs, except the one limit under test
        public long? CacheObjectLimit(GitObjectType objectType) => objectType == type
            ? limit
            : objectType == GitObjectType.Blob ? 0 : 4096;
    }

    // Cache counts with one type's limit set: no blobs, tiny blobs, all blobs, and no trees
    [Theory]
    [InlineData(GitObjectType.Blob, 0)]
    [InlineData(GitObjectType.Blob, 10)]
    [InlineData(GitObjectType.Blob, 32767)]
    [InlineData(GitObjectType.Tree, 0)]
    public void CacheCounts(GitObjectType objectType, long cacheLimit)
    {
        GitOptions.OverrideForThread(new CacheLimitOverride(objectType, cacheLimit));

        try
        {
            using var repo = GitRepository.OpenBare(SharpGit2BasicTests.Fixture("testrepo.git"));
            var odb = repo.ObjectDatabase;

            bool Cached(int i) => Data[i].Size < GitOptions.GetCacheObjectLimit(Data[i].Type);

            int start = repo.ObjectCacheCount;
            int nonMatching = 0;

            for (int i = 0; i < Data.Length; ++i)
            {
                int count = repo.ObjectCacheCount;

                // Alternate between loading raw and parsed objects
                if ((i & 1) == 0)
                {
                    Assert.Equal(Data[i].Type, odb.Read(Id(i))!.ObjectType);

                    // Only parsed objects are cached, not raw reads
                    Assert.Equal(count, repo.ObjectCacheCount);
                    continue;
                }

                Assert.True(repo.Objects.Lookup(Id(i)).IsObjectType(Data[i].Type));

                // Not cached when the type under test is at or over its limit, or a blob of another configuration
                // (the blob limit defaults to 0 here)
                bool expectCached = !((Data[i].Type == objectType && Data[i].Size >= cacheLimit)
                    || (Data[i].Type != objectType && Data[i].Type == GitObjectType.Blob));

                Assert.Equal(expectCached, Cached(i));

                if (expectCached)
                {
                    Assert.Equal(count + 1, repo.ObjectCacheCount);
                    nonMatching++;
                }
                else
                {
                    Assert.Equal(count, repo.ObjectCacheCount);
                }
            }

            Assert.Equal(nonMatching, repo.ObjectCacheCount - start);

            // Looking everything up parses (and caches) what the raw reads didn't; then nothing changes
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < Data.Length; ++i)
                {
                    int count = repo.ObjectCacheCount;

                    Assert.True(repo.Objects.Lookup(Id(i)).IsObjectType(Data[i].Type));

                    int added = pass == 0 && (i & 1) == 0 && Cached(i) ? 1 : 0;

                    Assert.Equal(count + added, repo.ObjectCacheCount);
                }
            }
        }
        finally
        {
            GitOptions.OverrideForThread(null);
        }
    }

    private sealed class CacheSizeOverride(int size, long? limit = null) : GitOptions.IOverride
    {
        public int? RepositoryObjectCacheSize => size;

        public long? CacheObjectLimit(GitObjectType type) => limit;
    }

    private static void LookupAll(GitRepository repo)
    {
        for (int i = 0; i < Data.Length; ++i)
        {
            Assert.True(repo.Objects.Lookup(Id(i)).IsObjectType(Data[i].Type));
        }
    }

    [Fact]
    public void ObjectCountZeroDisablesTheCache()
    {
        GitOptions.OverrideForThread(new CacheSizeOverride(0));

        try
        {
            using var repo = GitRepository.OpenBare(SharpGit2BasicTests.Fixture("testrepo.git"));

            LookupAll(repo);

            Assert.Equal(0, repo.ObjectCacheCount);
            Assert.NotSame(repo.Objects.Lookup(Id(4)), repo.Objects.Lookup(Id(4)));
        }
        finally
        {
            GitOptions.OverrideForThread(null);
        }
    }

    [Fact]
    public void ObjectCountBoundsTheCache()
    {
        GitOptions.OverrideForThread(new CacheSizeOverride(3));

        try
        {
            using var repo = GitRepository.OpenBare(SharpGit2BasicTests.Fixture("testrepo.git"));

            LookupAll(repo);

            Assert.Equal(3, repo.ObjectCacheCount);
        }
        finally
        {
            GitOptions.OverrideForThread(null);
        }
    }

    [Fact]
    public void ZeroLimitsForEveryTypeCacheNothing()
    {
        GitOptions.OverrideForThread(new CacheSizeOverride(512, 0));

        try
        {
            using var repo = GitRepository.OpenBare(SharpGit2BasicTests.Fixture("testrepo.git"));

            LookupAll(repo);
            repo.Objects.Lookup(repo.GetHead()!.Peel(GitObjectType.Commit).ObjectID);

            Assert.Equal(0, repo.ObjectCacheCount);
        }
        finally
        {
            GitOptions.OverrideForThread(null);
        }
    }

    [Fact]
    public void ObjectCountValidation()
    {
        Assert.Equal(512, GitOptions.RepositoryObjectCacheSize);

        Assert.Throws<ArgumentOutOfRangeException>(() => GitOptions.RepositoryObjectCacheSize = -1);
        Assert.Throws<ArgumentOutOfRangeException>(() => GitOptions.RepositoryObjectCacheSize = 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => GitOptions.RepositoryObjectCacheSize = 2);
        Assert.Equal(512, GitOptions.RepositoryObjectCacheSize);
    }

    [Fact]
    public void CacheObjectLimitDefaultsAndValidation()
    {
        Assert.Equal(16384, GitOptions.GetCacheObjectLimit(GitObjectType.Commit));
        Assert.Equal(16384, GitOptions.GetCacheObjectLimit(GitObjectType.Tree));
        Assert.Equal(16384, GitOptions.GetCacheObjectLimit(GitObjectType.Blob));
        Assert.Equal(16384, GitOptions.GetCacheObjectLimit(GitObjectType.Tag));

        Assert.Throws<ArgumentOutOfRangeException>(() => GitOptions.GetCacheObjectLimit(GitObjectType.Invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => GitOptions.SetCacheObjectLimit(GitObjectType.Any, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => GitOptions.SetCacheObjectLimit(GitObjectType.Blob, -1));
    }

    private static void CacheParsed(GitRepository repo, int start)
    {
        for (int i = start; i < Data.Length; i += 2)
        {
            Assert.True(repo.Objects.Lookup(Id(i)).IsObjectType(Data[i].Type));
        }

        for (int i = 0; i < start; i += 2)
        {
            Assert.True(repo.Objects.Lookup(Id(i)).IsObjectType(Data[i].Type));
        }
    }

    private static void CacheRaw(GitRepository repo, int start)
    {
        var odb = repo.ObjectDatabase;

        for (int i = start; i < Data.Length; i += 2)
        {
            Assert.Equal(Data[i].Type, odb.Read(Id(i))!.ObjectType);
        }

        for (int i = 0; i < start; i += 2)
        {
            Assert.Equal(Data[i].Type, odb.Read(Id(i))!.ObjectType);
        }
    }

    [Fact]
    public void ThreadMania()
    {
        for (int attempt = 0; attempt < Repeat; ++attempt)
        {
            using var repo = GitRepository.OpenBare(SharpGit2BasicTests.Fixture("testrepo.git"));

            var threads = new Thread[ThreadCount];
            var failures = new Exception?[ThreadCount];

            for (int th = 0; th < ThreadCount; ++th)
            {
                int index = th;
                int start = th % Data.Length;

                threads[th] = new Thread(() =>
                {
                    try
                    {
                        if ((index & 1) != 0)
                        {
                            CacheParsed(repo, start);
                        }
                        else
                        {
                            CacheRaw(repo, start);
                        }
                    }
                    catch (Exception ex)
                    {
                        failures[index] = ex;
                    }
                });

                threads[th].Start();
            }

            foreach (var thread in threads)
            {
                thread.Join();
            }

            Assert.All(failures, Assert.Null);
        }
    }

    [Fact]
    public void FastThreadRush()
    {
        for (int attempt = 0; attempt < Repeat; ++attempt)
        {
            using var repo = GitRepository.OpenBare(SharpGit2BasicTests.Fixture("testrepo.git"));

            var threads = new Thread[ThreadCount];
            var failures = new Exception?[ThreadCount];

            for (int th = 0; th < ThreadCount; ++th)
            {
                int index = th;

                threads[th] = new Thread(() =>
                {
                    try
                    {
                        Assert.True(repo.Objects.Lookup(Id(4)).IsObjectType(Data[4].Type));
                    }
                    catch (Exception ex)
                    {
                        failures[index] = ex;
                    }
                });

                threads[th].Start();
            }

            foreach (var thread in threads)
            {
                thread.Join();
            }

            Assert.All(failures, Assert.Null);
        }
    }
}
