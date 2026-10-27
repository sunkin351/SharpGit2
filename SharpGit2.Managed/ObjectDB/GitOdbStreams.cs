using System.Security.Cryptography;

using JetBrains.Annotations;

namespace SharpGit2.Managed.ObjectDB;

[Flags]
public enum GitOdbStreamType
{
    ReadOnly = 1,
    WriteOnly = 1 << 1,
    ReadWrite = ReadOnly | WriteOnly
}

/// <summary>
/// A stream that reads from or writes to the <see cref="GitObjectDatabase"/>. Only reads or writes one object at a time.
/// </summary>
[PublicAPI]
public abstract class GitOdbStream : Stream
{
    public IGitObjectDatabaseBackend Backend { get; }
    private readonly GitOdbStreamType _streamMode;
    protected IncrementalHash? HashContext { get; private set; }
    protected GitObjectIDType OidType { get; private set; }

    public long DeclaredSize { get; private set; }
    public long ReceivedBytes { get; protected set; }


    protected GitOdbStream(IGitObjectDatabaseBackend backend, GitOdbStreamType type)
    {
        if (!Enum.IsDefined(type))
        {
            throw new ArgumentOutOfRangeException(nameof(type));
        }

        this.Backend = backend;
        this._streamMode = type;
    }

    internal void PostInitialize(IncrementalHash hash, long declaredSize, GitObjectIDType oidType)
    {
        ArgumentNullException.ThrowIfNull(hash);
        ArgumentOutOfRangeException.ThrowIfNegative(declaredSize);
        ArgumentOutOfRangeException.ThrowIfNotEqual(hash.HashLengthInBytes, oidType.HashSize);

        this.HashContext = hash;
        this.DeclaredSize = declaredSize;
        this.OidType = oidType;
    }

    public override bool CanRead => (this._streamMode & GitOdbStreamType.ReadOnly) != 0;
    public sealed override bool CanSeek => false;
    public override bool CanWrite => (this._streamMode & GitOdbStreamType.WriteOnly) != 0;

    public override long Length => (this._streamMode & GitOdbStreamType.ReadOnly) != 0
        ? this.DeclaredSize
        : throw new NotSupportedException();

    public sealed override int Read(byte[] buffer, int offset, int count)
    {
        return this.Read(buffer.AsSpan(offset, count));
    }

    public override int Read(Span<byte> buffer)
    {
        if (!this.CanRead)
        {
            throw new InvalidOperationException();
        }

        throw new NotImplementedException($"{nameof(GitOdbStream)}.{nameof(Read)}(Span<byte>) was not implemented by this stream object!");
    }

    public sealed override Task<int> ReadAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken)
    {
        return this.ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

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

    public sealed override void Write(byte[] buffer, int offset, int count)
    {
        this.Write(buffer.AsSpan(offset, count));
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (!this.CanWrite || this.HashContext == null)
        {
            throw new InvalidOperationException();
        }

        throw new NotImplementedException($"{nameof(GitOdbStream)}.{nameof(Write)}(ReadOnlySpan<byte>) was not implemented by this stream object!");
    }

    public sealed override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        return this.WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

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

    public override void Flush()
    {
        throw new NotSupportedException();
    }

    internal virtual void FinalizeWriteInternal(in GitObjectID id)
    {
        throw new NotSupportedException();
    }

    public GitObjectID FinalizeWrite()
    {
        throw new NotImplementedException();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.HashContext?.Dispose();
        }
    }

    // * * * * * * * * * * * * * * * * * * * * * * *
    // Actually not supported by this stream object
    // * * * * * * * * * * * * * * * * * * * * * * *

    public sealed override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public sealed override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    public sealed override void SetLength(long value)
    {
        throw new NotSupportedException();
    }
}