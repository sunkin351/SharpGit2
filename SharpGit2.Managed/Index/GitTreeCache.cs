using System.Buffers;
using System.Diagnostics;
using System.Globalization;

using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Index;

/// <summary>
/// The cached tree ids of the index's directories, stored in the TREE extension.
/// A directory whose <see cref="EntryCount"/> is negative changed since its tree was written.
/// </summary>
internal sealed class GitTreeCache
{
    public GitTreeCache[] Children = [];
    public GitObjectIDType OidType;
    public int EntryCount;
    public GitObjectID Oid;
    public string Name;

    /// <summary>The name as stored, only kept when it isn't valid UTF-8 (like <see cref="GitIndexEntry.RawPath"/>).</summary>
    public byte[]? RawName;

    public GitTreeCache(string name, GitObjectIDType type)
    {
        ArgumentNullException.ThrowIfNull(name);

        this.Name = name;
        this.OidType = type;
    }

    private GitTreeCache(ReadOnlySpan<byte> name, GitObjectIDType type)
    {
        this.Name = GitIndexPath.Decode(name, out this.RawName);
        this.OidType = type;
    }

    public void Write(IBufferWriter<byte> writer)
    {
        GitIndexPath.Write(writer, this.Name, this.RawName);

        var span = writer.GetSpan(64);
        span[0] = 0;
        bool success = this.EntryCount.TryFormat(
            span[1..],
            out int written,
            provider: CultureInfo.InvariantCulture);
        Debug.Assert(success);

        written += 1;

        span[written++] = (byte)' ';
        success = this.Children.Length.TryFormat(
            span[written..],
            out int written2,
            provider: CultureInfo.InvariantCulture);
        Debug.Assert(success);

        written += written2;
        span[written++] = (byte)'\n';

        if (this.EntryCount >= 0)
        {
            ReadOnlySpan<byte> oidSpan = this.Oid.Id;
            oidSpan = oidSpan.Slice(0, this.OidType.HashSize);

            if (oidSpan.TryCopyTo(span[written..]))
            {
                writer.Advance(written + oidSpan.Length);
            }
            else
            {
                writer.Advance(written);

                span = writer.GetSpan(oidSpan.Length);
                oidSpan.CopyTo(span);
                writer.Advance(oidSpan.Length);
            }
        }
        else
        {
            writer.Advance(written);
        }

        foreach (var child in this.Children)
        {
            child.Write(writer);
        }
    }

    public static GitTreeCache Read(ReadOnlySpan<byte> buffer, GitObjectIDType oidType)
    {
        if (!TryReadTreeInternal(ref buffer, oidType, out var tree) || buffer.Length > 0)
        {
            throw new GitIndexException("Corrupted TREE extension in index! (Unexpected trailing data)");
        }

        return tree;
    }

    /// <summary>
    /// Invalidates the root and each directory of <paramref name="path"/> (the last component is the file, it has no tree).
    /// </summary>
    public void InvalidatePath(string path)
    {
        var tree = this;

        tree.EntryCount = -1;

        ReadOnlySpan<char> rest = path;

        for (int end; (end = rest.IndexOf('/')) >= 0; rest = rest[(end + 1)..])
        {
            var child = tree.FindChild(rest[..end]);

            // We don't have that tree
            if (child == null)
            {
                return;
            }

            child.EntryCount = -1;
            tree = child;
        }
    }

    public GitTreeCache? Get(ReadOnlySpan<char> path)
    {
        Debug.Assert(path.IndexOf("//") < 0 && !path.StartsWith('/'));

        var tree = this;
        while (true)
        {
            int nextSlash = path.IndexOf('/');

            var child = tree.FindChild(nextSlash < 0 ? path : path.Slice(0, nextSlash));

            if (child == null || nextSlash < 0 || (uint)nextSlash + 1 >= (uint)path.Length)
            {
                return child;
            }

            tree = child;
            path = path.Slice(nextSlash + 1);
        }
    }

    public static GitTreeCache ReadTree(GitTree tree, GitObjectIDType type)
    {
        var cache = new GitTreeCache("", type);

        cache.ReadTreeRecursive(tree);

        return cache;
    }

    private static bool TryReadTreeInternal(
        ref ReadOnlySpan<byte> inputBuffer,
        GitObjectIDType type,
        out GitTreeCache tree_out)
    {
        int oidSize = type.HashSize;
        var buffer = inputBuffer;

        int idx = buffer.IndexOf((byte)0);

        if (idx < 0 || (uint)(idx + 1) >= (uint)buffer.Length)
        {
            goto corrupted;
        }

        var tree = new GitTreeCache(buffer[..idx], type);

        buffer = buffer[(idx + 1)..];

        if (!Utilities.TryParseInt32(buffer, out tree.EntryCount, out int consumed, 10))
        {
            goto corrupted;
        }

        buffer = buffer[consumed..];

        if (buffer.Length <= 1 || buffer[0] != (byte)' ')
        {
            goto corrupted;
        }

        buffer = buffer[1..];

        if (!Utilities.TryParseInt32(buffer, out int childCount, out consumed, 10) || childCount < 0)
        {
            goto corrupted;
        }

        buffer = buffer[consumed..];

        if (buffer.Length < 1 || buffer[0] != (byte)'\n')
        {
            goto corrupted;
        }

        buffer = buffer.Slice(1);

        if (tree.EntryCount >= 0)
        {
            if (buffer.Length < oidSize)
            {
                goto corrupted;
            }

            tree.Oid = new GitObjectID(type, buffer.Slice(0, oidSize));
            buffer = buffer[oidSize..];
        }

        inputBuffer = buffer;

        if (childCount > 0)
        {
            var children = tree.Children = new GitTreeCache[childCount];

            for (int i = 0; i < children.Length; ++i)
            {
                if (!TryReadTreeInternal(ref inputBuffer, type, out children[i]))
                {
                    goto corrupted;
                }
            }
        }

        tree_out = tree;
        return true;

    corrupted:
        throw new GitIndexException("Corrupted TREE extension in index!");
    }

    private void ReadTreeRecursive(GitTree tree)
    {
        var repo = tree.Repository;

        this.Oid = tree.ObjectID;

        int entryCount = tree.EntryCount;

        var children = new List<GitTreeCache>();

        for (int i = 0; i < entryCount; ++i)
        {
            var entry = tree[i];
            if (entry.FileMode != GitFileMode.Tree)
            {
                this.EntryCount += 1;
                continue;
            }

            var child = new GitTreeCache(entry.FileNameBytes.AsSpan(), this.OidType);

            var subTree = repo.Objects.LookupTree(in entry.ObjectId);

            Debug.Assert(subTree != null);

            child.ReadTreeRecursive(subTree);

            this.EntryCount += child.EntryCount;

            children.Add(child);
        }

        this.Children = children.ToArray();
    }

    private GitTreeCache? FindChild(ReadOnlySpan<char> name)
    {
        foreach (var child in this.Children)
        {
            if (name.SequenceEqual(child.Name))
            {
                return child;
            }
        }

        return null;
    }
}