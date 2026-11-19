namespace SharpGit2.Managed.Tests.Objects;

/// <summary>
/// The repository's object cache is a least recently used cache of parsed objects, without per-type size limits or
/// cached raw objects, so the cache count test (and its four initialization configurations) has nothing to count.
/// The thread tests run as they are.
/// </summary>
public class ObjectCacheTests
{
    private static readonly (GitObjectType Type, string Sha)[] Data =
    [
        // HEAD
        (GitObjectType.Blob, "a8233120f6ad708f843d861ce2b7228ec4e3dec6"), // README
        (GitObjectType.Blob, "3697d64be941a53d4ae8f6a271e4e3fa56b022cc"), // branch_file.txt
        (GitObjectType.Blob, "a71586c1dfe8a71c6cbf6c129f404c5642ff31bd"), // new.txt

        // refs/heads/subtrees
        (GitObjectType.Blob, "1385f264afb75a56a5bec74243be9b367ba4ca08"), // README
        (GitObjectType.Tree, "f1425cef211cc08caa31e7b545ffb232acb098c3"), // ab
        (GitObjectType.Blob, "d6c93164c249c8000205dd4ec5cbca1b516d487f"), // ab/4.txt
        (GitObjectType.Tree, "9a03079b8a8ee85a0bee58bf9be3da8b62414ed4"), // ab/c
        (GitObjectType.Blob, "270b8ea76056d5cad83af921837702d3e3c2924d"), // ab/c/3.txt
        (GitObjectType.Tree, "b6361fc6a97178d8fc8639fdeed71c775ab52593"), // ab/de
        (GitObjectType.Blob, "e7b4ad382349ff96dd8199000580b9b1e2042eb0"), // ab/de/2.txt
        (GitObjectType.Tree, "3259a6bd5b57fb9c1281bb7ed3167b50f224cb54"), // ab/de/fgh
        (GitObjectType.Blob, "1f67fc4386b2d171e0d21be1c447e12660561f9b"), // ab/de/fgh/1.txt
        (GitObjectType.Blob, "45b983be36b73c0788dc9cbcb76cbb80fc7bb057"), // branch_file.txt
        (GitObjectType.Blob, "fa49b077972391ad58037050f2a75f74e3671e92"), // new.txt

        // refs/heads/chomped
        (GitObjectType.Blob, "0266163a49e280c4f5ed1e08facd36a2bd716bcf"), // readme.txt
    ];

    private const int Repeat = 20;
    private const int ThreadCount = 50;

    private static GitObjectID Id(int i) => GitObjectID.Parse(Data[i].Sha, GitObjectIDType.SHA1);

    [Fact(Skip = "The object cache has no per-type limits (GIT_OPT_SET_CACHE_OBJECT_LIMIT) or size count to check")]
    public void CacheCounts()
    {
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
