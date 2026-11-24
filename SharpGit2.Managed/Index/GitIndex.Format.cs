using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.Internal;

using StatMode = Mono.Unix.Native.FilePermissions;

namespace SharpGit2.Managed.Index;

// The index file format: https://git-scm.com/docs/index-format
public sealed partial class GitIndex
{
    private const int HeaderSize = 12;
    private const uint HeaderSignature = 0x44495243; // "DIRC"

    // ctime, mtime (2 x 8), dev, ino, mode, uid, gid, size (6 x 4)
    private const int EntryCommonSize = 40;

    // The longest path the index format accepts, in bytes.
    private const int PathMax = 4096;

    private static ReadOnlySpan<byte> TreeCacheSignature => "TREE"u8;
    private static ReadOnlySpan<byte> ResolveUndoSignature => "REUC"u8;
    private static ReadOnlySpan<byte> ConflictNameSignature => "NAME"u8;

    private static GitIndexException InvalidData(string message) => new($"invalid data in index - {message}");

    // Offset of the path in a serialized entry: after the common fields, the object id and the flags.
    private int EntryPathOffset(GitIndexEntryFlags flags)
    {
        return EntryCommonSize + this.ObjectIdType.HashSize + 2 + ((flags & GitIndexEntryFlags.Extended) != 0 ? 2 : 0);
    }

    // Size of an entry on disk. An entry with a compressed path is not padded; otherwise its path is NUL padded to a
    // multiple of 8, with at least one NUL.
    private int EntrySize(int pathLength, int varintLength, GitIndexEntryFlags flags)
    {
        int offset = this.EntryPathOffset(flags);

        if (varintLength != 0)
        {
            return checked(offset + pathLength + 1 + varintLength);
        }

        // NUL padded to a multiple of 8, with at least one NUL
        return checked(offset + pathLength + 8) & ~7;
    }

    #region Parsing

    // Parses the complete index file.
    private void Parse(ReadOnlySpan<byte> buffer)
    {
        int checksumSize = this.ObjectIdType.HashSize;

        if (buffer.Length < HeaderSize + checksumSize)
        {
            throw InvalidData("insufficient buffer space");
        }

        // Hash of the contents, to compare with the checksum in the footer
        Span<byte> checksum = stackalloc byte[GitObjectID.MaxByteSizeConst];
        checksum = checksum[..checksumSize];
        HashData(buffer[..^checksumSize], checksum);

        // Reads the header: the signature and the version.
        if (BinaryPrimitives.ReadUInt32BigEndian(buffer) != HeaderSignature)
        {
            throw InvalidData("incorrect header signature");
        }

        uint headerVersion = BinaryPrimitives.ReadUInt32BigEndian(buffer[4..]);

        if (headerVersion is < VersionMin or > VersionMax)
        {
            throw InvalidData("incorrect header version");
        }

        uint entryCount = BinaryPrimitives.ReadUInt32BigEndian(buffer[8..]);

        this.version = (int)headerVersion;

        bool compressed = this.version >= VersionCompressed;

        buffer = SeekForward(buffer, HeaderSize);

        // Each entry takes at least 62 bytes, so a bogus count can't allocate much.
        if (entryCount <= buffer.Length / 62)
        {
            this.ReserveEntries((int)entryCount);
        }

        // The previous path, for path compression in version 4
        using var lastPath = compressed ? new ArrayPoolBufferWriter<byte>(256) : null;

        uint i;
        for (i = 0; i < entryCount && buffer.Length > checksumSize; ++i)
        {
            GitIndexEntry entry;
            int entrySize;

            try
            {
                entry = this.ReadEntry(buffer, checksumSize, lastPath, out entrySize);
            }
            catch (GitIndexException e)
            {
                throw new GitIndexException("invalid data in index - invalid entry", e);
            }

            this.InsertUnchecked(in entry);

            buffer = SeekForward(buffer, entrySize);
        }

        if (i != entryCount)
        {
            throw InvalidData("header entries changed while parsing");
        }

        // There's still space for some extensions!
        while (buffer.Length > checksumSize)
        {
            int extensionSize = this.ReadExtension(buffer, checksumSize);

            buffer = SeekForward(buffer, extensionSize);
        }

        if (buffer.Length != checksumSize)
        {
            throw InvalidData("buffer size does not match index footer size");
        }

        // The checksum may be all zeros, if the index was written with index.skipHash.
        if (buffer.IndexOfAnyExcept((byte)0) >= 0 && !buffer.SequenceEqual(checksum))
        {
            throw InvalidData("calculated checksum does not match expected");
        }

        this.checksum = checksum.ToArray();

        // Entries are stored case-sensitively on disk. If the index ignores case, they may need sorting again
        // (InsertUnchecked notices when they're out of order).
        this.EnsureSorted();

        // The resolve-undo entries are sorted the same way when the index ignores case.
        if (this.IgnoreCase)
        {
            this.reuc.Sort(this.CompareReuc);
        }

        this.IsDirty = false;

        static ReadOnlySpan<byte> SeekForward(ReadOnlySpan<byte> buffer, int increase)
        {
            if (increase >= buffer.Length)
            {
                throw InvalidData("ran out of data while parsing");
            }

            return buffer[increase..];
        }
    }

