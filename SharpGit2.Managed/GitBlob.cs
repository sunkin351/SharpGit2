using System.Buffers;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

using CommunityToolkit.HighPerformance;

using JetBrains.Annotations;

using SharpGit2.Managed.Filter;

namespace SharpGit2.Managed;

/// <summary>
/// A blob object: the contents of a file (or the target of a symbolic link).
/// </summary>
/// <remarks>
/// Small blobs are held in memory; large ones (see <see cref="RequiresStreaming"/>) are read with <see cref="GetContentStream"/>.
/// </remarks>
[PublicAPI]
public sealed class GitBlob : GitObject
{
    private ImmutableArray<byte> data;

    internal GitBlob(in GitObjectID oid, GitRepository repository) : base(in oid, repository)
    {
    }

    /// <summary>The size of the contents in bytes, as stored (before any filter).</summary>
    public long RawSize { get; private set; }

    /// <summary>Whether the contents are too large to be held in memory, and are only available through <see cref="GetContentStream"/>.</summary>
    public bool RequiresStreaming { get; private set; }

    /// <summary>Gets the contents held in memory.</summary>
    /// <param name="span">The contents, as stored.</param>
    /// <returns><see langword="false"/> if the blob <see cref="RequiresStreaming"/>.</returns>
    public bool TryGetSpan(out ReadOnlySpan<byte> span)
    {
        if (this.RequiresStreaming || this.data.IsDefault)
        {
            span = default;
            return false;
        }

        span = this.data.AsSpan();
        return true;
    }

    /// <summary>Opens a stream over the contents, as stored (before any filter).</summary>
    /// <returns>A read-only stream, to be disposed by the caller.</returns>
    public Stream GetContentStream()
    {
        if (!this.data.IsDefault)
        {
            return new MemoryStream(ImmutableCollectionsMarshal.AsArray(this.data)!, false);
        }

        var stream = this.Repository.ObjectDatabase.OpenReadStream(in this.Oid, out var actualType);

        if (actualType != GitObjectType.Blob)
        {
            stream.Dispose();
            ThrowObjectTypeMismatch();
        }

        return stream;
    }

    /// <summary>
    /// Whether the blob looks binary: a NUL byte, or too many non-printable
    /// characters, in its first 8000 bytes.
    /// </summary>
    public bool IsBinary
    {
        get
        {
            const int cutoff = 8000;

            if (this.TryGetSpan(out var span))
            {
                return Utilities.IsBinaryData(span.Length > cutoff ? span[..cutoff] : span);
            }

            using var stream = this.GetContentStream();

            byte[] buffer = ArrayPool<byte>.Shared.Rent(cutoff);

            try
            {
                int read = stream.ReadAtLeast(buffer.AsSpan(0, cutoff), cutoff, throwOnEndOfStream: false);

                // The number of bytes that are checked for a NUL byte
                return Utilities.IsBinaryData(buffer.AsSpan(0, read));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="data"/> looks binary.
    /// </summary>
    public static bool IsBinaryData(ReadOnlySpan<byte> data) => Utilities.IsBinaryData(data);

    /// <summary>
    /// The blob's contents as they would be checked out to <paramref name="path"/>: the filters its attributes select
    /// (CRLF, ident, custom filters) applied in the work tree direction.
    /// </summary>
    /// <param name="path">The path of the file the blob is checked out to, relative to the work tree; it selects the
    /// attributes and need not exist.</param>
    /// <param name="output">Receives the filtered contents. Nothing is written for a binary blob when
    /// <see cref="GitBlobFilterFlags.CheckForBinary"/> is set (the output is left empty).</param>
    /// <param name="options">The options, or <see langword="null"/> for the defaults
    /// (<see cref="GitBlobFilterFlags.CheckForBinary"/>).</param>
    public void Filter(string path, IBufferWriter<byte> output, GitBlobFilterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(output);

        var flags = options?.Flags ?? GitBlobFilterFlags.CheckForBinary;

        if ((flags & GitBlobFilterFlags.CheckForBinary) != 0 && this.IsBinary)
        {
            return;
        }

        var filterOptions = default(GitFilterOptions);

        if ((flags & GitBlobFilterFlags.NoSystemAttributes) != 0)
        {
            filterOptions.Flags |= GitFilterFlags.NoSystemAttributes;
        }

        if ((flags & GitBlobFilterFlags.AttributesFromHead) != 0)
        {
            filterOptions.Flags |= GitFilterFlags.AttributesFromHead;
        }

        if ((flags & GitBlobFilterFlags.AttributesFromCommit) != 0)
        {
            filterOptions.Flags |= GitFilterFlags.AttributesFromCommit;
            filterOptions.AttributeCommitId = options!.AttributeCommitId;
        }

        var filters = GitFilterList.Load(this.Repository, this, path, GitFilterMode.ToWorktree, in filterOptions);

        if (filters != null)
        {
            filters.ApplyToBlob(this, output);
            return;
        }

        // Without any filters, the raw contents
        if (this.TryGetSpan(out var span))
        {
            output.Write(span);
            return;
        }

        using var source = this.GetContentStream();
        using var destination = output.AsStream();

        source.CopyTo(destination);
    }

    /// <summary>
    /// The blob's contents as they would be checked out to <paramref name="path"/>.
    /// See <see cref="Filter(string, IBufferWriter{byte}, GitBlobFilterOptions?)"/>.
    /// </summary>
    public byte[] Filter(string path, GitBlobFilterOptions? options = null)
    {
        var output = new ArrayBufferWriter<byte>();

        this.Filter(path, output, options);

        return output.WrittenSpan.ToArray();
    }

    /// <summary>
    /// The whole contents, read from the object database when the blob is too large
    /// to have been loaded.
    /// </summary>
    internal ReadOnlyMemory<byte> GetRawContent()
    {
        if (!this.data.IsDefault)
        {
            return ImmutableCollectionsMarshal.AsArray(this.data);
        }

        long expectedSize = this.RawSize;
        if ((ulong)expectedSize > (ulong)Array.MaxLength)
        {
            // A blob too large to fit in memory is reported as out of memory
            throw new OutOfMemoryException("blob contents too large to fit in memory");
        }

        using var stream = this.GetContentStream();

        var result = new byte[(int)(uint)expectedSize];

        stream.ReadExactly(result);

        // ReadExactly stops at the declared size: probe for the end so that a longer object is caught too
        byte throwAway = 0;
        if (stream.Read(new Span<byte>(ref throwAway)) != 0) // Default ReadByte() allocates a `new byte[1]` every time. Bypass that.
        {
            throw new GitObjectDatabaseException("The size of the object did not match the declared size!");
        }

        return result;
    }

    internal override void Parse(ReadOnlySpan<byte> data, GitObjectIDType oidType)
    {
        this.RawSize = data.Length;
        this.data = [.. data];
    }

    /// <inheritdoc/>
    protected override bool TryPeelInternal([NotNullWhen(true)] out GitObject? peeledObject)
    {
        peeledObject = null;
        return false;
    }

    internal void MustStream(long length)
    {
        this.RawSize = length;
        this.RequiresStreaming = true;
    }
}