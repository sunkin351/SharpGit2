using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

using JetBrains.Annotations;

using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed;

[PublicAPI]
public sealed class GitBlob : GitObject
{
    internal override GitObjectType ObjectType => GitObjectType.Blob;

    internal override int ObjectSize => this.data.IsDefaultOrEmpty ? 0 : this.data.Length;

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

    internal override void Parse(ReadOnlySpan<byte> data, GitObjectIDType oidType)
    {
        this.RawSize = data.Length;
        this.data = [.. data];
    }

    internal override void Parse(GitOdbObject obj, GitObjectIDType oidType)
    {
        Debug.Assert(!obj.RawObject.Data.IsDefault);
        Debug.Assert(obj.ObjectType == GitObjectType.Blob);

        this.data = obj.RawObject.Data;
        this.RawSize = this.data.Length;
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