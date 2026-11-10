using System.Runtime.CompilerServices;

namespace SharpGit2.Managed.ObjectDB;

/// <summary>
/// An index of a delta base, used to create deltas against it. The method comes from git: blocks of the base are
/// indexed by a Rabin fingerprint, and the target is scanned with a rolling fingerprint to find copies.
/// </summary>
internal sealed class GitDeltaIndex
{
    // Maximum number of hash entries kept in one hash bucket
    private const int HashLimit = 64;

    private const int RabinShift = 23;
    private const int RabinWindow = 16;

    // The largest size of any opcode sequence: the initial header, plus the rabin window, plus the biggest copy
    private const int MaxOpSize = 5 + 5 + 1 + RabinWindow + 7;

    private static ReadOnlySpan<uint> T =>
    [
        0x00000000, 0xab59b4d1, 0x56b369a2, 0xfdeadd73, 0x063f6795, 0xad66d344,
        0x508c0e37, 0xfbd5bae6, 0x0c7ecf2a, 0xa7277bfb, 0x5acda688, 0xf1941259,
        0x0a41a8bf, 0xa1181c6e, 0x5cf2c11d, 0xf7ab75cc, 0x18fd9e54, 0xb3a42a85,
        0x4e4ef7f6, 0xe5174327, 0x1ec2f9c1, 0xb59b4d10, 0x48719063, 0xe32824b2,
        0x1483517e, 0xbfdae5af, 0x423038dc, 0xe9698c0d, 0x12bc36eb, 0xb9e5823a,
        0x440f5f49, 0xef56eb98, 0x31fb3ca8, 0x9aa28879, 0x6748550a, 0xcc11e1db,
        0x37c45b3d, 0x9c9defec, 0x6177329f, 0xca2e864e, 0x3d85f382, 0x96dc4753,
        0x6b369a20, 0xc06f2ef1, 0x3bba9417, 0x90e320c6, 0x6d09fdb5, 0xc6504964,
        0x2906a2fc, 0x825f162d, 0x7fb5cb5e, 0xd4ec7f8f, 0x2f39c569, 0x846071b8,
        0x798aaccb, 0xd2d3181a, 0x25786dd6, 0x8e21d907, 0x73cb0474, 0xd892b0a5,
        0x23470a43, 0x881ebe92, 0x75f463e1, 0xdeadd730, 0x63f67950, 0xc8afcd81,
        0x354510f2, 0x9e1ca423, 0x65c91ec5, 0xce90aa14, 0x337a7767, 0x9823c3b6,
        0x6f88b67a, 0xc4d102ab, 0x393bdfd8, 0x92626b09, 0x69b7d1ef, 0xc2ee653e,
        0x3f04b84d, 0x945d0c9c, 0x7b0be704, 0xd05253d5, 0x2db88ea6, 0x86e13a77,
        0x7d348091, 0xd66d3440, 0x2b87e933, 0x80de5de2, 0x7775282e, 0xdc2c9cff,
        0x21c6418c, 0x8a9ff55d, 0x714a4fbb, 0xda13fb6a, 0x27f92619, 0x8ca092c8,
        0x520d45f8, 0xf954f129, 0x04be2c5a, 0xafe7988b, 0x5432226d, 0xff6b96bc,
        0x02814bcf, 0xa9d8ff1e, 0x5e738ad2, 0xf52a3e03, 0x08c0e370, 0xa39957a1,
        0x584ced47, 0xf3155996, 0x0eff84e5, 0xa5a63034, 0x4af0dbac, 0xe1a96f7d,
        0x1c43b20e, 0xb71a06df, 0x4ccfbc39, 0xe79608e8, 0x1a7cd59b, 0xb125614a,
        0x468e1486, 0xedd7a057, 0x103d7d24, 0xbb64c9f5, 0x40b17313, 0xebe8c7c2,
        0x16021ab1, 0xbd5bae60, 0x6cb54671, 0xc7ecf2a0, 0x3a062fd3, 0x915f9b02,
        0x6a8a21e4, 0xc1d39535, 0x3c394846, 0x9760fc97, 0x60cb895b, 0xcb923d8a,
        0x3678e0f9, 0x9d215428, 0x66f4eece, 0xcdad5a1f, 0x3047876c, 0x9b1e33bd,
        0x7448d825, 0xdf116cf4, 0x22fbb187, 0x89a20556, 0x7277bfb0, 0xd92e0b61,
        0x24c4d612, 0x8f9d62c3, 0x7836170f, 0xd36fa3de, 0x2e857ead, 0x85dcca7c,
        0x7e09709a, 0xd550c44b, 0x28ba1938, 0x83e3ade9, 0x5d4e7ad9, 0xf617ce08,
        0x0bfd137b, 0xa0a4a7aa, 0x5b711d4c, 0xf028a99d, 0x0dc274ee, 0xa69bc03f,
        0x5130b5f3, 0xfa690122, 0x0783dc51, 0xacda6880, 0x570fd266, 0xfc5666b7,
        0x01bcbbc4, 0xaae50f15, 0x45b3e48d, 0xeeea505c, 0x13008d2f, 0xb85939fe,
        0x438c8318, 0xe8d537c9, 0x153feaba, 0xbe665e6b, 0x49cd2ba7, 0xe2949f76,
        0x1f7e4205, 0xb427f6d4, 0x4ff24c32, 0xe4abf8e3, 0x19412590, 0xb2189141,
        0x0f433f21, 0xa41a8bf0, 0x59f05683, 0xf2a9e252, 0x097c58b4, 0xa225ec65,
        0x5fcf3116, 0xf49685c7, 0x033df00b, 0xa86444da, 0x558e99a9, 0xfed72d78,
        0x0502979e, 0xae5b234f, 0x53b1fe3c, 0xf8e84aed, 0x17bea175, 0xbce715a4,
        0x410dc8d7, 0xea547c06, 0x1181c6e0, 0xbad87231, 0x4732af42, 0xec6b1b93,
        0x1bc06e5f, 0xb099da8e, 0x4d7307fd, 0xe62ab32c, 0x1dff09ca, 0xb6a6bd1b,
        0x4b4c6068, 0xe015d4b9, 0x3eb80389, 0x95e1b758, 0x680b6a2b, 0xc352defa,
        0x3887641c, 0x93ded0cd, 0x6e340dbe, 0xc56db96f, 0x32c6cca3, 0x999f7872,
        0x6475a501, 0xcf2c11d0, 0x34f9ab36, 0x9fa01fe7, 0x624ac294, 0xc9137645,
        0x26459ddd, 0x8d1c290c, 0x70f6f47f, 0xdbaf40ae, 0x207afa48, 0x8b234e99,
        0x76c993ea, 0xdd90273b, 0x2a3b52f7, 0x8162e626, 0x7c883b55, 0xd7d18f84,
        0x2c043562, 0x875d81b3, 0x7ab75cc0, 0xd1eee811,
    ];

