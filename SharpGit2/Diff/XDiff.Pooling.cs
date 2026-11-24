using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace SharpGit2.Managed.Diff;

internal static partial class XDiff
{
    /// <summary>
    /// A list whose storage is rented from <see cref="ArrayPool{T}.Shared"/>, for the per-diff data (lines, line
    /// classes). Diffing a large file otherwise allocates arrays on the large object heap for every diff, and their
    /// collections cost more than the diff. <see cref="Dispose"/> returns the storage; the list is then empty.
    /// </summary>
    /// <remarks>
    /// Has the members of <see cref="GitValueList{T}"/> that XDiff uses, so the two can be swapped.
    /// </remarks>
    internal struct PooledList<T> where T : unmanaged
    {
        private T[]? array;
        private int count;

        public readonly int Count => this.count;

        public readonly ref T this[int i]
        {
            get
            {
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)i, (uint)this.count);

                return ref this.array![i];
            }
        }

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

            return this.AddWithResize(value);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private int AddWithResize(T value)
        {
            int count = this.count;
            this.Grow(count + 1);

            this.count = count + 1;
            this.array![count] = value;
            return count;
        }

        public void AddRange(ReadOnlySpan<T> values)
        {
            this.EnsureCapacity(this.count + values.Length);

            values.CopyTo(this.array.AsSpan(this.count));
            this.count += values.Length;
        }

        public void Clear() => this.count = 0;

        public void EnsureCapacity(int capacity)
        {
            if (this.array is null || this.array.Length < capacity)
            {
                this.Grow(capacity);
            }
        }

        private void Grow(int capacity)
        {
            var old = this.array;
            int newCapacity = Math.Max(capacity, old is null ? 4 : old.Length * 2);
            var array = ArrayPool<T>.Shared.Rent(newCapacity);

            if (old is not null)
            {
                old.AsSpan(0, this.count).CopyTo(array);
                ArrayPool<T>.Shared.Return(old);
            }

            this.array = array;
        }

        public readonly Span<T> GetSpan() => this.array.AsSpan(0, this.count);

        public void Dispose()
        {
            if (this.array is { } array)
            {
                this.array = null;
                this.count = 0;
                ArrayPool<T>.Shared.Return(array);
            }
        }
    }

    /// <summary>
    /// Rents an array of at least <paramref name="length"/> elements (its contents are undefined).
    /// </summary>
    private static T[] Rent<T>(int length) => ArrayPool<T>.Shared.Rent(length);

    /// <summary>
    /// Returns an array from <see cref="Rent{T}"/>, if any, and clears the reference.
    /// </summary>
    private static void Return<T>(ref T[]? array)
    {
        if (array is { } rented)
        {
            array = null;
            ArrayPool<T>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// Like <see cref="Return{T}(ref T[])"/>, for a field that isn't nullable.
    /// </summary>
    private static void ReturnNonNull<T>(ref T[] array)
    {
        Debug.Assert(array is not null);

        ArrayPool<T>.Shared.Return(array);
        array = null!;
    }
}
