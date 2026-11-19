using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.UtilityTests;

/// <summary>
/// Tests of <c>GitPriorityQueue</c>. The fixed-size heap mode isn't implemented, so its tests are skipped.
/// </summary>
public class PriorityQueueTests
{
    private sealed record Box(int Value);

    private static int CompareInts(Box a, Box b) => a.Value.CompareTo(b.Value);

    [Fact]
    public void ItemsArePutInOrder()
    {
        var pq = new GitPriorityQueue<Box>(CompareInts, 20);

        for (int i = 0; i < 20; ++i)
        {
            // 10 down to 1, then 11 up to 20
            pq.Insert(new Box(i < 10 ? 10 - i : i + 1));
        }

        Assert.Equal(20, pq.Count);

        for (int i = 1; i <= 20; ++i)
        {
            Assert.Equal(i, pq.Pop()!.Value);
        }

        Assert.Equal(0, pq.Count);
    }

    [Fact]
    public void InterleaveInsertsAndPops()
    {
        var pq = new GitPriorityQueue<Box>(CompareInts, 20);

        for (int v = 0, chunk = 20; chunk <= 200; chunk += 20)
        {
            // Push the next 20
            for (; v < chunk; ++v)
            {
                pq.Insert(new Box((v & 1) != 0 ? 200 - v : v));
            }

            // Pop the lowest 10
            for (int i = 0; i < 10; ++i)
            {
                pq.Pop();
            }
        }

        Assert.Equal(100, pq.Count);

        // At this point the values 0 to 99 have been popped
        for (int v = 100; v < 200; ++v)
        {
            Assert.Equal(v, pq.Pop()!.Value);
        }

        Assert.Equal(0, pq.Count);
    }

    [Fact]
    public void InterleavedPushesAndPops()
    {
        // This comparison never returns a negative value
        var pq = new GitPriorityQueue<Box>((a, b) => a.Value < b.Value ? 1 : 0, 10);

        int[] commands = [6, 9, 8, 0, 5, 0, 7, 0, 4, 3, 0, 0, 0, 4, 0, 2, 0, 1, 0, 0];
        int[] expected = [9, 8, 7, 6, 5, 4, 4, 3, 2, 1];
        int j = 0;

        foreach (int command in commands)
        {
            if (command == 0)
            {
                Assert.Equal(expected[j++], pq.Pop()!.Value);
            }
            else
            {
                pq.Insert(new Box(command));
            }
        }

        Assert.Equal(0, pq.Count);
    }

    [Fact]
    public void WithoutComparisonIsAStack()
    {
        // Without a comparison, pops come out last-in first-out; Reverse makes them first-in first-out
        var pq = new GitPriorityQueue<Box>(null);

        pq.Insert(new Box(1));
        pq.Insert(new Box(2));
        pq.Insert(new Box(3));

        Assert.Equal(3, pq.Pop()!.Value);

        pq.Reverse();

        Assert.Equal(1, pq.Pop()!.Value);
        Assert.Equal(2, pq.Pop()!.Value);
        Assert.Null(pq.Pop());
    }

    [Fact(Skip = "The fixed-size heap (GIT_PQUEUE_FIXED_SIZE) isn't ported")]
    public void MaxHeapSize()
    {
    }

    [Fact(Skip = "The fixed-size heap (GIT_PQUEUE_FIXED_SIZE) isn't ported")]
    public void MaxHeapSizeWithoutComparison()
    {
    }
}