    private static ReadOnlySpan<uint> U =>
    [
        0x00000000, 0x7eb5200d, 0x5633f4cb, 0x2886d4c6, 0x073e5d47, 0x798b7d4a,
        0x510da98c, 0x2fb88981, 0x0e7cba8e, 0x70c99a83, 0x584f4e45, 0x26fa6e48,
        0x0942e7c9, 0x77f7c7c4, 0x5f711302, 0x21c4330f, 0x1cf9751c, 0x624c5511,
        0x4aca81d7, 0x347fa1da, 0x1bc7285b, 0x65720856, 0x4df4dc90, 0x3341fc9d,
        0x1285cf92, 0x6c30ef9f, 0x44b63b59, 0x3a031b54, 0x15bb92d5, 0x6b0eb2d8,
        0x4388661e, 0x3d3d4613, 0x39f2ea38, 0x4747ca35, 0x6fc11ef3, 0x11743efe,
        0x3eccb77f, 0x40799772, 0x68ff43b4, 0x164a63b9, 0x378e50b6, 0x493b70bb,
        0x61bda47d, 0x1f088470, 0x30b00df1, 0x4e052dfc, 0x6683f93a, 0x1836d937,
        0x250b9f24, 0x5bbebf29, 0x73386bef, 0x0d8d4be2, 0x2235c263, 0x5c80e26e,
        0x740636a8, 0x0ab316a5, 0x2b7725aa, 0x55c205a7, 0x7d44d161, 0x03f1f16c,
        0x2c4978ed, 0x52fc58e0, 0x7a7a8c26, 0x04cfac2b, 0x73e5d470, 0x0d50f47d,
        0x25d620bb, 0x5b6300b6, 0x74db8937, 0x0a6ea93a, 0x22e87dfc, 0x5c5d5df1,
        0x7d996efe, 0x032c4ef3, 0x2baa9a35, 0x551fba38, 0x7aa733b9, 0x041213b4,
        0x2c94c772, 0x5221e77f, 0x6f1ca16c, 0x11a98161, 0x392f55a7, 0x479a75aa,
        0x6822fc2b, 0x1697dc26, 0x3e1108e0, 0x40a428ed, 0x61601be2, 0x1fd53bef,
        0x3753ef29, 0x49e6cf24, 0x665e46a5, 0x18eb66a8, 0x306db26e, 0x4ed89263,
        0x4a173e48, 0x34a21e45, 0x1c24ca83, 0x6291ea8e, 0x4d29630f, 0x339c4302,
        0x1b1a97c4, 0x65afb7c9, 0x446b84c6, 0x3adea4cb, 0x1258700d, 0x6ced5000,
        0x4355d981, 0x3de0f98c, 0x15662d4a, 0x6bd30d47, 0x56ee4b54, 0x285b6b59,
        0x00ddbf9f, 0x7e689f92, 0x51d01613, 0x2f65361e, 0x07e3e2d8, 0x7956c2d5,
        0x5892f1da, 0x2627d1d7, 0x0ea10511, 0x7014251c, 0x5facac9d, 0x21198c90,
        0x099f5856, 0x772a785b, 0x4c921c31, 0x32273c3c, 0x1aa1e8fa, 0x6414c8f7,
        0x4bac4176, 0x3519617b, 0x1d9fb5bd, 0x632a95b0, 0x42eea6bf, 0x3c5b86b2,
        0x14dd5274, 0x6a687279, 0x45d0fbf8, 0x3b65dbf5, 0x13e30f33, 0x6d562f3e,
        0x506b692d, 0x2ede4920, 0x06589de6, 0x78edbdeb, 0x5755346a, 0x29e01467,
        0x0166c0a1, 0x7fd3e0ac, 0x5e17d3a3, 0x20a2f3ae, 0x08242768, 0x76910765,
        0x59298ee4, 0x279caee9, 0x0f1a7a2f, 0x71af5a22, 0x7560f609, 0x0bd5d604,
        0x235302c2, 0x5de622cf, 0x725eab4e, 0x0ceb8b43, 0x246d5f85, 0x5ad87f88,
        0x7b1c4c87, 0x05a96c8a, 0x2d2fb84c, 0x539a9841, 0x7c2211c0, 0x029731cd,
        0x2a11e50b, 0x54a4c506, 0x69998315, 0x172ca318, 0x3faa77de, 0x411f57d3,
        0x6ea7de52, 0x1012fe5f, 0x38942a99, 0x46210a94, 0x67e5399b, 0x19501996,
        0x31d6cd50, 0x4f63ed5d, 0x60db64dc, 0x1e6e44d1, 0x36e89017, 0x485db01a,
        0x3f77c841, 0x41c2e84c, 0x69443c8a, 0x17f11c87, 0x38499506, 0x46fcb50b,
        0x6e7a61cd, 0x10cf41c0, 0x310b72cf, 0x4fbe52c2, 0x67388604, 0x198da609,
        0x36352f88, 0x48800f85, 0x6006db43, 0x1eb3fb4e, 0x238ebd5d, 0x5d3b9d50,
        0x75bd4996, 0x0b08699b, 0x24b0e01a, 0x5a05c017, 0x728314d1, 0x0c3634dc,
        0x2df207d3, 0x534727de, 0x7bc1f318, 0x0574d315, 0x2acc5a94, 0x54797a99,
        0x7cffae5f, 0x024a8e52, 0x06852279, 0x78300274, 0x50b6d6b2, 0x2e03f6bf,
        0x01bb7f3e, 0x7f0e5f33, 0x57888bf5, 0x293dabf8, 0x08f998f7, 0x764cb8fa,
        0x5eca6c3c, 0x207f4c31, 0x0fc7c5b0, 0x7172e5bd, 0x59f4317b, 0x27411176,
        0x1a7c5765, 0x64c97768, 0x4c4fa3ae, 0x32fa83a3, 0x1d420a22, 0x63f72a2f,
        0x4b71fee9, 0x35c4dee4, 0x1400edeb, 0x6ab5cde6, 0x42331920, 0x3c86392d,
        0x133eb0ac, 0x6d8b90a1, 0x450d4467, 0x3bb8646a,
    ];

