using System.Buffers;
using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.IO.Enumeration;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.ObjectDB.Backends.Loose;

internal sealed class GitOdbLooseBackend : IGitObjectDatabaseBackend
{
    private GitObjectDatabaseLooseBackendOptions options;
    private readonly ushort oidHexSize;
    private readonly string objectsDirectory;

    public GitOdbLooseBackend(string objectsDir, in GitObjectDatabaseLooseBackendOptions options)
    {
        this.options = options;
        this.objectsDirectory = objectsDir;

        this.oidHexSize = (ushort)options.ObjectIdType.HexSize;
        this.Database = null!;
    }
    
    public void Dispose()
    {
        throw new NotImplementedException();
    }

    private static readonly SearchValues<char> _hexDigits = SearchValues.Create("0123456789abcdefABCDEF");

    private static readonly EnumerationOptions _options = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = true,
        MaxRecursionDepth = 1
    };

    private FileSystemEnumerable<GitObjectID>.FindTransform? transform;
    private FileSystemEnumerable<GitObjectID>.FindPredicate? shouldRecurse;
    private FileSystemEnumerable<GitObjectID>.FindPredicate? shouldInclude;

    public IEnumerator<GitObjectID> GetEnumerator()
    {
        var transformCallback = this.transform ??= (ref entry) =>
        {
            Span<char> nameBuffer = stackalloc char[GitObjectID.MaxHexSize];

            Debug.Assert(Path.GetFileName(entry.Directory).Length == 2);

            Path.GetFileName(entry.Directory).CopyTo(nameBuffer);
            entry.FileName.CopyTo(nameBuffer[2..]);

            return GitObjectID.Parse(nameBuffer.Slice(0, this.oidHexSize), this.options.ObjectIdType);
        };

        var shouldRecursePred = this.shouldRecurse ??= (ref entry) =>
        {
            return entry.Directory.Length == entry.RootDirectory.Length
                && entry.FileName is { Length: 2 } name
                && char.IsAsciiHexDigit(name[0])
                && char.IsAsciiHexDigit(name[1]);
        };

        var shouldIncludePred = this.shouldInclude ??= (ref entry) =>
        {
            if (!entry.IsDirectory && entry.Directory.Length > entry.RootDirectory.Length)
            {
                var name = entry.FileName;

                return name.Length == this.oidHexSize - 2
                    && !name.ContainsAnyExcept(_hexDigits);
            }

            return false;
        };

        return new FileSystemEnumerable<GitObjectID>(this.objectsDirectory, transformCallback, _options)
        {
            ShouldRecursePredicate = shouldRecursePred,
            ShouldIncludePredicate = shouldIncludePred
        }.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    public GitObjectDatabase Database { get; set; }

    public GitOdbBackendSupportedOperations SupportedOperations
    {
        get
        {
            return GitOdbBackendSupportedOperations.Freshen
                 | GitOdbBackendSupportedOperations.Exists
                 | GitOdbBackendSupportedOperations.ExistsPrefix
                 | GitOdbBackendSupportedOperations.ReadPrefix
                 //| GitOdbBackendSupportedOperations.ReadStream
                 | GitOdbBackendSupportedOperations.ReadHeader;
        }
    }

    public bool TryRead(in GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type)
    {
        string? location = this.FindObject(in id);

        if (location == null)
        {
            type = default;
            return false;
        }

        type = ReadLooseFromFile(location, destination);
        return true;
    }

    public GitOdbPrefixResult TryReadPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId, IBufferWriter<byte> destination, out GitObjectType type)
    {
        var result = this.FindObjectWithPrefix(in prefixId, prefixLength, out foundId, out string? location);

        if (result != GitOdbPrefixResult.Found)
        {
            type = default;
            return result;
        }

        Debug.Assert(location != null);

        type = ReadLooseFromFile(location, destination);
        return GitOdbPrefixResult.Found;
    }

    public bool TryReadHeader(in GitObjectID id, out long size, out GitObjectType type)
    {
        string? location = this.FindObject(in id);

        if (location == null)
        {
            size = 0;
            type = default;
            return false;
        }

        (type, size) = ReadHeader(location);
        return true;
    }

    public GitOdbPrefixResult TryReadHeaderPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId, out long size, out GitObjectType type)
    {
        var result = this.FindObjectWithPrefix(in prefixId, prefixLength, out foundId, out string? location);

        if (result != GitOdbPrefixResult.Found)
        {
            size = 0;
            type = default;
            return result;
        }

        Debug.Assert(location != null);

        (type, size) = ReadHeader(location);
        return GitOdbPrefixResult.Found;
    }

    public bool TryReadStream(in GitObjectID id, out GitObjectType type, out Stream stream)
    {
        throw new NotImplementedException();
    }

    public void Write(in GitObjectID id, ReadOnlySpan<byte> objectData, GitObjectType type)
    {
        throw new NotImplementedException();
    }

    public GitOdbStream WriteStream(long sizeHint, GitObjectType type)
    {
        throw new NotImplementedException();
    }

    public bool Exists(in GitObjectID id)
    {
        return this.FindObject(in id) != null;
    }

    public GitOdbPrefixResult ExistsPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId)
    {
        return this.FindObjectWithPrefix(in prefixId, prefixLength, out foundId, out _);
    }

    public void Refresh()
    {
    }

    public IGitObjectDatabaseWritePack WritePack(GitObjectDatabase objectDatabase, GitIndexerProgressCallback progressCallback)
    {
        throw new NotImplementedException();
    }

    public void WriteMultiPackIndex()
    {
        throw new NotImplementedException();
    }

    public bool Freshen(in GitObjectID id)
    {
        string? location = this.FindObject(in id);

        if (location == null)
            return false;

        File.SetLastAccessTimeUtc(location, DateTime.UtcNow);
        return true;
    }

    private string GetObjectFileName(in GitObjectID id)
    {
        Span<char> buffer = stackalloc char[GitObjectID.MaxHexSize];

        bool success = id.TryFormat(buffer, out int written);

        Debug.Assert(success);

        return Path.Join(this.objectsDirectory, buffer[..2], buffer[2..written]);
    }

    private void ObjectMakeDirectory(string name)
    {
        Debug.Assert(Directory.Exists(this.objectsDirectory));

        FileSystemHelpers.CreateDirectory(
            name,
            this.options.DirectoryMode,
            DirectoryCreateOptions.Path | DirectoryCreateOptions.SkipLast | DirectoryCreateOptions.VerifyDirectory);
    }

    private static (GitObjectType type, long size) ParseHeaderPacklike(ReadOnlySpan<byte> data, out int consumed)
    {
        if (data.IsEmpty)
        {
            ThrowInvalidHeader();
        }

        var c = data[0];
        var type = (GitObjectType)((c >> 4) & 0b0111);

        long size = c & 0b1111;
        int shift = 4;
        int i = 1;

        while ((c & 0x80) != 0)
        {
            if ((uint)i >= (uint)data.Length)
            {
                ThrowInvalidHeader();
            }

            if (shift >= sizeof(long) * 8)
            {
                ThrowInvalidHeader();
            }

            c = data[i++];
            size |= checked((c & 0x7f) * (1L << shift));
            shift += 7;
        }

        consumed = i;
        return (type, size);
    }

    private static (GitObjectType type, long size) ParseHeader(ReadOnlySpan<byte> data, out int consumed)
    {
        int typeNameLength = data.IndexOf((byte)' ');

        if (typeNameLength < 0)
            ThrowInvalidHeader();

        GitObjectType type;

        var typeName = data.Slice(0, typeNameLength);

        if (typeName.SequenceEqual("commit"u8))
        {
            type = GitObjectType.Commit;
        }
        else if (typeName.SequenceEqual("tree"u8))
        {
            type = GitObjectType.Tree;
        }
        else if (typeName.SequenceEqual("blob"u8))
        {
            type = GitObjectType.Blob;
        }
        else if (typeName.SequenceEqual("tag"u8))
        {
            type = GitObjectType.Tag;
        }
        else
        {
            Unsafe.SkipInit(out type);
            ThrowInvalidHeader();
        }

        int used = typeNameLength + 1;

        data = data.Slice(used);
        int sizeLen = data.IndexOf(byte.MinValue /* 0 */);

        if (sizeLen <= 0)
        {
            ThrowInvalidHeader();
        }

        if (!ulong.TryParse(data[..sizeLen], out ulong size))
        {
            ThrowInvalidHeader();
        }

        consumed = used + sizeLen + 1;
        Debug.Assert(consumed <= data.Length);

        return (type, checked((long)size));
    }

    [DoesNotReturn]
    private static void ThrowInvalidHeader()
    {
        throw new GitObjectDatabaseException("Failed to parse loose object: Invalid header.");
    }

    private static GitObjectType ReadLooseFromFile(string location, IBufferWriter<byte> destination)
    {
        using var stream = new FileStream(location, FileMode.Open, FileAccess.Read, FileShare.Read);

        Span<byte> buffer = stackalloc byte[32];

        int read = stream.ReadAtLeast(buffer, buffer.Length, false);

        ZLibStream? zstream = null;
        try
        {
            GitObjectType type;
            long size;

            long readSize = 0;
            if (IsZlibCompressedData(buffer[..read])) // Only reads the first 2 bytes
            {
                stream.Position = 0;

                // Everything was compressed in a zlib stream
                zstream = new ZLibStream(stream, CompressionMode.Decompress);

                read = zstream.ReadAtLeast(buffer, buffer.Length, false);

                (type, size) = ParseHeader(buffer[..read], out int consumed);

                if (size > int.MaxValue)
                    throw new NotImplementedException("Support for large objects (more than or equal to 2GB) is not yet implemented.");

                destination.Write(buffer[consumed..read]);
                readSize = read - consumed;
            }
            else
            {
                (type, size) = ParseHeaderPacklike(buffer[..read], out int consumed);

                stream.Position = consumed;

                zstream = new ZLibStream(stream, CompressionMode.Decompress);
            }

            while ((read = zstream.Read(destination.GetSpan(1))) > 0)
            {
                destination.Advance(read);
                readSize += read;

                if (readSize > size)
                {
                    goto size_mismatch;
                }
            }

            if (readSize != size)
            {
                goto size_mismatch;
            }

            return type;
        }
        finally
        {
            zstream?.Dispose();
        }

    size_mismatch:
        throw new InvalidDataException("Header reported size does not match object actual decompressed size!");
    }

    private static bool IsZlibCompressedData(ReadOnlySpan<byte> data)
    {
        if (data.Length < 2)
            return false;

        uint w = ((uint)data[0] << 8) | data[1];

        return (data[0] & 0x8F) == 0x08 && w % 31 != 0;
    }

    private static GitRawObject ReadLoosePacklike(FileStream stream)
    {
        Span<byte> buffer = stackalloc byte[32];

        int read = stream.ReadAtLeast(buffer, buffer.Length, false);

        var header = ParseHeaderPacklike(buffer[..read], out int consumed);

        Debug.Assert(Enum.IsDefined(header.type) && header.size >= 0);

        if (header.size > int.MaxValue)
            throw new NotImplementedException("Support for large objects (more than or equal to 2GB) is not yet implemented.");

        stream.Position = consumed;

        using var zstream = new ZLibStream(stream, CompressionMode.Decompress);

        var array = new byte[(int)header.size];

        try
        {
            zstream.ReadExactly(array);

            InlineArray4<byte> testBuffer = default;
            if (zstream.Read(testBuffer) > 0)
            {

            }
        }
        catch (EndOfStreamException e)
        {
            throw new InvalidDataException("Header reported size does not match object actual decompressed size!", e);
        }

        return new GitRawObject() { Data = ImmutableCollectionsMarshal.AsImmutableArray(array), Type = header.type };
    }

    private static GitRawObject ReadLooseStandard(FileStream stream)
    {
        using var zstream = new ZLibStream(stream, CompressionMode.Decompress);

        Span<byte> buffer = stackalloc byte[32];

        int read = zstream.ReadAtLeast(buffer, 32, false);

        var header = ParseHeader(buffer.Slice(0, read), out int consumed);

        Debug.Assert(Enum.IsDefined(header.type) && header.size >= 0);

        if ((ulong)header.size > int.MaxValue)
            throw new NotImplementedException("Support for large objects (more than or equal to 2GB) is not yet implemented.");

        var array = new byte[(int)header.size];

        buffer.Slice(consumed, read - consumed).CopyTo(array);

        if (read - consumed < array.Length)
        {
            try
            {
                zstream.ReadExactly(array.AsSpan(read - consumed));
            }
            catch (EndOfStreamException e)
            {
                throw new InvalidDataException("Header reported size does not match object actual decompressed size!", e);
            }

            InlineArray4<byte> tmpBuffer = default;

            if (zstream.Read(tmpBuffer) > 0)
            {
                throw new InvalidDataException("Header reported size does not match object actual decompressed size!");
            }
        }

        return new GitRawObject() { Data = ImmutableCollectionsMarshal.AsImmutableArray(array), Type = header.type };
    }

    private static (GitObjectType type, long size) ReadHeader(string location)
    {
        using var stream = new FileStream(location, FileMode.Open, FileAccess.Read, FileShare.Read);

        Span<byte> span = stackalloc byte[32];

        int read = stream.ReadAtLeast(span, 16, false);

        if (IsZlibCompressedData(span[..read]))
        {
            stream.Position = 0;

            using var zstream = new ZLibStream(stream, CompressionMode.Decompress);

            read = zstream.ReadAtLeast(span, 32, false);

            return ParseHeader(span[..read], out _);
        }
        else
        {
            return ParseHeaderPacklike(span[..read], out _);
        }
    }

    private string? FindObject(in GitObjectID id)
    {
        string location = this.GetObjectFileName(in id);

        return Path.Exists(location) ? location : null;
    }



    private GitOdbPrefixResult FindObjectWithPrefix(in GitObjectID id, ushort prefixLength, out GitObjectID out_id, out string? location)
    {
        out_id = default;
        location = null;

        Span<char> hex = stackalloc char[GitObjectID.MaxHexSize];

        bool success = id.TryFormat(hex, out _);

        Debug.Assert(success);

        string containingFolder = Path.Join(this.objectsDirectory, hex[..2]);

        if (!Directory.Exists(containingFolder))
        {
            return GitOdbPrefixResult.NotFound;
        }

        using (var enumerator = Directory.EnumerateFiles(
                   containingFolder,
                   string.Concat(hex[2..prefixLength], "*")).GetEnumerator())
        {
            if (!enumerator.MoveNext())
            {
                return GitOdbPrefixResult.NotFound;
            }

            location = enumerator.Current;

            if (enumerator.MoveNext())
            {
                location = null;
                return GitOdbPrefixResult.Ambiguous;
            }
        }

        out_id.Id[0] = id.Id[0];
        var result = Convert.FromHexString(Path.GetFileName(location.AsSpan()), ((Span<byte>)out_id.Id).Slice(1), out int consumed, out int written);

        Debug.Assert(result == OperationStatus.Done
                     && consumed == this.options.ObjectIdType.HexSize - 2
                     && written == this.options.ObjectIdType.HashSize - 1);

        return GitOdbPrefixResult.Found;
    }
}