    // Reads one entry, and returns the number of bytes it takes up.
    private GitIndexEntry ReadEntry(
        ReadOnlySpan<byte> buffer,
        int checksumSize,
        ArrayPoolBufferWriter<byte>? lastPath,
        out int entrySize)
    {
        int oidSize = this.ObjectIdType.HashSize;

        if (checksumSize + this.EntryPathOffset(0) > buffer.Length)
        {
            throw InvalidData("entry is truncated");
        }

        var entry = new GitIndexEntry
        {
            ChangeTime = new GitIndexTime(
                (int)BinaryPrimitives.ReadUInt32BigEndian(buffer),
                BinaryPrimitives.ReadUInt32BigEndian(buffer[4..])),
            ModifiedTime = new GitIndexTime(
                (int)BinaryPrimitives.ReadUInt32BigEndian(buffer[8..]),
                BinaryPrimitives.ReadUInt32BigEndian(buffer[12..])),
            Device = BinaryPrimitives.ReadUInt32BigEndian(buffer[16..]),
            INode = BinaryPrimitives.ReadUInt32BigEndian(buffer[20..]),
            Mode = BinaryPrimitives.ReadUInt32BigEndian(buffer[24..]),
            UserId = BinaryPrimitives.ReadUInt32BigEndian(buffer[28..]),
            GroupId = BinaryPrimitives.ReadUInt32BigEndian(buffer[32..]),
            FileSize = BinaryPrimitives.ReadUInt32BigEndian(buffer[36..]),
            Id = new GitObjectID(this.ObjectIdType, buffer.Slice(EntryCommonSize, oidSize)),
            Flags = (GitIndexEntryFlags)BinaryPrimitives.ReadUInt16BigEndian(buffer[(EntryCommonSize + oidSize)..])
        };

        int pathOffset = this.EntryPathOffset(entry.Flags);

        if ((entry.Flags & GitIndexEntryFlags.Extended) != 0)
        {
            if (checksumSize + pathOffset > buffer.Length)
            {
                throw InvalidData("entry is truncated");
            }

            entry.ExtendedFlags = (GitIndexEntryExtendedFlags)BinaryPrimitives.ReadUInt16BigEndian(
                buffer[(EntryCommonSize + oidSize + 2)..]);
        }

        var pathData = buffer[pathOffset..];
        ReadOnlySpan<byte> path;
        byte[]? compressedPath = null;

        if (lastPath == null)
        {
            int pathLength = (int)(entry.Flags & GitIndexEntryFlags.NameMask);

            // A very long path, find its real length
            if (pathLength == (int)GitIndexEntryFlags.NameMask)
            {
                pathLength = pathData.IndexOf((byte)0);

                if (pathLength < 0)
                {
                    throw InvalidData("invalid path name");
                }
            }

            entrySize = this.EntrySize(pathLength, 0, entry.Flags);

            if (checksumSize + entrySize > buffer.Length)
            {
                throw new GitIndexException("invalid index checksum");
            }

            path = pathData[..pathLength];

            // The path ends at its first NUL byte, if there is one.
            int nul = path.IndexOf((byte)0);
            if (nul >= 0)
            {
                path = path[..nul];
            }
        }
        else
        {
            ulong stripLength = DecodeVarint(pathData, out int varintLength);
            int lastLength = lastPath.WrittenCount;

            if (varintLength == 0 || (ulong)lastLength < stripLength)
            {
                throw InvalidData("incorrect prefix length");
            }

            int prefixLength = lastLength - (int)stripLength;
            var suffixData = pathData[varintLength..];
            int suffixLength = suffixData.IndexOf((byte)0);

            if (suffixLength < 0)
            {
                throw InvalidData("invalid path name");
            }

            if ((long)prefixLength + suffixLength + 1 > PathMax)
            {
                throw InvalidData("unreasonable path length");
            }

            compressedPath = new byte[prefixLength + suffixLength];
            lastPath.WrittenSpan[..prefixLength].CopyTo(compressedPath);
            suffixData[..suffixLength].CopyTo(compressedPath.AsSpan(prefixLength));

            entrySize = this.EntrySize(suffixLength, varintLength, entry.Flags);

            if (checksumSize + entrySize > buffer.Length)
            {
                throw new GitIndexException("invalid index checksum");
            }

            path = compressedPath;

            lastPath.Clear();
            lastPath.Write(path);
        }

        entry.Path = GitIndexPath.Decode(path, out byte[]? rawPath);
        entry.RawPath = rawPath;

        // `.git` and directory traversal never belong in the index
        if (!GitPath.PathStringIsValid(
                this.Owner,
                entry.Path,
                default(StatMode),
                GitPath.ValidationFlags.RejectTraversal | GitPath.ValidationFlags.RejectDotGit))
        {
            throw new GitIndexException($"invalid path: '{entry.Path}'");
        }

        return entry;
    }

