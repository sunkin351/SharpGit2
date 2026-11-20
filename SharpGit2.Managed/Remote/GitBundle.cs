using System.Text;

namespace SharpGit2.Managed.Remote;

/// <summary>
/// The header of a bundle file: what it requires and what it offers.
/// </summary>
internal sealed class GitBundleHeader
{
    /// <summary>2 or 3.</summary>
    public int Version;

    public GitObjectIDType ObjectIdType = GitObjectIDType.SHA1;

    /// <summary>The commits the receiving repository must have (their comments aren't kept).</summary>
    public readonly List<GitObjectID> Prerequisites = [];

    /// <summary>The references, in header order.</summary>
    public readonly List<GitRemoteHead> References = [];

    /// <summary>The offset of the pack's first byte.</summary>
    public long PackOffset;

    /// <summary>
    /// Why the bundle can't be used, though it's well formed, or null.
    /// </summary>
    public string? UnsupportedReason;
}

/// <summary>
/// Parses the header of a bundle file.
/// </summary>
/// <remarks>
/// <para>
/// The <see cref="Stream"/> is borrowed: it's left open, and (if it can seek) positioned at the first byte of the pack.
/// </para>
/// <para>
/// A NUL byte is rejected where it makes a header line malformed (an object id, a reference name).
/// </para>
/// </remarks>
internal static class GitBundleParser
{
    internal const string SignatureV2 = "# v2 git bundle";
    internal const string SignatureV3 = "# v3 git bundle";

    private const int ReadChunk = 8192;
    internal const int HeaderLineMax = 1024 * 1024;

    private const string CapabilityObjectFormat = "object-format";
    private const string CapabilityFilter = "filter";

    /// <summary>The bytes read from the source and not yet consumed, and where they are in it.</summary>
    private sealed class Reader(Stream source)
    {
        private byte[] buffer = new byte[ReadChunk];
        private int start, end;
        private bool eof;

        /// <summary>The source offset of the first unconsumed byte.</summary>
        public long Offset;

        private int Count => this.end - this.start;

        private void Fill()
        {
            if (this.buffer.Length - this.end < ReadChunk)
            {
                if (this.start > 0)
                {
                    this.buffer.AsSpan(this.start, this.Count).CopyTo(this.buffer);
                    this.end -= this.start;
                    this.start = 0;
                }

                if (this.buffer.Length - this.end < ReadChunk)
                {
                    Array.Resize(ref this.buffer, Math.Max(this.buffer.Length * 2, this.end + ReadChunk));
                }
            }

            int read = source.Read(this.buffer, this.end, ReadChunk);

            if (read == 0)
            {
                this.eof = true;
                return;
            }

            this.end += read;
        }

        /// <summary>
        /// Reads one line, without its newline; null at a clean end of input.
        /// </summary>
        /// <exception cref="GitBundleException">The line is too long, truncated, or has a carriage return.</exception>
        public string? ReadLine(int maxLength)
        {
            int newline = -1;
            int scanOffset = 0;

            while (this.Count == scanOffset
                   || (newline = this.buffer.AsSpan(this.start + scanOffset, this.Count - scanOffset).IndexOf((byte)'\n')) < 0)
            {
                if (this.Count > maxLength)
                {
                    throw new GitBundleException("bundle header line is too long");
                }

                if (this.eof)
                {
                    if (this.Count == 0)
                    {
                        return null;
                    }

                    throw new GitBundleException("truncated bundle header");
                }

                scanOffset = this.Count;
                this.Fill();
            }

            int length = scanOffset + newline;

            if (length > maxLength)
            {
                throw new GitBundleException("bundle header line is too long");
            }

            var line = this.buffer.AsSpan(this.start, length);

            if (line.Contains((byte)'\r'))
            {
                throw new GitBundleException("invalid character in bundle header");
            }

            string text = Encoding.UTF8.GetString(line);

            this.start += length + 1;
            this.Offset += length + 1;

            return text;
        }
    }

    private static GitObjectID ParseObjectId(string line, int offset, GitObjectIDType type, out int end)
    {
        int hexSize = type.HexSize;

        if (line.Length - offset < hexSize || !GitObjectID.TryParse(line.AsSpan(offset, hexSize), out var id, type))
        {
            throw new GitBundleException("invalid object id in bundle header");
        }

        end = offset + hexSize;
        return id;
    }

