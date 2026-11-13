using System.Diagnostics.CodeAnalysis;

using JetBrains.Annotations;

namespace SharpGit2.Managed.Diff;

/// <summary>
/// Options for a <see cref="GitHashSignature"/>.
/// </summary>
[Flags, PublicAPI]
public enum GitHashSignatureOptions
{
    /// <summary>All the data is used.</summary>
    Normal = 0,

    /// <summary>Whitespace (except newlines) is ignored.</summary>
    IgnoreWhitespace = 1 << 0,

    /// <summary>Carriage returns, and the whitespace at the start of lines, are ignored.</summary>
    SmartWhitespace = 1 << 1,

    /// <summary>Files too small for a meaningful signature are allowed.</summary>
    AllowSmallFiles = 1 << 2
}

/// <summary>
/// A similarity signature of some data, the default metric of rename detection.
/// </summary>
/// <remarks>
/// The data is split into runs (lines of at most 80 bytes), and the signature keeps the 127 smallest and the 127
/// largest hashes of the runs. Two signatures are compared by how many hashes they share.
/// <br/><br/>
/// Some quirks are kept on purpose, since they decide which files are found to be renames: when a heap is full, a
/// larger hash only removes the top of the heap (it isn't added), and a file is hashed in chunks of 4 KiB that each
/// end the current run.
/// </remarks>
[PublicAPI]
public sealed class GitHashSignature
{
    private const int Scale = 100;
    private const int MaxRun = 80;
    private const ulong HashStart = 0x012345678ABCDEF0;
    private const int HashShift = 5;
    private const int HeapSize = (1 << 7) - 1;
    private const int HeapMinSize = 4;
    private const int FileChunkSize = 0x1000;

    private readonly Heap mins = new(true);
    private readonly Heap maxs = new(false);
    private readonly GitHashSignatureOptions options;
    private long lines;

    private GitHashSignature(GitHashSignatureOptions options)
    {
        // At most one of these can be set
        if ((options & GitHashSignatureOptions.IgnoreWhitespace) != 0 && (options & GitHashSignatureOptions.SmartWhitespace) != 0)
        {
            throw new ArgumentException("only one whitespace option can be set", nameof(options));
        }

        this.options = options;
    }

    /// <summary>The options the signature was made with.</summary>
    public GitHashSignatureOptions Options => this.options;

    /// <summary>
    /// The signature of <paramref name="data"/>.
    /// </summary>
    /// <exception cref="GitException">
    /// The data is too small for a signature, without <see cref="GitHashSignatureOptions.AllowSmallFiles"/>.
    /// </exception>
    public static GitHashSignature Create(ReadOnlySpan<byte> data, GitHashSignatureOptions options = GitHashSignatureOptions.Normal)
    {
        if (!TryCreate(data, options, out var signature))
        {
            throw TooSmallError();
        }

        return signature;
    }

    /// <summary>
    /// <see cref="Create"/>, without throwing when the data is too small.
    /// </summary>
    internal static bool TryCreate(ReadOnlySpan<byte> data, GitHashSignatureOptions options, [NotNullWhen(true)] out GitHashSignature? signature)
    {
        signature = new GitHashSignature(options);
        bool useIgnores = signature.StartIgnores();

        signature.AddHashes(data, ref useIgnores);

        if (!signature.FinalizeHashes())
        {
            signature = null;
            return false;
        }

        return true;
    }

    /// <summary>
    /// The signature of the file at <paramref name="path"/>.
    /// </summary>
    /// <remarks>
    /// The file is read in chunks of 4 KiB, which each end the current run; so the signature of a file
    /// larger than that can differ from the signature of its contents from <see cref="Create"/>.
    /// </remarks>
    /// <exception cref="GitException">
    /// The file is too small for a signature, without <see cref="GitHashSignatureOptions.AllowSmallFiles"/>.
    /// </exception>
    public static GitHashSignature CreateFromFile(string path, GitHashSignatureOptions options = GitHashSignatureOptions.Normal)
    {
        if (!TryCreateFromFile(path, options, out var signature))
        {
            throw TooSmallError();
        }

        return signature;
    }

