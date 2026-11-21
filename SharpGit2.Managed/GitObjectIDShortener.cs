using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SharpGit2.Managed;

/// <summary>
/// Finds the shortest prefix length that tells apart every object ID added to it (like <c>git log --abbrev</c>).
/// </summary>
/// <remarks>
/// This is a 16-ary trie with 16-bit node indexes, so it holds a limited number of IDs (about 24,000
/// random SHA-1 IDs): adding more throws <see cref="InvalidOperationException"/>, and the shortener stays full.
/// </remarks>
public sealed class GitObjectIDShortener
{
    // Rough trie nodes per random ID (measured: 1.32-1.38 from 100 to 24,000 IDs), for sizing from a capacity
    private const double NodesPerId = 1.4;
    private const int DefaultNodeCapacity = 16;

    private Node[] nodes;

    // Leaves refer to the added strings by index (texts), or to the bytes of the IDs added as GitObjectID (idDigits, one after another), so nodes hold no GC references
    private string[] texts;
    private int textCount;
    private byte[] idDigits;
    private int idDigitsUsed;
    private int nodeCount;
    private bool full;

    // The capacity given to the constructor, in IDs, for the first growth of texts/idDigits
    private readonly int capacity;

    /// <summary>
    /// Creates a shortener.
    /// </summary>
    /// <param name="minimumLength">The shortest length to report, even when shorter prefixes are unique.</param>
    /// <param name="capacity">
    /// How many IDs to make room for up front, so adding them doesn't grow the trie; 0 starts small.
    /// </param>
    public GitObjectIDShortener(int minimumLength = 0, int capacity = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minimumLength);
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);

        int nodeCapacity = capacity == 0
            ? DefaultNodeCapacity
            : (int)Math.Min(short.MaxValue, Math.Max(DefaultNodeCapacity, 1 + Math.Ceiling(capacity * NodesPerId)));

        this.nodes = new Node[nodeCapacity];
        this.capacity = capacity;
        this.texts = [];
        this.idDigits = [];
        this.nodeCount = 1;
        this.MinimumLength = minimumLength;
    }

    /// <summary>
    /// The length that tells apart every ID added so far.
    /// </summary>
    public int MinimumLength { get; private set; }

    /// <summary>
    /// Adds <paramref name="id"/> and returns the length that tells apart every ID added so far.
    /// </summary>
    /// <remarks>
    /// Adding an ID twice returns its full length plus one, since no prefix tells it apart from itself.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The shortener is full.</exception>
    public int Add(in GitObjectID id)
    {
        if (id.Type is not (GitObjectIDType.SHA1 or GitObjectIDType.SHA256))
        {
            if (this.full)
            {
                throw new InvalidOperationException("unable to shorten OID - OID set full");
            }

            throw new ArgumentException("unable to shorten OID - invalid length", nameof(id));
        }

        return this.AddCore(new IdSource(id));
    }

    /// <summary>
    /// Adds a full hexadecimal object ID (40 characters for SHA-1, 64 for SHA-256) and returns the length that tells
    /// apart every ID added so far.
    /// </summary>
    /// <remarks>
    /// Adding an ID twice returns its full length plus one, since no prefix tells it apart from itself.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="hexId"/> isn't 40 or 64 hexadecimal characters.</exception>
    /// <exception cref="InvalidOperationException">The shortener is full.</exception>
    public int Add(string hexId)
    {
        ArgumentNullException.ThrowIfNull(hexId);

        if (hexId.Length != GitObjectID.SHA1HexSize && hexId.Length != GitObjectID.SHA256HexSize)
        {
            if (this.full)
            {
                throw new InvalidOperationException("unable to shorten OID - OID set full");
            }

            throw new ArgumentException("unable to shorten OID - invalid length", nameof(hexId));
        }

        return this.AddCore(new TextSource(hexId));
    }

    // Generic over the digit source so each kind gets its own specialized loop.
    // The walk is kept small so its state stays in registers; changing the trie happens in non-inlined helpers.
    private int AddCore<TSource>(TSource source) where TSource : struct, IDigitSource
    {
        if (this.full)
        {
            ThrowFull();
        }

        int length = source.Length;
        Node[] nodes = this.nodes;
        int idx = 0;
        int i;

        for (i = 0; i < length; ++i)
        {
            int c = source.Digit(i);

            if (c < 0)
            {
                ThrowInvalidHex();
            }

            // idx is always a node in use (< nodeCount <= nodes.Length) and c is 0-15
            ref short child = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(nodes), idx).Children[c];
            int next = child;

            if (next == 0)
            {
                this.PushTail(source, idx, c, i + 1);
                break;
            }

            if (next < 0)
            {
                // A leaf: make it an inner node, and split its tail off unless this was the last digit
                next = -next;
                child = (short)next;

                if (i + 1 < length)
                {
                    if (source.Digit(i + 1) < 0)
                    {
                        ThrowInvalidHex();
                    }

                    this.SplitLeaf(next);
                    nodes = this.nodes;
                }
            }

            idx = next;
        }

        if (++i > this.MinimumLength)
        {
            this.MinimumLength = i;
        }

        return this.MinimumLength;
    }

    // Adds the rest of the ID being added, from digit index on, as a leaf under children[c] of node idx
    // (The source is passed by value: by reference, the walk loop would have to keep it in memory.)
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PushTail<TSource>(TSource source, int idx, int c, int index) where TSource : struct, IDigitSource
    {
        int tailOffset = source.StoreTail(this, index, out int tailSource);
        this.PushLeaf(idx, c, tailSource, tailOffset);
    }

    // Moves a leaf's tail into a new leaf under it, making it an inner node
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void SplitLeaf(int idx)
    {
        ref Node node = ref this.nodes[idx];
        int tailSource = node.TailSource;
        int tailOffset = node.TailOffset;
        node.TailSource = 0;
        node.TailOffset = 0;

        int first = tailSource >= 0 ? FromHex(this.texts[tailSource][tailOffset]) : this.IdDigit(tailOffset);

        // Only the digits walked so far are validated, so a later bad digit of an earlier ID surfaces here
        if (first < 0)
        {
            ThrowInvalidHex();
        }

        this.PushLeaf(idx, first, tailSource, tailOffset + 1);
    }

    // Adds a leaf node that holds the rest of an object ID
    private void PushLeaf(int idx, int pushAt, int tailSource, int tailOffset)
    {
        if (this.nodeCount >= this.nodes.Length)
        {
            // Doubles the capacity of the node array when it is full
            Array.Resize(ref this.nodes, this.nodes.Length * 2);
        }

        int leaf = this.nodeCount++;

        if (this.nodeCount == short.MaxValue)
        {
            this.full = true;
            ThrowFull();
        }

        this.nodes[idx].Children[pushAt] = (short)-leaf;

        ref Node node = ref this.nodes[leaf];
        node.TailSource = tailSource;
        node.TailOffset = tailOffset;
    }

    [DoesNotReturn]
    private static void ThrowFull() => throw new InvalidOperationException("unable to shorten OID - OID set full");

    [DoesNotReturn]
    private static void ThrowInvalidHex() => throw new ArgumentException("unable to shorten OID - invalid hex value", "hexId");

    // Keeps an added string for its leaves, returning its index
    private int StoreText(string text)
    {
        if (this.textCount == this.texts.Length)
        {
            Array.Resize(ref this.texts, Math.Max(this.texts.Length * 2, Math.Max(this.capacity, DefaultNodeCapacity)));
        }

        this.texts[this.textCount] = text;
        return this.textCount++;
    }

    // Copies an added ID's bytes into idDigits, returning the digit index of its first digit
    private int StoreId(in GitObjectID id)
    {
        const int SHA1Size = GitObjectID.SHA1HexSize / 2;
        const int SHA256Size = GitObjectID.SHA256HexSize / 2;

        int byteLength = id.Type == GitObjectIDType.SHA1 ? SHA1Size : SHA256Size;

        if (this.idDigitsUsed + byteLength > this.idDigits.Length)
        {
            Array.Resize(ref this.idDigits, Math.Max(this.idDigits.Length * 2, Math.Max(this.capacity, 16) * byteLength));
        }

        // Constant lengths, so the copies are a couple of vector moves instead of a Memmove call
        ReadOnlySpan<byte> source = id.Id;
        Span<byte> destination = this.idDigits.AsSpan(this.idDigitsUsed);

        if (byteLength == SHA1Size)
            source[..SHA1Size].CopyTo(destination);
        else
            source[..SHA256Size].CopyTo(destination);

        int firstDigit = this.idDigitsUsed * 2;
        this.idDigitsUsed += byteLength;
        return firstDigit;
    }

    /// <summary>
    /// A trie node: an inner node (<see cref="Children"/>[d] &gt; 0: inner node, &lt; 0: leaf, 0: none) or a leaf,
    /// which holds the rest of its ID: digit <see cref="TailOffset"/> on of <c>texts</c>[<see cref="TailSource"/>],
    /// or, when <see cref="TailSource"/> is -1, of the bytes in <c>idDigits</c>.
    /// </summary>
    /// <remarks>
    /// A leaf keeps its tail in the space of its (unused) children, so a node is 32 bytes and holds no GC references:
    /// linking nodes needs no write barriers, and the node array is never scanned by the GC.
    /// </remarks>
    private struct Node
    {
        public ChildArray Children;

        public int TailSource
        {
            readonly get => Unsafe.As<short, int>(ref Unsafe.AsRef(in this.Children[0]));
            set => Unsafe.As<short, int>(ref this.Children[0]) = value;
        }

        public int TailOffset
        {
            readonly get => Unsafe.As<short, int>(ref Unsafe.AsRef(in this.Children[2]));
            set => Unsafe.As<short, int>(ref this.Children[2]) = value;
        }
    }

    [InlineArray(16)]
    private struct ChildArray
    {
        private short element;
    }

    private int IdDigit(int digitIndex) => Nibble(this.idDigits[digitIndex >> 1], digitIndex);

    // The high nibble of each byte comes first, as in the hexadecimal form
    private static int Nibble(byte value, int digitIndex) => (value >> ((~digitIndex & 1) << 2)) & 0xF;

    private interface IDigitSource
    {
        int Length { get; }

        /// <summary>The digit at <paramref name="index"/>, or -1 if it isn't hexadecimal.</summary>
        int Digit(int index);

        /// <summary>Makes the digits from <paramref name="index"/> on a leaf's tail, returning its offset.</summary>
        int StoreTail(GitObjectIDShortener shortener, int index, out int tailSource);
    }

    private readonly struct TextSource(string text) : IDigitSource
    {
        public int Length => text.Length;

        public int Digit(int index) => FromHex(text[index]);

        public int StoreTail(GitObjectIDShortener shortener, int index, out int tailSource)
        {
            tailSource = shortener.StoreText(text);
            return index;
        }
    }

    private readonly struct IdSource(GitObjectID id) : IDigitSource
    {
        private readonly GitObjectID id = id;

        public int Length => this.id.Type == GitObjectIDType.SHA1 ? GitObjectID.SHA1HexSize : GitObjectID.SHA256HexSize;

        public int Digit(int index) => Nibble(this.id.Id[index >> 1], index);

        public int StoreTail(GitObjectIDShortener shortener, int index, out int tailSource)
        {
            tailSource = -1;
            return shortener.StoreId(in this.id) + index;
        }
    }

    // A table lookup; anything outside ASCII isn't a digit
    private static int FromHex(char c) => c < (uint)HexDigits.Length ? HexDigits[c] : -1;

    private static ReadOnlySpan<sbyte> HexDigits =>
    [
        -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1,
        -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1,
        -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1,
        0, 1, 2, 3, 4, 5, 6, 7, 8, 9, -1, -1, -1, -1, -1, -1,
        -1, 10, 11, 12, 13, 14, 15, -1, -1, -1, -1, -1, -1, -1, -1, -1,
        -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1,
        -1, 10, 11, 12, 13, 14, 15, -1, -1, -1, -1, -1, -1, -1, -1, -1,
        -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1,
    ];
}
