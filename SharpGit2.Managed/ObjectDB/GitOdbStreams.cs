using System.Security.Cryptography;

using JetBrains.Annotations;

namespace SharpGit2.Managed.ObjectDB;

/// <summary>Whether a <see cref="GitOdbStream"/> reads or writes an object.</summary>
[Flags]
public enum GitOdbStreamType
{
    /// <summary>The stream reads an object.</summary>
    ReadOnly = 1,
    /// <summary>The stream writes an object.</summary>
    WriteOnly = 1 << 1,
    /// <summary>The stream reads and writes an object.</summary>
    ReadWrite = ReadOnly | WriteOnly
}

/// <summary>
/// A stream that reads from or writes to the <see cref="GitObjectDatabase"/>. Only reads or writes one object at a time.
/// </summary>
[PublicAPI]
public abstract class GitOdbStream : Stream
{
    /// <summary>The backend the stream reads from or writes to.</summary>
    public IGitObjectDatabaseBackend Backend { get; }
    private readonly GitOdbStreamType _streamMode;

    // Only exists for streams that are written to. Reading doesn't need to hash anything.
    private IncrementalHash? _hashContext;

    private bool _initialized;
    private bool _faulted;
    private bool _finalized;
    private bool _disposed;

    /// <summary>The object ID type of the object database. Only valid after the stream has been initialized by the object database.</summary>
    protected GitObjectIDType OidType { get; private set; }

    /// <summary>The type of the object being streamed. Only valid after the stream has been initialized by the object database.</summary>
    public GitObjectType ObjectType { get; private set; }

    /// <summary>The size the object was declared to have when the stream was opened.</summary>
    public long DeclaredSize { get; private set; }

    /// <summary>The number of bytes written to the stream so far.</summary>
    public long ReceivedBytes { get; private set; }

    /// <summary>The number of bytes read from the stream so far.</summary>
    public long BytesRead { get; private set; }

    /// <summary>Creates a stream; the object database initializes it before handing it out.</summary>
    /// <param name="backend">The backend the stream reads from or writes to.</param>
    /// <param name="type">Whether the stream reads or writes.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="type"/> is not a valid value.</exception>
    protected GitOdbStream(IGitObjectDatabaseBackend backend, GitOdbStreamType type)
    {
        if (!Enum.IsDefined(type))
        {
            throw new ArgumentOutOfRangeException(nameof(type));
        }

        this.Backend = backend;
        this._streamMode = type;
    }

    /// <summary>
    /// Called by the object database once the backend has created the stream, as only it knows the object type and
    /// the hashing algorithm. The hash of a git object covers a header (<c>"&lt;type&gt; &lt;size&gt;\0"</c>) ahead of the data,
    /// so it's started here, which ensures that no backend has to (or can forget to) do so.
    /// </summary>
    internal void PostInitialize(GitObjectType type, long declaredSize, GitObjectIDType oidType)
    {
        if (this._initialized)
        {
            throw new InvalidOperationException("This stream has already been initialized!");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(declaredSize);

        IncrementalHash? hash = null;

        if ((this._streamMode & GitOdbStreamType.WriteOnly) != 0)
        {
            Span<byte> header = stackalloc byte[32];
            int headerLength = GitObjectDatabase.FormatObjectHeader(header, declaredSize, type); // Also validates the type

            hash = IncrementalHash.CreateHash(oidType.GetHashAlgorithmName());
            hash.AppendData(header.Slice(0, headerLength));
        }

        this._hashContext = hash;
        this.ObjectType = type;
        this.DeclaredSize = declaredSize;
        this.OidType = oidType;
        this._initialized = true;
    }

    /// <inheritdoc/>
    public override bool CanRead => (this._streamMode & GitOdbStreamType.ReadOnly) != 0;
    /// <inheritdoc/>
    public sealed override bool CanSeek => false;
    /// <inheritdoc/>
    public override bool CanWrite => (this._streamMode & GitOdbStreamType.WriteOnly) != 0;

    /// <inheritdoc/>
    public override long Length => (this._streamMode & GitOdbStreamType.ReadOnly) != 0
        ? this.DeclaredSize
        : throw new NotSupportedException();

    /// <inheritdoc/>
    public sealed override int Read(byte[] buffer, int offset, int count)
    {
        return this.Read(buffer.AsSpan(offset, count));
    }

    /// <inheritdoc/>
    public sealed override int Read(Span<byte> buffer)
    {
        this.ThrowIfNotUsable(GitOdbStreamType.ReadOnly);

        long remaining = this.DeclaredSize - this.BytesRead;

        if (remaining == 0 || buffer.IsEmpty)
        {
            return 0;
        }

        // Never hand out more than what the object was declared to contain
        if (buffer.Length > remaining)
        {
            buffer = buffer.Slice(0, (int)remaining);
        }

        int read;
        try
        {
            read = this.ReadCore(buffer);
        }
        catch
        {
            this._faulted = true;
            throw;
        }

        if ((uint)read > (uint)buffer.Length)
        {
            this._faulted = true;
            throw new InvalidOperationException($"{nameof(this.ReadCore)}() reported reading more bytes than the buffer holds!");
        }

        if (read == 0)
        {
            this._faulted = true;
            throw new GitObjectDatabaseException(
                $"The object data ended after {this.BytesRead} bytes, but {this.DeclaredSize} bytes were declared!");
        }

        this.BytesRead += read;
        return read;
    }

    /// <summary>
    /// Reads from the underlying object data. The buffer is never larger than what is left of the declared size.
    /// </summary>
    /// <returns>The number of bytes read. Returning 0 before the declared size has been reached is an error.</returns>
    protected virtual int ReadCore(Span<byte> buffer)
    {
        throw new NotSupportedException($"{this.GetType().Name} does not support reading!");
    }

    /// <inheritdoc/>
    public sealed override Task<int> ReadAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken)
    {
        return this.ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    /// <inheritdoc/>
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<int>(cancellationToken);
        }

