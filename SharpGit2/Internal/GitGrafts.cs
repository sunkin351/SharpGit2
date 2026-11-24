using System.Collections.Immutable;
using System.Diagnostics;
using System.Security.Cryptography;

namespace SharpGit2.Managed.Internal;

/// <summary>
/// A set of commit grafts: replacement parent lists for specific commits. Backs both <c>info/grafts</c> and the
/// <c>shallow</c> file (whose entries have no parents, making the listed commits roots).
/// </summary>
/// <remarks>
/// Lookups are lock-free and may run concurrently with <see cref="Refresh"/> and the other mutators. Every change
/// publishes a new dictionary that is never modified afterwards, so readers always see a complete, consistent set.
/// </remarks>
internal sealed class GitGrafts
{
    private static readonly Dictionary<GitObjectID, ImmutableArray<GitObjectID>> Empty = [];

    // Keys are commit object ID's, values are arrays of their parents commits.
    // Never mutated once published; replaced wholesale under `_writeLock`.
    private volatile Dictionary<GitObjectID, ImmutableArray<GitObjectID>> _commits = Empty;

    private readonly Lock _writeLock = new();

    /// <summary>
    /// Type of object ID's
    /// </summary>
    private readonly GitObjectIDType oid_type;

    /// <summary>
    /// The file the graft is loaded from, or <see langword="null"/> for an in-memory graft.
    /// </summary>
    private readonly string? Path;

    /// <summary>
    /// SHA256 checksum of the file contents last loaded. All zeroes when nothing has been loaded.
    /// </summary>
    private readonly byte[] PathChecksum = new byte[SHA256.HashSizeInBytes];

    internal GitGrafts(GitObjectIDType oidType, string? path)
    {
        this.oid_type = oidType;
        this.Path = path;
    }

    public static GitGrafts Open(string? path, GitObjectIDType oidType)
    {
        var ret = new GitGrafts(oidType, path);

        ret.Refresh();

        return ret;
    }