    // Reads an extension: a 4-byte signature, its size, then its data.
    private int ReadExtension(ReadOnlySpan<byte> buffer, int checksumSize)
    {
        var signature = buffer[..4];
        uint extensionSize = BinaryPrimitives.ReadUInt32BigEndian(buffer[4..]);
        ulong totalSize = extensionSize + 8UL;

        if ((ulong)buffer.Length < totalSize || (ulong)buffer.Length - totalSize < (ulong)checksumSize)
        {
            throw InvalidData("extension is truncated");
        }

        var data = buffer.Slice(8, (int)extensionSize);

        // optional extension
        if (signature[0] is >= (byte)'A' and <= (byte)'Z')
        {
            if (signature.SequenceEqual(TreeCacheSignature))
            {
                this.Tree = GitTreeCache.Read(data, this.ObjectIdType);
            }
            else if (signature.SequenceEqual(ResolveUndoSignature))
            {
                this.ReadReuc(data);
            }
            else if (signature.SequenceEqual(ConflictNameSignature))
            {
                this.ReadConflictNames(data);
            }
            else
            {
                // Unknown extension; keep a copy of it. A duplicate is dropped.
                this.extensions.TryAdd(Encoding.Latin1.GetString(signature), data.ToArray());
            }
        }
        else
        {
            // we cannot handle non-ignorable extensions
            throw new GitIndexException($"unsupported mandatory extension: '{Encoding.Latin1.GetString(signature)}'");
        }

        return (int)totalSize;
    }

    // Reads the resolve-undo data.
    private void ReadReuc(ReadOnlySpan<byte> buffer)
    {
        int oidSize = this.ObjectIdType.HashSize;

        Span<uint> modes = stackalloc uint[3];
        Span<GitObjectID> ids = stackalloc GitObjectID[3];

        while (buffer.Length > 0)
        {
            int length = IndexOfNulOrEnd(buffer) + 1;

            if (buffer.Length <= length)
            {
                throw InvalidData("reading reuc entries");
            }

            string path = GitIndexPath.Decode(buffer[..(length - 1)], out byte[]? rawPath);
            buffer = buffer[length..];

            // Reads the three modes of the stage entries, as ASCII octal numbers.
            for (int i = 0; i < 3; i++)
            {
                if (!Utilities.TryParseInt64(buffer, out long value, out int consumed, 8)
                    || consumed == 0
                    || consumed >= buffer.Length
                    || buffer[consumed] != 0
                    || value is < 0 or > uint.MaxValue)
                {
                    throw InvalidData("reading reuc entry stage");
                }

                modes[i] = (uint)value;

                length = consumed + 1;
                if (buffer.Length <= length)
                {
                    throw InvalidData("reading reuc entry stage");
                }

                buffer = buffer[length..];
            }

            // Reads the object ids of the stage entries that have a mode.
            ids.Clear();

            for (int i = 0; i < 3; i++)
            {
                if (modes[i] == 0)
                {
                    continue;
                }

                if (buffer.Length < oidSize)
                {
                    throw InvalidData("reading reuc entry oid");
                }

                ids[i] = new GitObjectID(this.ObjectIdType, buffer[..oidSize]);
                buffer = buffer[oidSize..];
            }

            // The entries are already sorted on disk.
            this.reuc.Add(new GitIndexReucEntry(path, rawPath, modes[0], ids[0], modes[1], ids[1], modes[2], ids[2]));
        }
    }

