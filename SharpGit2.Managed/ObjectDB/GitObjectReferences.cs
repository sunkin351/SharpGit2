namespace SharpGit2.Managed.ObjectDB;

/// <summary>
/// Finds the objects that another object refers to, without parsing all of it, for checking that a pack is connected.
/// </summary>
internal static class GitObjectReferences
{
    /// <summary>
    /// Adds the IDs of the objects which <paramref name="data"/> refers to, to <paramref name="references"/>.
    /// Commits refer to their tree and parents, trees to their entries, and tags to their target.
    /// Blobs refer to nothing. Submodule entries in trees are skipped, as the commit they refer to is not part of this repository.
    /// </summary>
    /// <exception cref="InvalidDataException">The object is malformed.</exception>
    public static void Collect(GitObjectType type, ReadOnlySpan<byte> data, GitObjectIDType oidType, List<GitObjectID> references)
    {
        switch (type)
        {
            case GitObjectType.Commit:
                CollectFromHeaders(data, oidType, references, commit: true);
                break;
            case GitObjectType.Tag:
                CollectFromHeaders(data, oidType, references, commit: false);
                break;
            case GitObjectType.Tree:
                CollectFromTree(data, oidType, references);
                break;
        }
    }

    private static void CollectFromHeaders(ReadOnlySpan<byte> data, GitObjectIDType oidType, List<GitObjectID> references, bool commit)
    {
        int hexSize = oidType.HexSize;
        bool found = false;

        while (!data.IsEmpty)
        {
            int newline = data.IndexOf((byte)'\n');
            var line = newline < 0 ? data : data[..newline];

            if (line.IsEmpty)
            {
                break; // The end of the headers
            }

            data = newline < 0 ? default : data[(newline + 1)..];

            if (commit)
            {
                if (line.StartsWith("tree "u8) || line.StartsWith("parent "u8))
                {
                    references.Add(ParseId(line[(line.IndexOf((byte)' ') + 1)..], hexSize, oidType));
                    found = true;
                }
                else if (line.StartsWith("author "u8))
                {
                    break; // Everything that is referred to comes before this
                }
            }
            else if (line.StartsWith("object "u8))
            {
                references.Add(ParseId(line["object ".Length..], hexSize, oidType));
                return;
            }
        }

        if (!found)
        {
            throw new InvalidDataException(commit ? "Invalid commit: no tree found!" : "Invalid tag: no target found!");
        }
    }

    private static GitObjectID ParseId(ReadOnlySpan<byte> hex, int hexSize, GitObjectIDType oidType)
    {
        // Anything after the ID (such as a comment) is not part of it
        if (hex.Length < hexSize)
        {
            throw new InvalidDataException("Invalid object: malformed object ID!");
        }

        try
        {
            return GitObjectID.Parse(hex[..hexSize], oidType);
        }
        catch (FormatException e)
        {
            throw new InvalidDataException("Invalid object: malformed object ID!", e);
        }
    }

    private static void CollectFromTree(ReadOnlySpan<byte> data, GitObjectIDType oidType, List<GitObjectID> references)
    {
        int oidSize = oidType.HashSize;

        while (!data.IsEmpty)
        {
            int space = data.IndexOf((byte)' ');
            if (space <= 0)
            {
                throw new InvalidDataException("Invalid tree: malformed entry!");
            }

            var mode = data[..space];
            data = data[(space + 1)..];

            int nul = data.IndexOf((byte)0);
            if (nul < 0 || data.Length - nul - 1 < oidSize)
            {
                throw new InvalidDataException("Invalid tree: malformed entry!");
            }

            if (!mode.SequenceEqual("160000"u8))
            {
                references.Add(new GitObjectID(oidType, data.Slice(nul + 1, oidSize)));
            }

            data = data[(nul + 1 + oidSize)..];
        }
    }
}
