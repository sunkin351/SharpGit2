using System.Security.Cryptography;

namespace SharpGit2.Managed.ObjectDB;


public class GitOdbWriteStream : GitWriteStream
{
    private IGitObjectDatabaseBackend Backend;
    private long DeclaredSize, ReceivedBytes;
    private IncrementalHash? HashContext;
    private GitObjectIDType OidType;
    
    public override void Flush()
    {
        throw new NotImplementedException();
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        this.Write(buffer.AsSpan(offset, count));
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        
    }

    public GitObjectID FinalizeWrite()
    {
        throw new NotImplementedException();
    }
}

[Flags]
public enum GitOdbStreamType
{
    ReadOnly = 1 << 1,
    WriteOnly = 1 << 2,
    ReadWrite = ReadOnly | WriteOnly
}

public abstract class GitOdbStream : Stream
{
    public GitOdbStream(GitOdbStreamType type)
    {
        
    }
    
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;

    public override long Length => throw new NotImplementedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }
    
    public override void Flush()
    {
        throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        return this.Read(buffer.AsSpan(offset, count));
    }

    public override int Read(Span<byte> buffer)
    {
        throw new NotImplementedException();
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    public override void SetLength(long value)
    {
        throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        throw new NotSupportedException();
    }
}