    /// <summary>
    /// Parses the header of the bundle in <paramref name="source"/>.
    /// </summary>
    /// <returns>
    /// The header; when the bundle is well formed but can't be used, <see cref="GitBundleHeader.UnsupportedReason"/>
    /// says why (an unknown object format stops the parse there).
    /// </returns>
    /// <exception cref="GitBundleException">It isn't a bundle, or its header is malformed.</exception>
    /// <exception cref="IOException">Reading <paramref name="source"/> failed.</exception>
    public static GitBundleHeader Parse(Stream source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var reader = new Reader(source);
        var header = new GitBundleHeader();
        bool seenObjectFormat = false;

        string? line = reader.ReadLine(Math.Max(SignatureV2.Length, SignatureV3.Length));

        header.Version = line switch
        {
            SignatureV2 => 2,
            SignatureV3 => 3,
            _ => throw new GitBundleException("not a bundle")
        };

        while ((line = reader.ReadLine(HeaderLineMax)) != null)
        {
            if (line.Length == 0)
            {
                break;
            }

            if (line[0] == '@')
            {
                if (header.Version < 3)
                {
                    throw new GitBundleException("v2 bundles do not support capabilities");
                }

                if (header.References.Count > 0 || header.Prerequisites.Count > 0)
                {
                    throw new GitBundleException("bundle capability follows a reference");
                }

                // An object format we don't know fixes the width of every remaining id: nothing left to check
                if (!ParseCapability(header, line, ref seenObjectFormat))
                {
                    return header;
                }

                continue;
            }

            if (line[0] == '-')
            {
                if (header.References.Count > 0)
                {
                    throw new GitBundleException("bundle prerequisite follows a reference");
                }

                AddPrerequisite(header, line);
                continue;
            }

            AddReference(header, line);
        }

        if (line == null)
        {
            throw new GitBundleException("bundle header has no separator");
        }

        header.PackOffset = reader.Offset;

        if (source.CanSeek)
        {
            source.Seek(header.PackOffset, SeekOrigin.Begin);
        }

        return header;
    }

    /// <summary>
    /// Records the first unsupported condition but keeps parsing, so a probe can tell a real bundle it can't use from
    /// a file that isn't a bundle at all.
    /// </summary>
    private static void NoteUnsupported(GitBundleHeader header, string reason) => header.UnsupportedReason ??= reason;

    /// <summary>Parses one capability line of the bundle header, like <c>@name=value</c>.</summary>
    /// <returns>False when the parse has to stop (an unknown object format).</returns>
    private static bool ParseCapability(GitBundleHeader header, string line, ref bool seenObjectFormat)
    {
        // skip the leading '@'
        var capability = line.AsSpan(1);
        int equals = capability.IndexOf('=');
        var name = equals < 0 ? capability : capability[..equals];
        var value = equals < 0 ? default : capability[(equals + 1)..];

        if (name.IsEmpty)
        {
            throw new GitBundleException("malformed bundle capability");
        }

        if (name.SequenceEqual(CapabilityObjectFormat))
        {
            if (value.IsEmpty)
            {
                throw new GitBundleException("bundle capability 'object-format' has no value");
            }

            if (seenObjectFormat)
            {
                throw new GitBundleException("bundle declares 'object-format' more than once");
            }

            seenObjectFormat = true;

            switch (value)
            {
                case "sha1":
                    header.ObjectIdType = GitObjectIDType.SHA1;
                    return true;
                case "sha256":
                    header.ObjectIdType = GitObjectIDType.SHA256;
                    return true;
                default:
                    NoteUnsupported(header, $"unsupported bundle object format '{value}'");
                    return false;
            }
        }

        if (name.SequenceEqual(CapabilityFilter))
        {
            NoteUnsupported(header, "filtered bundles are not supported");
            return true;
        }

        NoteUnsupported(header, $"unsupported bundle capability '{capability}'");
        return true;
    }

    private static void AddPrerequisite(GitBundleHeader header, string line)
    {
        // skip the leading '-'
        var id = ParseObjectId(line, 1, header.ObjectIdType, out int rest);

        // Anything after the object id is a human-readable comment; ignore it
        if (rest < line.Length && line[rest] != ' ')
        {
            throw new GitBundleException("invalid prerequisite in bundle header");
        }

        header.Prerequisites.Add(id);
    }

    private static void AddReference(GitBundleHeader header, string line)
    {
        var id = ParseObjectId(line, 0, header.ObjectIdType, out int rest);

        if (rest >= line.Length || line[rest] != ' ' || rest + 1 == line.Length)
        {
            throw new GitBundleException("missing reference name in bundle header");
        }

        string name = line[(rest + 1)..];

        if (!GitReference.IsReferenceNameValid(name))
        {
            throw new GitBundleException($"invalid reference name '{name}' in bundle header");
        }

        header.References.Add(new GitRemoteHead { Oid = id, Name = name });
    }

    /// <summary>
    /// Checks that <paramref name="repository"/> has every commit the bundle requires.
    /// </summary>
    /// <exception cref="GitBundleException">A prerequisite is missing.</exception>
    public static void CheckPrerequisites(GitBundleHeader header, GitRepository repository)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(repository);

        if (header.Prerequisites.Count == 0)
        {
            return;
        }

        var odb = repository.ObjectDatabase;

        foreach (var id in header.Prerequisites)
        {
            if (!odb.TryReadHeader(in id, out _, out _))
            {
                throw new GitBundleException($"the bundle requires object {id}, which is missing from the repository");
            }
        }
    }
}