    /// <summary>
    /// Reloads the grafts from the backing file if its contents changed. A missing file means no grafts.
    /// </summary>
    /// <returns><see langword="true"/> if the set of grafts may have changed.</returns>
    /// <exception cref="InvalidDataException">
    /// The file is malformed. The set is left empty, and the next refresh tries again.
    /// </exception>
    public bool Refresh()
    {
        string? path = this.Path;

        if (path is null)
        {
            return false;
        }

        lock (this._writeLock)
        {
            Span<byte> newChecksum = stackalloc byte[SHA256.HashSizeInBytes];

            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read);

                int written = SHA256.HashData(stream, newChecksum);
                Debug.Assert(written == SHA256.HashSizeInBytes);

                // The hash algorithm used here may be cryptographic in nature, but our use of it is not.
                // Use of `System.Security.Cryptography.CryptographicOperations.FixedTimeEquals()` is unnecessary.
                if (newChecksum.SequenceEqual(this.PathChecksum))
                {
                    return false;
                }

                stream.Position = 0;

                using (var reader = new StreamReader(stream))
                {
                    this.ParseAndPublish(reader);
                }

                newChecksum.CopyTo(this.PathChecksum);
                return true;
            }
            catch (IOException e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                bool hadGrafts = this._commits.Count != 0;

                this._commits = Empty;

                // Forget the old contents, so the same file reappearing is loaded again.
                Array.Clear(this.PathChecksum);

                return hadGrafts;
            }
        }
    }

    /// <summary>
    /// Replaces the current grafts with those parsed from <paramref name="contents"/> (in the grafts file format).
    /// </summary>
    /// <exception cref="InvalidDataException">The contents are malformed. The set is left empty.</exception>
    internal void Parse(string contents)
    {
        lock (this._writeLock)
        {
            this.ParseAndPublish(new StringReader(contents));
        }
    }

    private void ParseAndPublish(TextReader reader)
    {
        try
        {
            this._commits = this.ParseContents(reader);
        }
        catch
        {
            this._commits = Empty;
            throw;
        }
    }

    private Dictionary<GitObjectID, ImmutableArray<GitObjectID>> ParseContents(TextReader reader)
    {
        var commits = new Dictionary<GitObjectID, ImmutableArray<GitObjectID>>();
        var parser = new Parser(reader);

        List<GitObjectID> parents = [];

        while (parser.CurrentLine is not null)
        {
            if (!parser.TryAdvanceOID(this.oid_type, out var graft_oid))
            {
                throw new InvalidDataException($"Invalid graft OID at line {parser.LineNumber}!");
            }

            while (!parser.TryAdvanceNewLine())
            {
                if (!parser.TryAdvanceExpected(" ") || !parser.TryAdvanceOID(this.oid_type, out var parent))
                {
                    throw new InvalidDataException($"Invalid parent OID at line {parser.LineNumber}!");
                }

                parents.Add(parent);
            }

            commits[graft_oid] = [.. parents]; // add or update
            parents.Clear();
        }

        return commits;
    }

    /// <summary>
    /// Adds a graft, replacing any existing graft for the same commit.
    /// </summary>
    internal void Add(in GitObjectID oid, ReadOnlySpan<GitObjectID> parents)
    {
        lock (this._writeLock)
        {
            var commits = new Dictionary<GitObjectID, ImmutableArray<GitObjectID>>(this._commits)
            {
                [oid] = [.. parents]
            };

            this._commits = commits;
        }
    }

    internal bool Remove(in GitObjectID oid)
    {
        lock (this._writeLock)
        {
            if (!this._commits.ContainsKey(oid))
            {
                return false;
            }

            var commits = new Dictionary<GitObjectID, ImmutableArray<GitObjectID>>(this._commits);
            commits.Remove(oid);

            this._commits = commits;
            return true;
        }
    }

    internal void Clear()
    {
        lock (this._writeLock)
        {
            this._commits = Empty;
        }
    }

    public bool TryGetParents(in GitObjectID oid, out ImmutableArray<GitObjectID> parents)
    {
        return this._commits.TryGetValue(oid, out parents);
    }

    /// <summary>
    /// A snapshot of the commits that have grafts.
    /// </summary>
    public GitObjectID[] ObjectIDs => [.. this._commits.Keys];

    public int Count => this._commits.Count;

    private sealed class Parser
    {
        private readonly TextReader _reader;
        public string? CurrentLine { get; private set; }
        public int LineNumber { get; private set; }

        private int _linePos = 0;

        public Parser(TextReader reader)
        {
            this._reader = reader ?? TextReader.Null;

            this.CurrentLine = this._reader.ReadLine();
            this.LineNumber = 1;
        }

        public void AdvanceLine()
        {
            // Naive implementation until proper buffering can be implemented.
            this.CurrentLine = this._reader.ReadLine();
            this.LineNumber += 1;
            this._linePos = 0;
        }

        public void AdvanceCharacters(int count)
        {
            this._linePos = Math.Min(this._linePos + count, this.CurrentLine?.Length ?? 0);
        }

        public bool TryAdvanceExpected(ReadOnlySpan<char> expected)
        {
            if (this.CurrentLine.AsSpan(this._linePos).StartsWith(expected))
            {
                this.AdvanceCharacters(expected.Length);
                return true;
            }

            return false;
        }

        public bool AdvanceWhitespace()
        {
            var ret = false;

            int pos = this._linePos;
            ReadOnlySpan<char> line = this.CurrentLine;

            while ((uint)pos < (uint)line.Length
                && char.IsWhiteSpace(line[pos]))
            {
                pos += 1;
                ret = true;
            }

            this._linePos = pos;
            return ret;
        }

        public bool TryAdvanceNewLine()
        {
            if (this._linePos < (this.CurrentLine?.Length ?? 0))
            {
                return false;
            }

            this.AdvanceLine();
            return true;
        }

        public long AdvanceDigit(int numberBase)
        {
            this.AdvanceWhitespace();

            if (Utilities.TryParseInt64(
                    this.CurrentLine.AsSpan(this._linePos),
                    out long value,
                    out int consumed,
                    numberBase))
            {
                this.AdvanceCharacters(consumed);
                return value;
            }

            throw new InvalidDataException("Failed to parse integer!");
        }

        public bool TryAdvanceOID(GitObjectIDType type, out GitObjectID oid)
        {
            int size = type switch
            {
                GitObjectIDType.SHA1 => SHA1.HashSizeInBytes,
                GitObjectIDType.SHA256 => SHA256.HashSizeInBytes,
                _ => throw new ArgumentOutOfRangeException(nameof(type))
            };

            // Convert to Nibble length.
            // Each character can only represent a nibble.
            size *= 2;

            var line = this.CurrentLine.AsSpan(this._linePos);

            if (line.Length >= size
                && GitObjectID.TryParsePrefix(line.Slice(0, size), out oid, out ushort nibbleLen, type)
                && nibbleLen == size)
            {
                this.AdvanceCharacters(size);
                return true;
            }

            oid = default;
            return false;
        }

        public bool TryPeek(bool skipWhitespace, out char c)
        {
            ReadOnlySpan<char> line = this.CurrentLine;
            line = line.Slice(this._linePos);

            if (skipWhitespace)
            {
                line = line.TrimStart();
            }

            if (!line.IsEmpty)
            {
                c = line[0];
                return true;
            }

            c = default;
            return false;
        }
    }
}