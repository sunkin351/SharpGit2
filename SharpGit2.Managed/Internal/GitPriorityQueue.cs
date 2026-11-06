namespace SharpGit2.Managed.Internal;

/// <summary>
/// A binary min-heap ordered by a comparison, where the smallest item (comparison &lt; 0) comes out first. Without a
/// comparison it is a plain stack (last in, first out).
/// </summary>
/// <remarks>
/// Kept instead of <see cref="PriorityQueue{TElement, TPriority}"/> because neither heap is stable: items that
/// compare equal come out in an order that depends on the heap layout, and the revwalk order depends on that order,
/// so it has to be reproduced exactly.
/// </remarks>
internal sealed class GitPriorityQueue<T> where T : class
{
    private readonly List<T> items;
    private readonly Comparison<T>? comparison;

    public GitPriorityQueue(Comparison<T>? comparison, int capacity = 8)
    {
        this.items = new List<T>(capacity);
        this.comparison = comparison;
    }

    public int Count => this.items.Count;

    /// <summary>
    /// The item stored at <paramref name="index"/>, in heap order (not sorted).
    /// </summary>
    public T this[int index] => this.items[index];

    public void Clear() => this.items.Clear();

    /// <summary>
    /// Inserts an item. The queue has no fixed-size mode.
    /// </summary>
    public void Insert(T item)
    {
        this.items.Add(item);

        if (this.comparison != null)
        {
            this.Up(this.items.Count - 1);
        }
    }

    /// <summary>
    /// Removes and returns the smallest item.
    /// </summary>
    /// <returns>The smallest item, or the last inserted one without a comparison; null when empty.</returns>
    public T? Pop()
    {
        var items = this.items;
        int count = items.Count;

        if (count == 0)
        {
            return null;
        }

        int last = count - 1;

        if (this.comparison == null)
        {
            var top = items[last];
            items.RemoveAt(last);
            return top;
        }

        var result = items[0];

        if (count > 1)
        {
            // Move the last item to the top of the heap, shrink, and push the item down
            items[0] = items[last];
            items.RemoveAt(last);
            this.Down(0);
        }
        else
        {
            items.RemoveAt(last);
        }

        return result;
    }

    /// <summary>
    /// Reverses the stored order. Only meaningful without a comparison, where it turns the stack into a queue.
    /// </summary>
    public void Reverse() => this.items.Reverse();

    private void Up(int index)
    {
        var items = this.items;
        var comparison = this.comparison!;
        var kid = items[index];

        while (index > 0)
        {
            int parentIndex = (index - 1) >> 1;
            var parent = items[parentIndex];

            if (comparison(parent, kid) <= 0)
            {
                break;
            }

            items[index] = parent;
            index = parentIndex;
        }

        items[index] = kid;
    }

    private void Down(int index)
    {
        var items = this.items;
        var comparison = this.comparison!;
        var parent = items[index];
        int count = items.Count;

        while (true)
        {
            int kidIndex = (index << 1) + 1;

            if (kidIndex >= count)
            {
                break;
            }

            var kid = items[kidIndex];

            if (kidIndex + 1 < count && comparison(kid, items[kidIndex + 1]) > 0)
            {
                kidIndex += 1;
                kid = items[kidIndex];
            }

            if (comparison(parent, kid) <= 0)
            {
                break;
            }

            items[index] = kid;
            index = kidIndex;
        }

        items[index] = parent;
    }
}