    // Reads the conflict names: the ancestor, ours and theirs path of each conflict.
    private void ReadConflictNames(ReadOnlySpan<byte> buffer)
    {
        while (buffer.Length > 0)
        {
            string? ancestor = ReadName(ref buffer, out byte[]? rawAncestor);
            string? ours = ReadName(ref buffer, out byte[]? rawOurs);
            string? theirs = ReadName(ref buffer, out byte[]? rawTheirs);

            this.names.Add(new GitIndexNameEntry(ancestor, rawAncestor, ours, rawOurs, theirs, rawTheirs));
        }

        // The entries are already sorted on disk.
        this.namesSorted = true;

        static string? ReadName(ref ReadOnlySpan<byte> buffer, out byte[]? raw)
        {
            int length = IndexOfNulOrEnd(buffer) + 1;

            if (buffer.Length < length)
            {
                throw InvalidData("reading conflict name entries");
            }

            raw = null;
            string? name = length == 1 ? null : GitIndexPath.Decode(buffer[..(length - 1)], out raw);

            buffer = buffer[length..];

            return name;
        }
    }

    // The length of the buffer up to its first NUL byte, or its whole length.
    private static int IndexOfNulOrEnd(ReadOnlySpan<byte> buffer)
    {
        int nul = buffer.IndexOf((byte)0);
        return nul < 0 ? buffer.Length : nul;
    }

    /// <summary>
    /// Decodes the variable-length offset encoding of git, which OFS_DELTA also uses.
    /// </summary>
    /// <param name="length">The number of bytes read, or 0 if the number is invalid.</param>
    /// <param name="buffer">The encoded number, at the start of the buffer.</param>
    internal static ulong DecodeVarint(ReadOnlySpan<byte> buffer, out int length)
    {
        length = 0;

        if (buffer.IsEmpty)
        {
            return 0;
        }

        int pos = 0;
        byte c = buffer[pos++];
        ulong value = c & 127u;

        while ((c & 128) != 0)
        {
            value += 1;

            if (value == 0 || (value >> (64 - 7)) != 0 || pos >= buffer.Length)
            {
                // overflow (or truncated)
                return 0;
            }

            c = buffer[pos++];
            value = (value << 7) + (c & 127u);
        }

        length = pos;
        return value;
    }

    /// <summary>
    /// Encodes a number in the variable-length offset encoding of git: writes it to <paramref name="destination"/> and
    /// returns its length; -1 when it doesn't fit. An empty destination only measures it.
    /// </summary>
    internal static int EncodeVarint(Span<byte> destination, ulong value)
    {
        Span<byte> varint = stackalloc byte[16];
        int pos = varint.Length - 1;

        varint[pos] = (byte)(value & 127);

        while ((value >>= 7) != 0)
        {
            varint[--pos] = (byte)(128 | (--value & 127));
        }

        int length = varint.Length - pos;

        if (!destination.IsEmpty)
        {
            if (destination.Length < length)
            {
                return -1;
            }

            varint[pos..].CopyTo(destination);
        }

        return length;
    }

    #endregion

    #region Writing