        try
        {
            return ValueTask.FromResult(this.Read(buffer.Span));
        }
        catch (Exception e)
        {
            return ValueTask.FromException<int>(e);
        }
    }

    /// <inheritdoc/>
    public sealed override void Write(byte[] buffer, int offset, int count)
    {
        this.Write(buffer.AsSpan(offset, count));
    }

    /// <inheritdoc/>
    public sealed override void Write(ReadOnlySpan<byte> buffer)
    {
        this.ThrowIfNotUsable(GitOdbStreamType.WriteOnly);

        if (this._finalized)
        {
            throw new InvalidOperationException("The write has already been finalized!");
        }

        if (buffer.Length > this.DeclaredSize - this.ReceivedBytes)
        {
            throw new InvalidOperationException(
                $"Writing {buffer.Length} more bytes would exceed the declared size of {this.DeclaredSize} bytes!");
        }

        if (buffer.IsEmpty)
        {
            return;
        }

        // The backend gets the data first, so that the hash never gets ahead of what was actually stored
        try
        {
            this.WriteCore(buffer);
        }
        catch
        {
            this._faulted = true;
            throw;
        }

        this.ReceivedBytes += buffer.Length;
        this._hashContext!.AppendData(buffer);
    }

    /// <summary>
    /// Stores the data into the underlying object storage. Hashing, and checking against the declared size, is done by the caller.
    /// </summary>
    protected virtual void WriteCore(ReadOnlySpan<byte> buffer)
    {
        throw new NotSupportedException($"{this.GetType().Name} does not support writing!");
    }

    /// <inheritdoc/>
    public sealed override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        return this.WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    /// <inheritdoc/>
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        try
        {
            this.Write(buffer.Span);
            return ValueTask.CompletedTask;
        }
        catch (Exception e)
        {
            return ValueTask.FromException(e);
        }
    }

    /// <inheritdoc/>
    public override void Flush()
    {
        throw new NotSupportedException();
    }

    /// <summary>
    /// Makes the written object permanent under the given ID, which has already been computed from, and verified against, the written data.
    /// </summary>
    internal virtual void FinalizeWriteInternal(in GitObjectID id)
    {
        throw new NotSupportedException($"{this.GetType().Name} does not support writing!");
    }

    /// <summary>
    /// Completes the write, making the object permanent in the object database.
    /// </summary>
    /// <returns>The ID of the object that was written.</returns>
    /// <exception cref="GitObjectDatabaseException">The amount of data written does not match the declared size.</exception>
    public GitObjectID FinalizeWrite()
    {
        this.ThrowIfNotUsable(GitOdbStreamType.WriteOnly);

        if (this._finalized)
        {
            throw new InvalidOperationException("The write has already been finalized!");
        }

        if (this.ReceivedBytes != this.DeclaredSize)
        {
            throw new GitObjectDatabaseException(
                $"Cannot finalize the write: {this.DeclaredSize} bytes were declared, but {this.ReceivedBytes} were written!");
        }

        Span<byte> hash = stackalloc byte[GitObjectID.MaxByteSize];
        int written = this._hashContext!.GetHashAndReset(hash);

        var id = new GitObjectID(this.OidType, hash.Slice(0, written));

        // The hash has been consumed, so the stream can't be finalized again even if the backend fails
        this._finalized = true;

        this.FinalizeWriteInternal(in id);

        return id;
    }

    private void ThrowIfNotUsable(GitOdbStreamType requiredMode)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        if ((this._streamMode & requiredMode) == 0)
        {
            throw new NotSupportedException(
                requiredMode == GitOdbStreamType.ReadOnly ? "This stream does not support reading!" : "This stream does not support writing!");
        }

        if (!this._initialized)
        {
            throw new InvalidOperationException("This stream has not been initialized by an object database!");
        }

        if (this._faulted)
        {
            throw new InvalidOperationException("A previous operation on this stream failed, so its contents can't be trusted!");
        }
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this._hashContext?.Dispose();
            this._hashContext = null;
        }

        this._disposed = true;

        base.Dispose(disposing);
    }

    // * * * * * * * * * * * * * * * * * * * * * * *
    // Actually not supported by this stream object
    // * * * * * * * * * * * * * * * * * * * * * * *

    /// <inheritdoc/>
    public sealed override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public sealed override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public sealed override void SetLength(long value)
    {
        throw new NotSupportedException();
    }
}