    /// <summary>
    /// <see cref="CreateFromFile"/>, without throwing when the file is too small.
    /// </summary>
    internal static bool TryCreateFromFile(string path, GitHashSignatureOptions options, [NotNullWhen(true)] out GitHashSignature? signature)
    {
        ArgumentNullException.ThrowIfNull(path);

        signature = new GitHashSignature(options);
        bool useIgnores = signature.StartIgnores();

        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1, FileOptions.SequentialScan))
        {
            var buffer = new byte[FileChunkSize];
            int read;

            while ((read = stream.Read(buffer)) > 0)
            {
                signature.AddHashes(buffer.AsSpan(0, read), ref useIgnores);
            }
        }

        if (!signature.FinalizeHashes())
        {
            signature = null;
            return false;
        }

        return true;
    }

    private static GitException TooSmallError() => new("file too small for similarity signature calculation");

    /// <summary>
    /// How similar two signatures are, from 0 (completely different) to 100 (the same).
    /// </summary>
    public static int Compare(GitHashSignature a, GitHashSignature b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        // Without hashes, each file is either empty or blank: they're similar when whitespace is ignored, and
        // otherwise only when both are empty
        if (a.mins.Size == 0 && b.mins.Size == 0)
        {
            return (a.lines == 0 && b.lines == 0) || (a.options & GitHashSignatureOptions.IgnoreWhitespace) != 0 ? Scale : 0;
        }

        // With fewer than the maximum number of hashes, both heaps have the same ones
        if (a.mins.Size < HeapSize)
        {
            return Heap.Compare(a.mins, b.mins);
        }

        return (Heap.Compare(a.mins, b.mins) + Heap.Compare(a.maxs, b.maxs)) / 2;
    }

    /// <summary>
    /// How similar this signature is to <paramref name="other"/>, from 0 to 100 (see <see cref="Compare"/>).
    /// </summary>
    public int CompareTo(GitHashSignature other) => Compare(this, other);

    private static bool IsSpaceNotNewline(byte c) => c is (byte)' ' or (byte)'\t' or (byte)'\f' or (byte)'\r' or (byte)'\v';

    // Whether whitespace is skipped at the start
    private bool StartIgnores()
        => (this.options & (GitHashSignatureOptions.IgnoreWhitespace | GitHashSignatureOptions.SmartWhitespace)) != 0;

    /// <summary>
    /// Adds the hashes of the data.
    /// </summary>
    /// <remarks>
    /// When whitespace runs to the end of the data, the byte after it is taken as 0 (as the NUL after an object's
    /// data, or a string's).
    /// </remarks>
    private void AddHashes(ReadOnlySpan<byte> data, ref bool useIgnores)
    {
        bool whitespaceOption = (this.options & (GitHashSignatureOptions.IgnoreWhitespace | GitHashSignatureOptions.SmartWhitespace)) != 0;
        bool smartWhitespace = (this.options & GitHashSignatureOptions.SmartWhitespace) != 0;

        int scan = 0;
        int end = data.Length;

        while (scan < end)
        {
            ulong state = HashStart;
            int length;

            for (length = 0; scan < end && length < MaxRun;)
            {
                byte ch = data[scan];

                if (useIgnores)
                {
                    while (scan < end && IsSpaceNotNewline(ch))
                    {
                        ++scan;
                        ch = scan < end ? data[scan] : (byte)0;
                    }
                }
                else if (whitespaceOption)
                {
                    while (scan < end && ch == '\r')
                    {
                        ++scan;
                        ch = scan < end ? data[scan] : (byte)0;
                    }
                }

                // Look at the next character to decide what to do
                if (smartWhitespace)
                {
                    useIgnores = ch == '\n';
                }

                if (scan >= end)
                {
                    break;
                }

                ++scan;

                // The end of a run
                if (ch is (byte)'\n' or 0)
                {
                    this.lines++;
                    break;
                }

                ++length;
                state = (state << HashShift) - state + ch;
            }

            if (length > 0)
            {
                this.mins.Insert((uint)state);
                this.maxs.Insert((uint)state);

                while (scan < end && data[scan] is (byte)'\n' or 0)
                {
                    ++scan;
                }
            }
        }
    }

    private bool FinalizeHashes()
    {
        if (this.mins.Size < HeapMinSize && (this.options & GitHashSignatureOptions.AllowSmallFiles) == 0)
        {
            return false;
        }

        this.mins.Sort();
        this.maxs.Sort();

        return true;
    }

    /// <summary>
    /// A heap of the smallest (<c>mins</c>) or the largest (<c>maxs</c>) hashes.
    /// </summary>
    private sealed class Heap(bool keepMinimums)
    {
        // The array is fixed size (and zeroed); sifting down can read the element just past the end of the heap
        private readonly uint[] values = new uint[HeapSize];

        public int Size { get; private set; }

        // The order of the heap: the top is the first to be pushed out
        private int Cmp(uint a, uint b)
            => keepMinimums
                ? (a > b ? -1 : a < b ? 1 : 0)
                : (a < b ? -1 : a > b ? 1 : 0);

        // The share of hashes in both sorted heaps
        public static int Compare(Heap a, Heap b)
        {
            int matches = 0;

            for (int i = 0, j = 0; i < a.Size && j < b.Size;)
            {
                int cmp = a.Cmp(a.values[i], b.values[j]);

                if (cmp < 0)
                {
                    ++i;
                }
                else if (cmp > 0)
                {
                    ++j;
                }
                else
                {
                    ++i;
                    ++j;
                    ++matches;
                }
            }

            return Scale * (matches * 2) / (a.Size + b.Size);
        }

        public void Insert(uint value)
        {
            if (this.Size < HeapSize)
            {
                // If the heap is not full, insert the new element
                this.values[this.Size++] = value;
                this.Up(this.Size - 1);
            }
            else if (this.Cmp(value, this.values[0]) > 0)
            {
                // If the heap is full, the top is popped if the new element should replace it, and the new element
                // isn't inserted
                this.Size--;
                this.values[0] = this.values[this.Size];
                this.Down(0);
            }
        }

        // Sorting is only needed at the end, for the comparison of signatures
        public void Sort() => this.values.AsSpan(0, this.Size).Sort(this.Cmp);

        private void Up(int el)
        {
            int parent = (el - 1) >> 1;

            while (el > 0 && this.Cmp(this.values[parent], this.values[el]) > 0)
            {
                (this.values[el], this.values[parent]) = (this.values[parent], this.values[el]);

                el = parent;
                parent = (el - 1) >> 1;
            }
        }

        private void Down(int el)
        {
            // 'el < Size / 2' tests if el is in the bottom row of the heap
            while (el < this.Size / 2)
            {
                int left = (el << 1) + 1;
                int right = (el << 1) + 2;

                uint v = this.values[el];
                uint lv = this.values[left];
                uint rv = this.values[right];

                if (this.Cmp(v, lv) < 0 && this.Cmp(v, rv) < 0)
                {
                    break;
                }

                int swap = this.Cmp(lv, rv) < 0 ? left : right;

                this.values[el] = this.values[swap];
                this.values[swap] = v;

                el = swap;
            }
        }
    }
}