    /// <summary>
    /// Writes the complete index file, including the checksum at its end.
    /// </summary>
    internal void Serialize(IBufferWriter<byte> output, out byte[] newChecksum)
    {
        using var buffer = new ArrayPoolBufferWriter<byte>(Math.Max(1024, this.count * 128));

        this.EnsureSorted();

        // Whether any entry has extended flags. Version 4 entries need the extended flag too, or those flags are lost.
        bool isExtended = this.UpdateExtendedFlags();

        int versionNumber = this.version <= VersionExtended
            ? isExtended ? VersionExtended : VersionMin
            : this.version;

        var header = buffer.GetSpan(HeaderSize);
        BinaryPrimitives.WriteUInt32BigEndian(header, HeaderSignature);
        BinaryPrimitives.WriteUInt32BigEndian(header[4..], (uint)versionNumber);
        BinaryPrimitives.WriteUInt32BigEndian(header[8..], (uint)this.count);
        buffer.Advance(HeaderSize);

        this.WriteEntries(buffer);

        // write the tree cache extension
        if (this.Tree != null)
        {
            WriteExtension(buffer, TreeCacheSignature, this.Tree.Write);
        }

        // write the rename conflict extension
        if (this.names.Count > 0)
        {
            WriteExtension(buffer, ConflictNameSignature, this.WriteConflictNames);
        }

        // write the reuc extension
        if (this.reuc.Count > 0)
        {
            WriteExtension(buffer, ResolveUndoSignature, this.WriteReuc);
        }

        // write any unknown extension
        Span<byte> signature = stackalloc byte[4];
        foreach (var (name, data) in this.extensions)
        {
            Encoding.Latin1.GetBytes(name, signature);

            WriteExtension(buffer, signature, writer => writer.Write(data));
        }

        // Hash everything written so far, and append the checksum.
        newChecksum = new byte[this.ObjectIdType.HashSize];
        HashData(buffer.WrittenSpan, newChecksum);

        output.Write(buffer.WrittenSpan);
        output.Write(newChecksum);

        // The entries are no longer up to date, so they're checked again.
        for (int i = 0; i < this.count; i++)
        {
            this.GetEntryForUpdate(i).ExtendedFlags &= ~GitIndexEntryExtendedFlags.UpToDate;
        }
    }

    // Clears the extended bit of each entry, sets it again for entries with extended flags, and returns whether any has them.
    private bool UpdateExtendedFlags()
    {
        int extended = 0;

        for (int i = 0; i < this.count; i++)
        {
            ref var entry = ref this.GetEntryForUpdate(i);

            entry.Flags &= ~GitIndexEntryFlags.Extended;

            if ((entry.ExtendedFlags & GitIndexEntryExtendedFlags.OnDiskFlags) != 0)
            {
                extended++;
                entry.Flags |= GitIndexEntryFlags.Extended;
            }
        }

        return extended > 0;
    }

    // Writes the entries, which are always in case-sensitive order.
    private void WriteEntries(ArrayPoolBufferWriter<byte> buffer)
    {
        // Always case-sensitively sorted, even when the index ignores case
        ReadOnlySpan<int> writeOrder = this.GetOrderForWriting();

        byte[]? last = this.version >= VersionCompressed ? [] : null;

        foreach (int slot in writeOrder)
        {
            ref readonly var entry = ref this.slots[slot];

            byte[] path = GitIndexPath.GetBytes(entry.Path, entry.RawPath);

            this.WriteDiskEntry(buffer, in entry, path, last);

            if (last != null)
            {
                last = path;
            }
        }
    }

