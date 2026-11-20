using System.Text;

using JetBrains.Annotations;

using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed;

/// <summary>
/// One line of the FETCH_HEAD file: a reference that was fetched.
/// </summary>
/// <param name="Oid">The fetched object.</param>
/// <param name="IsMerge">Whether this is the reference "git pull" should merge.</param>
/// <param name="ReferenceName">The reference's name on the remote, or null when the line has none.</param>
/// <param name="RemoteUrl">The URL it was fetched from (without credentials), or null when the line has none.</param>
[PublicAPI]
public readonly record struct GitFetchHeadEntry(GitObjectID Oid, bool IsMerge, string? ReferenceName, string? RemoteUrl);

/// <summary>
/// Reading and writing the FETCH_HEAD file.
/// </summary>
internal static class GitFetchHead
{
    /// <summary>
    /// Creates the entry of a fetched reference: the URL loses its user name and password.
    /// </summary>
    public static GitFetchHeadEntry CreateEntry(in GitObjectID oid, bool isMerge, string? referenceName, string? remoteUrl)
    {
        return new GitFetchHeadEntry(oid, isMerge, referenceName, remoteUrl == null ? null : SanitizedRemoteUrl(remoteUrl));
    }

    /// <summary>
    /// Removes "user:password@" from a URL; anything that isn't a URL is kept.
    /// </summary>
    internal static string SanitizedRemoteUrl(string remoteUrl)
    {
        if (!GitNetUrl.IsUrl(remoteUrl))
        {
            return remoteUrl;
        }

        int authorityStart = remoteUrl.IndexOf("://", StringComparison.Ordinal) + 3;
        int authorityEnd = remoteUrl.IndexOfAny(['/', '?', '#'], authorityStart);
        if (authorityEnd < 0)
        {
            authorityEnd = remoteUrl.Length;
        }

        int at = remoteUrl.LastIndexOf('@', authorityEnd - 1, authorityEnd - authorityStart);

        return at < 0 ? remoteUrl : string.Concat(remoteUrl.AsSpan(0, authorityStart), remoteUrl.AsSpan(at + 1));
    }

    /// <summary>
    /// Compares two entries: the merge entries first, then by reference name.
    /// </summary>
    private static int Compare(GitFetchHeadEntry one, GitFetchHeadEntry two)
    {
        if (one.IsMerge && !two.IsMerge)
        {
            return -1;
        }

        if (two.IsMerge && !one.IsMerge)
        {
            return 1;
        }

        if (one.ReferenceName != null && two.ReferenceName != null)
        {
            return string.CompareOrdinal(one.ReferenceName, two.ReferenceName);
        }

        if (one.ReferenceName != null)
        {
            return -1;
        }

        return two.ReferenceName != null ? 1 : 0;
    }

    /// <summary>
    /// Appends the entries (sorted) to the FETCH_HEAD file.
    /// </summary>
    public static void Write(GitRepository repository, List<GitFetchHeadEntry> entries)
    {
        entries.Sort(Compare);

        var builder = new StringBuilder();

        foreach (var entry in entries)
        {
            WriteEntry(builder, entry);
        }

        string path = Path.Combine(repository.RequireGitDirectory(), Constants.GitFetchHeadFile);

        using var file = new GitFileBuffer(path, GitFileBuffer.Flags.Append, Constants.RefsFileMode);

        file.Write(Encoding.UTF8.GetBytes(builder.ToString()));
        file.Commit();
    }

    /// <summary>
    /// Writes one entry as a line of the FETCH_HEAD file.
    /// </summary>
    private static void WriteEntry(StringBuilder builder, GitFetchHeadEntry entry)
    {
        string? name = entry.ReferenceName;
        string? type;

        if (name != null && name.StartsWith(Constants.RefsHeadsDir, StringComparison.Ordinal))
        {
            type = "branch ";
            name = name[Constants.RefsHeadsDir.Length..];
        }
        else if (name != null && name.StartsWith(Constants.RefsTagsDir, StringComparison.Ordinal))
        {
            type = "tag ";
            name = name[Constants.RefsTagsDir.Length..];
        }
        else if (name == Constants.GitHeadFile)
        {
            builder.Append(entry.Oid.ToString()).Append("\t\t").Append(entry.RemoteUrl).Append('\n');
            return;
        }
        else
        {
            type = "";
        }

        builder.Append(entry.Oid.ToString())
            .Append('\t')
            .Append(entry.IsMerge ? "" : "not-for-merge")
            .Append('\t')
            .Append(type)
            .Append('\'').Append(name).Append("' of ")
            .Append(entry.RemoteUrl)
            .Append('\n');
    }