    private readonly byte[] source;
    private readonly uint hashMask;

    // The hash buckets: the first entry of each, or -1
    private readonly int[] hash;

    // The entries: where the block after the indexed one starts in the source, its fingerprint and the next entry
    // of the bucket (or -1)
    private readonly int[] entryPointer;
    private readonly uint[] entryValue;
    private readonly int[] entryNext;

    private GitDeltaIndex(byte[] source, uint hashMask, int[] hash, int[] entryPointer, uint[] entryValue, int[] entryNext, long memorySize)
    {
        this.source = source;
        this.hashMask = hashMask;
        this.hash = hash;
        this.entryPointer = entryPointer;
        this.entryValue = entryValue;
        this.entryNext = entryNext;
        this.MemorySize = memorySize;
    }

    /// <summary>The memory the index takes.</summary>
    public long MemorySize { get; }

    /// <summary>
    /// The size of the indexed base.
    /// </summary>
    public int SourceSize => this.source.Length;

    /// <summary>
    /// Indexes <paramref name="source"/>, which must not change while the index is used. Returns null for an empty
    /// buffer.
    /// </summary>
    public static GitDeltaIndex? Create(byte[] source)
    {
        ArgumentNullException.ThrowIfNull(source);

        int bufferSize = source.Length;

        if (bufferSize == 0)
        {
            return null;
        }

        // Determine the index hash size. Indexing skips the first byte, which lets CreateDelta optimize the rabin
        // polynomial initialization.
        uint entries = (uint)(bufferSize - 1) / RabinWindow;

        uint hashSize = entries / 4;
        int i;
        for (i = 4; i < 31 && (1u << i) < hashSize; i++)
        {
        }

        hashSize = 1u << i;
        uint hashMask = hashSize - 1;

        var hash = new int[hashSize];
        hash.AsSpan().Fill(-1);

        var entryPointer = new int[entries];
        var entryValue = new uint[entries];
        var entryNext = new int[entries];

        // An array to count hash entries
        var hashCount = new uint[hashSize];

        var t = T;

        // Then populate the index
        uint previousValue = ~0u;
        int count = 0;

        for (long data = (long)entries * RabinWindow - RabinWindow; data >= 0; data -= RabinWindow)
        {
            uint value = 0;

            for (int j = 1; j <= RabinWindow; j++)
            {
                value = ((value << 8) | source[data + j]) ^ t[(int)(value >> RabinShift)];
            }

            if (value == previousValue)
            {
                // Keep the lowest of consecutive identical blocks
                entryPointer[count - 1] = (int)data + RabinWindow;
            }
            else
            {
                previousValue = value;
                uint bucket = value & hashMask;

                entryPointer[count] = (int)data + RabinWindow;
                entryValue[count] = value;
                entryNext[count] = hash[bucket];
                hash[bucket] = count++;
                hashCount[bucket]++;
            }
        }

        // Limit the number of entries in one hash bucket. This guards against pathological data sets whose hash
        // distribution is so poor that most entries land in the same bucket, which would make the search O(m*n) (m and n
        // being the sizes of the reference and target buffers).
        //
        // No bucket may have more entries than the search is willing to test. Longer buckets are culled uniformly, so the
        // remaining entries still cover the reference buffer well.
        for (uint bucket = 0; bucket < hashSize; bucket++)
        {
            if (hashCount[bucket] < HashLimit)
            {
                continue;
            }

            int entry = hash[bucket];

            do
            {
                int keep = entry;
                int skip = (int)(hashCount[bucket] / HashLimit / 2);

                do
                {
                    entry = entryNext[entry];
                }
                while (--skip != 0 && entry != -1);

                entryNext[keep] = entry;
            }
            while (entry != -1);
        }

        // Layout: the index header, the entries (pointer, value, next) and the bucket pointers
        long memorySize = 32 + (long)entries * 24 + (long)hashSize * 8;

        return new GitDeltaIndex(source, hashMask, hash, entryPointer, entryValue, entryNext, memorySize);
    }