    // Writes one entry, compressing its path against the previous one when the version allows it.
    private void WriteDiskEntry(ArrayPoolBufferWriter<byte> buffer, in GitIndexEntry entry, ReadOnlySpan<byte> path, byte[]? last)
    {
        int oidSize = this.ObjectIdType.HashSize;
        int pathLength = path.Length;
        int sameLength = 0;
        int varintLength = 0;

        if (last != null)
        {
            sameLength = path.CommonPrefixLength(last);
            pathLength -= sameLength;
            varintLength = EncodeVarint(default, (ulong)(last.Length - sameLength));
        }

        // The path length is always recomputed, so a caller can't write a wrong one.
        var flags = (entry.Flags & ~GitIndexEntryFlags.NameMask)
            | (GitIndexEntryFlags)Math.Min(path.Length, (int)GitIndexEntryFlags.NameMask);

        int diskSize = this.EntrySize(pathLength, varintLength, flags);

        var span = buffer.GetSpan(diskSize)[..diskSize];
        span.Clear();

        // The on-disk format only has 4 bytes for the times and the size, so they are truncated.
        BinaryPrimitives.WriteUInt32BigEndian(span, (uint)entry.ChangeTime.Seconds);
        BinaryPrimitives.WriteUInt32BigEndian(span[4..], entry.ChangeTime.Nanoseconds);
        BinaryPrimitives.WriteUInt32BigEndian(span[8..], (uint)entry.ModifiedTime.Seconds);
        BinaryPrimitives.WriteUInt32BigEndian(span[12..], entry.ModifiedTime.Nanoseconds);
        BinaryPrimitives.WriteUInt32BigEndian(span[16..], entry.Device);
        BinaryPrimitives.WriteUInt32BigEndian(span[20..], entry.INode);
        BinaryPrimitives.WriteUInt32BigEndian(span[24..], entry.Mode);
        BinaryPrimitives.WriteUInt32BigEndian(span[28..], entry.UserId);
        BinaryPrimitives.WriteUInt32BigEndian(span[32..], entry.GroupId);
        BinaryPrimitives.WriteUInt32BigEndian(span[36..], entry.FileSize);

        ReadOnlySpan<byte> oid = entry.Id.Id;
        oid[..oidSize].CopyTo(span[EntryCommonSize..]);

        BinaryPrimitives.WriteUInt16BigEndian(span[(EntryCommonSize + oidSize)..], (ushort)flags);

        if ((flags & GitIndexEntryFlags.Extended) != 0)
        {
            BinaryPrimitives.WriteUInt16BigEndian(
                span[(EntryCommonSize + oidSize + 2)..],
                (ushort)(entry.ExtendedFlags & GitIndexEntryExtendedFlags.OnDiskFlags));
        }

        var pathSpan = span[this.EntryPathOffset(flags)..];

        if (last != null)
        {
            pathSpan = pathSpan[EncodeVarint(pathSpan, (ulong)(last.Length - sameLength))..];
        }

        // The rest stays NUL: the terminator, and the padding without path compression.
        path[sameLength..].CopyTo(pathSpan);

        buffer.Advance(diskSize);
    }

    // Writes an extension: its signature, its size, then its data.
    private static void WriteExtension(ArrayPoolBufferWriter<byte> buffer, ReadOnlySpan<byte> signature, Action<IBufferWriter<byte>> writeData)
    {
        buffer.Write(signature);

        int sizePosition = buffer.WrittenCount;
        buffer.Write(stackalloc byte[4]);

        int start = buffer.WrittenCount;
        writeData(buffer);

        uint size = (uint)(buffer.WrittenCount - start);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.DangerousGetArray().AsSpan(sizePosition), size);
    }

    // Writes the conflict names extension data.
    private void WriteConflictNames(IBufferWriter<byte> writer)
    {
        foreach (var name in this.names)
        {
            WriteName(writer, name.Ancestor, name.RawAncestor);
            WriteName(writer, name.Ours, name.RawOurs);
            WriteName(writer, name.Theirs, name.RawTheirs);
        }

        static void WriteName(IBufferWriter<byte> writer, string? name, byte[]? raw)
        {
            if (name != null)
            {
                GitIndexPath.Write(writer, name, raw);
            }

            writer.Write([(byte)0]);
        }
    }

    // Writes the resolve-undo extension data.
    private void WriteReuc(IBufferWriter<byte> writer)
    {
        int oidSize = this.ObjectIdType.HashSize;

        Span<byte> number = stackalloc byte[16];

        foreach (var entry in this.reuc)
        {
            GitIndexPath.Write(writer, entry.Path, entry.RawPath);
            writer.Write([(byte)0]);

            for (int i = 0; i < 3; i++)
            {
                // "%o"
                string octal = Convert.ToString(entry.GetMode(i), 8);
                int written = Encoding.ASCII.GetBytes(octal, number);
                number[written++] = 0;
                writer.Write(number[..written]);
            }

            for (int i = 0; i < 3; i++)
            {
                if (entry.GetMode(i) != 0)
                {
                    var id = entry.GetId(i);
                    ReadOnlySpan<byte> idBytes = id.Id;
                    writer.Write(idBytes[..oidSize]);
                }
            }
        }
    }

    private void HashData(ReadOnlySpan<byte> data, Span<byte> destination)
    {
        if (this.ObjectIdType == GitObjectIDType.SHA256)
        {
            SHA256.HashData(data, destination);
        }
        else
        {
            SHA1.HashData(data, destination);
        }
    }

    #endregion
}
