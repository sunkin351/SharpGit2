using System.Buffers;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

using JetBrains.Annotations;

namespace SharpGit2.Managed;

[PublicAPI]
public sealed class GitBlob : GitObject
{
    private ImmutableArray<byte> data;

    internal GitBlob(in GitObjectID oid, GitRepository repository) : base(in oid, repository)
    {
    }

    public long RawSize { get; private set; }

    public bool RequiresStreaming { get; private set; }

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