    /// <summary>
    /// Creates a delta that turns the indexed base into <paramref name="target"/>. Returns null when the target is
    /// empty, or when the delta would be larger than <paramref name="maxSize"/> (0 for no limit).
    /// </summary>
    public byte[]? CreateDelta(ReadOnlySpan<byte> target, long maxSize)
    {
        if (target.IsEmpty)
        {
            return null;
        }

        if (maxSize > uint.MaxValue - MaxOpSize - 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxSize), "buffer sizes too large for delta processing");
        }

        var t = T;
        var u = U;
        var reference = this.source;
        int referenceTop = reference.Length;
        int top = target.Length;

        long bufferSize = 8192;

        if (maxSize != 0 && bufferSize >= maxSize)
        {
            bufferSize = maxSize + MaxOpSize + 1;
        }

        var buffer = new byte[bufferSize];
        int position = 0;

        // Store reference buffer size
        position = WriteSize(buffer, position, (uint)reference.Length);

        // Store target buffer size
        position = WriteSize(buffer, position, (uint)target.Length);

        int data = 0;

        position++;
        uint value = 0;
        int i;

        for (i = 0; i < RabinWindow && data < top; i++, data++)
        {
            buffer[position++] = target[data];
            value = ((value << 8) | target[data]) ^ t[(int)(value >> RabinShift)];
        }

        int insertCount = i;

        uint matchOffset = 0;
        uint matchSize = 0;

        while (data < top)
        {
            if (matchSize < 4096)
            {
                value ^= u[target[data - RabinWindow]];
                value = ((value << 8) | target[data]) ^ t[(int)(value >> RabinShift)];

                for (int entry = this.hash[value & this.hashMask]; entry != -1; entry = this.entryNext[entry])
                {
                    int referencePointer = this.entryPointer[entry];
                    int sourcePointer = data;
                    uint referenceSize = (uint)(referenceTop - referencePointer);

                    if (this.entryValue[entry] != value)
                    {
                        continue;
                    }

                    if (referenceSize > (uint)(top - sourcePointer))
                    {
                        referenceSize = (uint)(top - sourcePointer);
                    }

                    if (referenceSize <= matchSize)
                    {
                        break;
                    }

                    int matched = referencePointer;

                    while (referenceSize-- > 0 && target[sourcePointer++] == reference[matched])
                    {
                        matched++;
                    }

                    if (matchSize < (uint)(matched - referencePointer))
                    {
                        // This is our best match so far
                        matchSize = (uint)(matched - referencePointer);
                        matchOffset = (uint)referencePointer;

                        // Good enough
                        if (matchSize >= 4096)
                        {
                            break;
                        }
                    }
                }
            }

            if (matchSize < 4)
            {
                if (insertCount == 0)
                {
                    position++;
                }

                buffer[position++] = target[data++];
                insertCount++;

                if (insertCount == 0x7f)
                {
                    buffer[position - insertCount - 1] = (byte)insertCount;
                    insertCount = 0;
                }

                matchSize = 0;
            }
            else
            {
                if (insertCount != 0)
                {
                    while (matchOffset != 0 && reference[matchOffset - 1] == target[data - 1])
                    {
                        // We can match one byte back
                        matchSize++;
                        matchOffset--;
                        data--;
                        position--;

                        if (--insertCount != 0)
                        {
                            continue;
                        }

                        position--; // Remove count slot
                        insertCount--; // Make it -1
                        break;
                    }

                    buffer[position - insertCount - 1] = (byte)insertCount;
                    insertCount = 0;
                }

                // A copy opcode is limited to 64 KB in pack v2
                uint left = matchSize < 0x10000 ? 0 : matchSize - 0x10000;
                matchSize -= left;

                int op = position++;
                uint command = 0x80;

                if ((matchOffset & 0x000000ff) != 0)
                {
                    buffer[position++] = (byte)matchOffset;
                    command |= 0x01;
                }

                if ((matchOffset & 0x0000ff00) != 0)
                {
                    buffer[position++] = (byte)(matchOffset >> 8);
                    command |= 0x02;
                }

                if ((matchOffset & 0x00ff0000) != 0)
                {
                    buffer[position++] = (byte)(matchOffset >> 16);
                    command |= 0x04;
                }

                if ((matchOffset & 0xff000000) != 0)
                {
                    buffer[position++] = (byte)(matchOffset >> 24);
                    command |= 0x08;
                }

                if ((matchSize & 0x00ff) != 0)
                {
                    buffer[position++] = (byte)matchSize;
                    command |= 0x10;
                }

                if ((matchSize & 0xff00) != 0)
                {
                    buffer[position++] = (byte)(matchSize >> 8);
                    command |= 0x20;
                }

                buffer[op] = (byte)command;

                data += (int)matchSize;
                matchOffset += matchSize;
                matchSize = left;

                if (matchSize < 4096)
                {
                    value = 0;

                    for (int j = -RabinWindow; j < 0; j++)
                    {
                        value = ((value << 8) | target[data + j]) ^ t[(int)(value >> RabinShift)];
                    }
                }
            }

            if (position >= bufferSize - MaxOpSize)
            {
                bufferSize = bufferSize * 3 / 2;

                if (maxSize != 0 && bufferSize >= maxSize)
                {
                    bufferSize = maxSize + MaxOpSize + 1;
                }

                if (maxSize != 0 && position > maxSize)
                {
                    break;
                }

                Array.Resize(ref buffer, (int)bufferSize);
            }
        }

        if (insertCount != 0)
        {
            buffer[position - insertCount - 1] = (byte)insertCount;
        }

        if (maxSize != 0 && position > maxSize)
        {
            // The delta would be larger than the maximum size
            return null;
        }

        return buffer.AsSpan(0, position).ToArray();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WriteSize(byte[] buffer, int position, uint size)
    {
        while (size >= 0x80)
        {
            buffer[position++] = (byte)(size | 0x80);
            size >>= 7;
        }

        buffer[position++] = (byte)size;

        return position;
    }

    /// <summary>Creates a delta from <paramref name="baseData"/> to <paramref name="target"/>.</summary>
    public static byte[]? Create(byte[] baseData, ReadOnlySpan<byte> target, long maxSize)
    {
        var index = Create(baseData);

        return index?.CreateDelta(target, maxSize);
    }
}
