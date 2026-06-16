using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace SharpGit2.Managed;

internal struct ValueList<T>
{
    private T[] _array;
    private int _count;

    public ValueList()
    {
        this._array = [];
        this._count = 0;
    }

    public ValueList(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        this._array = capacity == 0 ? [] : new T[capacity];
        this._count = 0;
    }

    public readonly int Count => this._count;

    public int Capacity
    {
        readonly get => this._array?.Length ?? 0;
        [MemberNotNull(nameof(_array))]
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, this._count);

            var array = this._array;

            if (array is null)
            {
                this._array = value > 0 ? new T[value] : [];
            }
            else if (array.Length != value)
            {
                if (value > 0)
                {
                    var tmp = new T[value];
                    Array.Copy(array, tmp, this._count);

                    this._array = tmp;
                }
                else
                {
                    this._array = [];
                }
            }
        }
    }

    public readonly ref T this[int i]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)i, (uint)this._count);

            Debug.Assert(this._array is not null && (uint)this._count <= (uint)this._array.Length);

            return ref this._array[i];
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Add(T value)
    {
        var array = this._array;
        int count = this._count;

        if (array is not null && (uint)count < (uint)array.Length)
        {
            this._count = count + 1;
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
        Debug.Assert(this._count == this._array.Length);

        int count = this._count;
        this.Grow(count + 1);

        this._count = count + 1;
        this._array[count] = value;
        return count;
    }

    public void Clear()
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            int count = this._count;
            this._count = 0;

            if (count > 0)
            {
                Array.Clear(this._array, 0, count);
            }
        }
        else
        {
            this._count = 0;
        }
    }

    [MemberNotNull(nameof(_array))]
    public int EnsureCapacity(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);

        if (this._array is null || this._array.Length < capacity)
        {
            this.Grow(capacity);
        }

        return this._array.Length;
    }

    public Span<T> GetSpan()
    {
        return this._array.AsSpan(0, this._count);
    }

    public void TrimExcess()
    {
        if (this._count >= (int)(this._array.Length * 0.9))
        {
            return;
        }

        this.Capacity = this._count;
    }

    [MemberNotNull(nameof(_array))]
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
        Debug.Assert(this._array is null || this._array.Length < capacity);

        int newCapacity = this._array is null || this._array.Length == 0 ? 4 : 2 * this._array.Length;

        // Allow the list to grow to maximum possible capacity (~2G elements) before encountering overflow.
        // Note that this check works even when _items.Length overflowed thanks to the (uint) cast
        if ((uint)newCapacity > Array.MaxLength)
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
}