    /// <summary>
    /// Reads the entries of the FETCH_HEAD file.
    /// </summary>
    /// <exception cref="FileNotFoundException">There is no FETCH_HEAD file.</exception>
    /// <exception cref="GitFetchHeadException">The file is malformed.</exception>
    public static List<GitFetchHeadEntry> Read(GitRepository repository)
    {
        string path = Path.Combine(repository.RequireGitDirectory(), Constants.GitFetchHeadFile);
        string file = File.ReadAllText(path);

        var result = new List<GitFetchHeadEntry>();
        int lineNumber = 0;
        int position = 0;

        while (position < file.Length)
        {
            int eol = file.IndexOf('\n', position);

            if (eol < 0)
            {
                throw new GitFetchHeadException($"No EOL at line {lineNumber + 1}");
            }

            ++lineNumber;

            result.Add(ParseLine(file.AsSpan(position, eol - position), lineNumber, repository.ObjectIdType));

            position = eol + 1;
        }

        return result;
    }

    /// <summary>
    /// Parses one line of the FETCH_HEAD file.
    /// </summary>
    private static GitFetchHeadEntry ParseLine(ReadOnlySpan<char> line, int lineNumber, GitObjectIDType oidType)
    {
        if (line.IsEmpty)
        {
            throw new GitFetchHeadException($"Empty line in FETCH_HEAD line {lineNumber}");
        }

        bool isMerge;
        ReadOnlySpan<char> oidString;
        int tab = line.IndexOf('\t');

        // Older git clients wrote FETCH_HEAD lines like a loose ref; those are still read
        if (tab < 0)
        {
            oidString = line;
            line = default;
            isMerge = true;
        }
        else
        {
            oidString = line[..tab];
            line = line[(tab + 1)..];
            isMerge = false;
        }

        if (oidString.Length != oidType.HexSize || !GitObjectID.TryParse(oidString, out var oid, oidType))
        {
            throw new GitFetchHeadException($"Invalid object ID in FETCH_HEAD line {lineNumber}");
        }

        string? referenceName = null, remoteUrl = null;

        // Parse new data from newer git clients
        if (tab >= 0 && !line.IsEmpty)
        {
            tab = line.IndexOf('\t');

            if (tab < 0)
            {
                throw new GitFetchHeadException($"Invalid description data in FETCH_HEAD line {lineNumber}");
            }

            var isMergeString = line[..tab];
            var description = line[(tab + 1)..];

            if (isMergeString.IsEmpty)
            {
                isMerge = true;
            }
            else if (isMergeString.SequenceEqual("not-for-merge"))
            {
                isMerge = false;
            }
            else
            {
                throw new GitFetchHeadException($"Invalid for-merge entry in FETCH_HEAD line {lineNumber}");
            }

            string? type = null;
            ReadOnlySpan<char> name = default;
            bool hasName = true;

            if (description.StartsWith("branch '"))
            {
                type = Constants.RefsHeadsDir;
                name = description[8..];
            }
            else if (description.StartsWith("tag '"))
            {
                type = Constants.RefsTagsDir;
                name = description[5..];
            }
            else if (description.StartsWith("'"))
            {
                name = description[1..];
            }
            else
            {
                hasName = false;
            }

            if (hasName)
            {
                // The name ends at the first "' ", which must be followed by "' of "
                int end = name.IndexOf("' ");

                if (end < 0 || !name[end..].StartsWith("' of "))
                {
                    throw new GitFetchHeadException($"Invalid description in FETCH_HEAD line {lineNumber}");
                }

                description = name[(end + 5)..];
                name = name[..end];

                referenceName = type != null ? string.Concat(type, name) : name.ToString();
            }

            remoteUrl = description.ToString();
        }

        return new GitFetchHeadEntry(oid, isMerge, string.IsNullOrEmpty(referenceName) ? null : referenceName, remoteUrl);
    }
}
