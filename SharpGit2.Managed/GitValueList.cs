using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace SharpGit2.Managed;

internal struct GitValueList<T>
{
    private T[] array;
    private int count;

    public GitValueList()
    {
        this.array = [];
        this.count = 0;
    }

    public GitValueList(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        this.array = capacity == 0 ? [] : new T[capacity];
        this.count = 0;
    }

    public readonly int Count => this.count;

    public int Capacity
    {
        readonly get => this.array?.Length ?? 0;
        [MemberNotNull(nameof(array))]
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, this.count);

            var array = this.array;

            if (array is null)
            {
                this.array = value > 0 ? new T[value] : [];
            }
            else if (array.Length != value)
            {
                if (value > 0)
                {
                    var tmp = new T[value];
                    Array.Copy(array, tmp, this.count);

                    this.array = tmp;
                }
                else
                {
                    this.array = [];
                }
            }
        }
    }

    public readonly ref T this[int i]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)i, (uint)this.count);

            Debug.Assert(this.array is not null && (uint)this.count <= (uint)this.array.Length);

            return ref this.array[i];
        }
    }

    /// <summary>
    /// Adds a value to the end of this list.
    /// </summary>
    /// <param name="value">The value to add</param>
    /// <returns>The index at which the value was added</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Add(T value)
    {
        var array = this.array;
        int count = this.count;

        if (array is not null && (uint)count < (uint)array.Length)
        {
            this.count = count + 1;
            array[count] = value;
            return count;
        }
        else
        {
            return this.AddWithResize(value);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private int AddWithResize(T value)
    {
        Debug.Assert(this.count == this.array.Length);

        int count = this.count;
        this.Grow(count + 1);

        this.count = count + 1;
        this.array[count] = value;
        return count;
    }

    public void Clear()
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            int count = this.count;
            this.count = 0;

            if (count > 0)
            {
                Array.Clear(this.array, 0, count);
            }
        }
        else
        {
            this.count = 0;
        }
    }

    [MemberNotNull(nameof(array))]
    public int EnsureCapacity(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);

        if (this.array is null || this.array.Length < capacity)
        {
            this.Grow(capacity);
        }

        return this.array.Length;
    }

    public Span<T> GetSpan()
    {
        return this.array.AsSpan(0, this.count);
    }

    public void TrimExcess()
    {
        if (this.count >= (int)(this.array.Length * 0.9))
        {
            return;
        }

        this.Capacity = this.count;
    }

    [MemberNotNull(nameof(array))]
    private void Grow(int newCap)
    {
        this.Capacity = this.GetNewCapacity(newCap);
    }

    /*
     * Taken directly from List<T>'s implementation
     */
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int GetNewCapacity(int capacity)
    {
        Debug.Assert(this.array is null || this.array.Length < capacity);

        int newCapacity = this.array is null || this.array.Length == 0 ? 4 : 2 * this.array.Length;

        // Allow the list to grow to maximum possible capacity (~2G elements) before encountering overflow.
        // Note that this check works even when _items.Length overflowed thanks to the (uint) cast
        if ((uint)newCapacity > (uint)Array.MaxLength)
        {
            newCapacity = Array.MaxLength;
        }

        // If the computed capacity is still less than specified, set to the original argument.
        // Capacities exceeding Array.MaxLength will be surfaced as OutOfMemoryException by Array.Resize.
        if (newCapacity < capacity)
        {
            newCapacity = capacity;
        }

        return newCapacity;
    }

    public void RemoveAt(int index)
    {
        int count = this.count;
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)this.count);

        var array = this.array;
        Debug.Assert(array != null && count > 0);

        count -= 1;

        Array.Copy(array, index + 1, array, index, count - index);

        this.count = count;

        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            array[count] = default!;
    }

    public Enumerator GetEnumerator()
    {
        return new Enumerator(this.array, this.count);
    }

    public struct Enumerator
    {
        private readonly T[] array;
        private readonly int count;
        private int index;

        internal Enumerator(T[] array, int count)
        {
            Debug.Assert((uint)count <= (uint)array.Length);

            this.array = array;
            this.count = count;
            this.index = -1;
        }

        public T Current => (uint)this.index <= (uint)this.count ? this.array[this.index] : default!;

        public bool MoveNext()
        {
            return (uint)++this.index < (uint)this.count;
        }
    }

    public void AddRange(IEnumerable<T> elements)
    {
        if (elements is ICollection<T> collection)
        {
            int currentCount = this.count;
            int newTotal = currentCount + collection.Count;

            this.EnsureCapacity(newTotal);

            var array = this.array;

            Debug.Assert(array.Length >= newTotal);

            collection.CopyTo(array, currentCount);

            this.count = newTotal;
        }

        if (elements.TryGetNonEnumeratedCount(out int elementCount))
        {
            this.EnsureCapacity(this.count + elementCount);
        }

        foreach (var element in elements)
        {
            this.Add(element);
        }
    }

    public void AddRange(ReadOnlySpan<T> elements)
    {
        int currentCount = this.count;
        int newTotal = currentCount + elements.Length;

        this.EnsureCapacity(newTotal);

        var array = this.array;

        Debug.Assert(array.Length >= newTotal);

        elements.CopyTo(array.AsSpan(currentCount));

        this.count = newTotal;
    }

    public void Remove(T value)
    {
        int idx = this.FindIndex(value);

        if (idx >= 0)
        {
            this.RemoveAt(idx);
        }
    }

    public int FindIndex(T value)
    {
        T[] array = this.array;
        int count = this.count;

        Debug.Assert((uint)count <= (uint)array.Length);

        for (int i = 0; i < count; ++i)
        {
            if (EqualityComparer<T>.Default.Equals(array[i], value))
            {
                return i;
            }
        }

        return -1;
    }

    public T[] ToArray()
    {
        int count = this.count;
        if (count == 0)
        {
            return [];
        }

        var array = new T[count];

        Array.Copy(this.array, array, count);

        return array;
    }
}