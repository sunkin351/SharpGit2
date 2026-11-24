using System.Buffers;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Unicode;

using JetBrains.Annotations;

using SharpGit2.Managed.Tree;

using ValueCollections;

namespace SharpGit2.Managed;

/// <summary>A commit object: a snapshot of a tree, with its parents, author, committer and message.</summary>
[PublicAPI]
public sealed class GitCommit : GitObject
{
    /// <summary>The ids of the parent commits, in order; empty for a root commit. Grafts and shallow roots are taken into account.</summary>
    public ImmutableArray<GitObjectID> Parents { get; private set; }

    /// <summary>
    /// The full message: a <see cref="string"/>, or the raw bytes when they couldn't be decoded with
    /// <see cref="MessageEncoding"/> (see <see cref="GitCommitMessage"/>).
    /// </summary>
    public GitCommitMessage Message { get; private set; }

    /// <summary>
    /// The name of the character encoding of <see cref="Message"/>, exactly as given by the commit's <c>encoding</c>
    /// header, or <see langword="null"/> if the commit has none (git then means UTF-8).
    /// </summary>
    /// <remarks>
    /// This is the name as stored; it is not checked against the encodings available to this process.
    /// </remarks>
    public string? MessageEncoding { get; private set; }

    /// <summary>
    /// The first paragraph of the message, on one line: the newlines (with the whitespace around them) become a space,
    /// and the trailing whitespace is removed.
    /// </summary>
    /// <exception cref="NotSupportedException">The message couldn't be decoded (<see cref="Message"/> holds bytes).</exception>
    public string Summary => field ??= GetSummary(this.GetDecodedMessage());

    /// <summary>
    /// The message after its first paragraph, without its leading and trailing whitespace,
    /// or <see langword="null"/> if there's none.
    /// </summary>
    /// <exception cref="NotSupportedException">The message couldn't be decoded (<see cref="Message"/> holds bytes).</exception>
    public string? Body => GetBody(this.GetDecodedMessage());

    // The raw bytes can't be split on '\n' whatever the encoding (that's only safe for ASCII-compatible encodings), so
    // the paragraphs are only found in a decoded message.
    private string GetDecodedMessage()
    {
        if (this.Message is string message)
        {
            return message;
        }

        string encodingName = this.MessageEncoding ?? "UTF-8";

        throw new NotSupportedException(TryGetStrictEncoding(encodingName) == null
            ? $"The message of the commit '{this.ObjectID}' could not be decoded: its character encoding '{encodingName}' was not available through `System.Text.Encoding.GetEncoding(string name)`! Consider using Encoding.RegisterProvider() to provide the missing encoding."
            : $"The message of the commit '{this.ObjectID}' could not be decoded: it is not valid '{encodingName}'.");
    }

    // A decoder that fails on invalid bytes instead of replacing them, or null when the encoding isn't available.
    internal static Encoding? TryGetStrictEncoding(string encodingName)
    {
        if (string.Equals(encodingName, "utf-8", StringComparison.OrdinalIgnoreCase)
            || string.Equals(encodingName, "utf8", StringComparison.OrdinalIgnoreCase))
        {
            return StrictUtf8;
        }

        try
        {
            return Encoding.GetEncoding(encodingName, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Who wrote the change, and when.</summary>
    public GitSignature Author { get; private set; }
    /// <summary>Who made the commit, and when.</summary>
    public GitSignature Committer { get; private set; }

    /// <summary>
    /// The author, with the name and email the mailmap maps them to.
    /// </summary>
    /// <param name="mailmap">The mailmap, or null for the recorded author.</param>
    public GitSignature GetAuthor(GitMailmap? mailmap) => mailmap?.ResolveSignature(this.Author) ?? this.Author;

    /// <summary>
    /// The committer, with the name and email the mailmap maps them to.
    /// </summary>
    /// <param name="mailmap">The mailmap, or null for the recorded committer.</param>
    public GitSignature GetCommitter(GitMailmap? mailmap) => mailmap?.ResolveSignature(this.Committer) ?? this.Committer;

    // Whitespace, and whitespace other than a line feed
    private static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\v' or '\f' or '\r';

    private static bool IsSpaceNotNewline(char c) => c is ' ' or '\t' or '\v' or '\f' or '\r';

    // The summary of the message, without the leading newlines
    internal static string GetSummary(string message)
    {
        message = message.TrimStart('\n');

        var summary = new StringBuilder();

        int space = -1;
        bool spaceContainsNewline = false;

        for (int i = 0; i < message.Length; i++)
        {
            char c = message[i];

            // Stop at the end of the first paragraph
            if (c == '\n')
            {
                if (i + 1 == message.Length || message[i + 1] == '\n')
                {
                    break;
                }

                // Stop if the next line has only whitespace
                int next = i + 1;

                while (next < message.Length && IsSpaceNotNewline(message[next]))
                {
                    next++;
                }

                if (next == message.Length || message[next] == '\n')
                {
                    break;
                }
            }

            if (IsSpace(c))
            {
                // Record the start of the run of whitespace
                if (space < 0)
                {
                    space = i;
                    spaceContainsNewline = false;
                }

                spaceContainsNewline |= c == '\n';
            }
            else
            {
                // The whitespace before a character: a space if it has a newline, otherwise as is
                if (space >= 0)
                {
                    if (spaceContainsNewline)
                    {
                        summary.Append(' ');
                    }
                    else
                    {
                        summary.Append(message, space, i - space);
                    }

                    space = -1;
                }

                summary.Append(c);
            }
        }

        return summary.ToString();
    }

    // The body of the message, without the leading newlines
    internal static string? GetBody(string message)
    {
        message = message.TrimStart('\n');

        // The end of the summary
        int start = 0;

        while (start < message.Length && !(message[start] == '\n' && (start + 1 == message.Length || message[start + 1] == '\n')))
        {
            start++;
        }

        // Trim the leading and trailing whitespace
        while (start < message.Length && IsSpace(message[start]))
        {
            start++;
        }

        int end = message.Length;

        while (end > start && IsSpace(message[end - 1]))
        {
            end--;
        }

        return start < end ? message[start..end] : null;
    }

    private GitObjectID tree;

    internal GitCommit(in GitObjectID oid, GitRepository repository) : base(in oid, repository)
    {
    }

    /// <summary>The id of the tree of the commit.</summary>
    public ref readonly GitObjectID TreeId => ref this.tree;

    /// <summary>The time of the commit, with the committer's time zone offset.</summary>
    public DateTimeOffset CommitTime => this.Committer.When;

    /// <summary>Looks up the tree of the commit.</summary>
    /// <returns>The tree.</returns>
    public GitTree GetTree()
    {
        return this.Repository.Objects.LookupTree(in this.tree);
    }

    internal override void Parse(ReadOnlySpan<byte> data, GitObjectIDType oidType)
    {
        if (!TryParse(data, oidType, this, out string? error))
        {
            throw new GitInvalidObjectException(error);
        }
    }

    /// <summary>
    /// Checks that <paramref name="data"/> is a well-formed commit, without creating any objects.
    /// </summary>
    internal static bool IsValid(ReadOnlySpan<byte> data, GitObjectIDType oidType)
    {
        return TryParse(data, oidType, null, out _);
    }

    /// <summary>
    /// Checks that <paramref name="data"/> is a well-formed commit and reads its tree and parents, without creating a
    /// <see cref="GitCommit"/> (for raw commit contents that aren't in the object database yet).
    /// </summary>
    internal static bool TryParseTreeAndParents(
        ReadOnlySpan<byte> data,
        GitObjectIDType oidType,
        out GitObjectID tree,
        out GitObjectID[] parents)
    {
        if (!IsValid(data, oidType) || !TryParseOidHeader(ref data, "tree "u8, oidType, out tree))
        {
            tree = default;
            parents = [];
            return false;
        }

        var list = new List<GitObjectID>();

        while (TryParseOidHeader(ref data, "parent "u8, oidType, out var parent))
        {
            list.Add(parent);
        }

        parents = [.. list];
        return true;
    }

    /// <summary>
    /// The commit grammar, shared by parsing and validation so the two cannot disagree.
    /// </summary>
    /// <param name="target">
    /// The commit to fill in, or <see langword="null"/> to only check the syntax. Nothing is allocated in that case.
    /// </param>
    /// <param name="data">The content of the commit object.</param>
    /// <param name="oidType">The object ID type.</param>
    /// <param name="error">Why the data isn't a valid commit.</param>
    private static bool TryParse(
        ReadOnlySpan<byte> data,
        GitObjectIDType oidType,
        GitCommit? target,
        [NotNullWhen(false)] out string? error)
    {
        const string BadCommit = "Failed to parse bad commit object!";

        // Tree
        if (!TryParseOidHeader(ref data, "tree "u8, oidType, out var tree))
        {
            error = BadCommit;
            return false;
        }

        // Parents
        ReadOnlySpan<byte> header = "parent "u8;

        InlineArray4<GitObjectID> idBuffer = default;

        using (var list = ValueList<GitObjectID>.FromBuffer(idBuffer))
        {
            // A malformed parent line ends the loop and is then rejected when the author header is expected.
            while (TryParseOidHeader(ref data, header, oidType, out var parentCommit))
            {
                if (target != null)
                {
                    list.Add(parentCommit);
                }
            }

            if (target != null)
            {
                target.tree = tree;
                target.Parents = [.. list.AsSpan()];
            }
        }

        // Author
        header = "author "u8;
        bool hasAuthor = false;

        int endOfLine;
        // Some tools create multiple author fields...
        while (data.StartsWith(header))
        {
            endOfLine = data.Slice(header.Length).IndexOf((byte)'\n');

            // Only the first author is kept; the extras must still be well-formed.
            if (endOfLine < 0
                || !ReadSignature(data.Slice(header.Length, endOfLine), hasAuthor ? null : target, isAuthor: true))
            {
                error = BadCommit;
                return false;
            }

            hasAuthor = true;
            data = data.Slice(header.Length + endOfLine + 1);
        }

        if (!hasAuthor)
        {
            error = BadCommit;
            return false;
        }

        // Committer
        header = "committer "u8;
        if (!data.StartsWith(header))
        {
            error = BadCommit;
            return false;
        }

        endOfLine = data.Slice(header.Length).IndexOf((byte)'\n');

        if (endOfLine < 0 || !ReadSignature(data.Slice(header.Length, endOfLine), target, isAuthor: false))
        {
            error = BadCommit;
            return false;
        }

        // Extra committer lines are skipped with the other unknown headers below; only the first one is read
        data = data.Slice(header.Length + endOfLine + 1);

        ReadOnlySpan<byte> encodingName = default;
        bool encodingFound = false;

        if (!data.StartsWith((byte)'\n'))
        {
            // Additional (optional) headers, only one of which we are interested in.
            header = "encoding "u8;
            while (data.Length > 0)
            {
                endOfLine = data.IndexOf((byte)'\n');

                if (endOfLine < 0)
                {
                    data = default;
                    break;
                }

                if (endOfLine == 0)
                {
                    data = data.Slice(1);
                    break;
                }

                if (data.StartsWith(header))
                {
                    if (encodingFound)
                    {
                        error = "Multiple encoding headers in commit object? What were they thinking?";
                        return false;
                    }

                    encodingName = data[header.Length..endOfLine];
                    encodingFound = true;
                }

                data = data.Slice(endOfLine + 1);
            }
        }
        else
        {
            data = data.Slice(1);
        }

        if (target != null)
        {
            target.MessageEncoding = encodingFound ? GetEncodingName(encodingName) : null;
            target.Message = DecodeMessage(encodingName, data);
        }

        error = null;
        return true;

        static bool ReadSignature(ReadOnlySpan<byte> value, GitCommit? target, bool isAuthor)
        {
            // Existing history is read leniently; strict rules only apply to signatures in new objects.
            if (target == null)
            {
                return GitSignature.CanParseStored(value);
            }

            if (!GitSignature.TryParseStored(value, out var signature))
            {
                return false;
            }

            if (isAuthor)
            {
                target.Author = signature;
            }
            else
            {
                target.Committer = signature;
            }

            return true;
        }

        static string GetEncodingName(ReadOnlySpan<byte> encodingNameBytes)
        {
            // Names like "ISO-8859-1" repeat across commits, so share one string for each.
            if (encodingNameBytes.Length > 128)
            {
                return Encoding.UTF8.GetString(encodingNameBytes);
            }

            Span<char> chars = stackalloc char[128];
            int written = Encoding.UTF8.GetChars(encodingNameBytes, chars);

            return Utilities.GetPooledString(chars.Slice(0, written));
        }

        static GitCommitMessage DecodeMessage(ReadOnlySpan<byte> encodingNameBytes, ReadOnlySpan<byte> message)
        {
            // The common case: no header (UTF-8). Validate first, so invalid messages don't cost an exception.
            if (encodingNameBytes.IsEmpty)
            {
                return Utf8.IsValid(message) ? Encoding.UTF8.GetString(message) : message.ToArray();
            }

            var encoding = TryGetStrictEncoding(Encoding.UTF8.GetString(encodingNameBytes));

            if (encoding == null)
            {
                return message.ToArray();
            }

            try
            {
                return encoding.GetString(message);
            }
            catch (DecoderFallbackException)
            {
                return message.ToArray();
            }
        }
    }

    /// <summary>
    /// Replaces the parsed parents with the repository's grafted parents, if this commit is grafted or is a shallow
    /// boundary. Kept separate from <see cref="Parse(ReadOnlySpan{byte}, GitObjectIDType)"/>, which only interprets the
    /// object's bytes.
    /// </summary>
    internal void ApplyGrafts()
    {
        if (this.Repository.TryGetGraftedParents(in this.Oid, out var parents))
        {
            this.Parents = parents;
        }
    }

    /// <inheritdoc/>
    protected override bool TryPeelInternal([NotNullWhen(true)] out GitObject? peeledObject)
    {
        peeledObject = this.GetTree();
        return true;
    }

    /// <summary>
    /// Writes the header lines of a new commit, up to but not including the blank line before the message.
    /// The caller validates every argument.
    /// </summary>
    internal static void WriteCommitHeader(
        IBufferWriter<byte> destination,
        GitSignature author,
        GitSignature committer,
        string? encodingName,
        in GitObjectID tree,
        ReadOnlySpan<GitObjectID> parents,
        IReadOnlyList<GitCommitHeader>? extraHeaders)
    {
        WriteOidHeader(destination, "tree "u8, in tree);

        for (int i = 0; i < parents.Length; ++i)
        {
            WriteOidHeader(destination, "parent "u8, in parents[i]);
        }

        author.WriteToBuffer("author "u8, destination);
        committer.WriteToBuffer("committer "u8, destination);

        if (encodingName != null)
        {
            WriteHeaderField(destination, "encoding", encodingName);
        }

        if (extraHeaders != null)
        {
            for (int i = 0; i < extraHeaders.Count; ++i)
            {
                WriteHeaderField(destination, extraHeaders[i].Field, extraHeaders[i].Value);
            }
        }
    }

    /// <summary>
    /// Formats a header field: <c>&lt;field&gt; &lt;value&gt;\n</c>, with every newline in the value
    /// followed by a space to mark a continuation line.
    /// </summary>
    /// <remarks>
    /// Like git, a newline that ends the value ends the header line, instead of starting an empty continuation line.
    /// Signatures made by gpg or ssh end with a newline.
    /// </remarks>
    internal static void WriteHeaderField(IBufferWriter<byte> destination, string field, string value)
    {
        Encoding.UTF8.GetBytes(field, destination);
        destination.Write(" "u8);

        var remaining = value.AsSpan();

        if (remaining.EndsWith('\n'))
        {
            remaining = remaining[..^1];
        }

        int lf;

        while ((lf = remaining.IndexOf('\n')) >= 0)
        {
            Encoding.UTF8.GetBytes(remaining[..lf], destination);
            destination.Write("\n "u8);
            remaining = remaining[(lf + 1)..];
        }

        Encoding.UTF8.GetBytes(remaining, destination);
        destination.Write("\n"u8);
    }

    /// <summary>
    /// <see cref="WriteHeaderField(IBufferWriter{byte}, string, string)"/> for a value given as bytes.
    /// </summary>
    internal static void WriteHeaderField(IBufferWriter<byte> destination, string field, ReadOnlySpan<byte> value)
    {
        Encoding.UTF8.GetBytes(field, destination);
        destination.Write(" "u8);

        if (value.EndsWith((byte)'\n'))
        {
            value = value[..^1];
        }

        int lf;

        while ((lf = value.IndexOf((byte)'\n')) >= 0)
        {
            destination.Write(value[..lf]);
            destination.Write("\n "u8);
            value = value[(lf + 1)..];
        }

        destination.Write(value);
        destination.Write("\n"u8);
    }

    /// <summary>
    /// Throws if <paramref name="header"/> can't be written into a new commit; see <see cref="GitCommitHeader"/>.
    /// </summary>
    internal static void ValidateExtraHeader(GitCommitHeader header, string fieldParamName, string valueParamName)
    {
        if (header.Field is null)
        {
            throw new ArgumentNullException(fieldParamName, "A commit header's field can not be null.");
        }

        if (header.Value is null)
        {
            throw new ArgumentNullException(valueParamName, "A commit header's value can not be null.");
        }

        if (header.Field.Length == 0 || header.Field.AsSpan().IndexOfAny(" \n\0") >= 0)
        {
            throw new ArgumentException(
                $"The commit header field '{header.Field}' is empty or contains a space, newline or NUL.", fieldParamName);
        }

        if (header.Field is "tree" or "parent" or "author" or "committer" or "encoding")
        {
            throw new ArgumentException(
                $"The commit header field '{header.Field}' is reserved by the commit format.", fieldParamName);
        }

        if (header.Value.Contains('\0'))
        {
            throw new ArgumentException($"The value of the commit header '{header.Field}' contains a NUL.", valueParamName);
        }
    }

    /// <summary>
    /// The bytes of this commit's message as they are stored, without the leading newlines.
    /// <see cref="Message"/> keeps those.
    /// </summary>
    internal ReadOnlySpan<byte> GetMessageBytesWithoutLeadingNewlines()
    {
        ReadOnlySpan<byte> message;

        if (this.Message is byte[] bytes)
        {
            message = bytes;
        }
        else
        {
            var odbObject = this.Repository.ObjectDatabase.Read(in this.Oid)
                ?? throw new GitObjectNotFoundException($"The commit '{this.ObjectID}' could not be read.");

            var data = odbObject.ObjectData;
            int end = data.IndexOf("\n\n"u8);

            message = end < 0 ? [] : data[(end + 2)..];
        }

        return message.TrimStart((byte)'\n');
    }

    /// <summary>
    /// The summary for reflog messages. Unlike <see cref="Summary"/>, this never throws: an undecodable message is
    /// still summarized (here as UTF-8, with replacement characters).
    /// </summary>
    internal string GetReflogSummary()
    {
        return this.Message is byte[] bytes ? GetSummary(Encoding.UTF8.GetString(bytes)) : this.Summary;
    }

    /// <summary>Looks up a parent commit.</summary>
    /// <param name="index">The position of the parent, from 0 to the number of <see cref="Parents"/> - 1.</param>
    /// <returns>The parent commit.</returns>
    /// <exception cref="IndexOutOfRangeException">There is no parent at <paramref name="index"/>.</exception>
    public GitCommit GetParent(int index)
    {
        var parents = ImmutableCollectionsMarshal.AsArray(this.Parents);
        if (parents != null && (uint)index < (uint)parents.Length)
        {
            return (GitCommit)this.Repository.ObjectLookup(in parents[index], GitObjectType.Commit);
        }

        throw new IndexOutOfRangeException("Invalid parent index!");
    }

    /// <summary>Follows first parents <paramref name="n"/> times, like <c>commit~n</c>.</summary>
    /// <param name="n">The number of generations; 0 returns this commit.</param>
    /// <returns>The ancestor.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="n"/> is negative.</exception>
    /// <exception cref="GitObjectNotFoundException">A commit along the way has no parent.</exception>
    public GitCommit NthGenerationAncestor(int n)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(n);

        if (n == 0)
            return this;

        var current = this; // No need to duplicate, objects should not be modifiable.

        while (n > 0)
        {
            // Running out of parents means the ancestor doesn't exist
            if (current.Parents.IsDefaultOrEmpty)
            {
                throw new GitObjectNotFoundException($"Commit {current.ObjectID} has no parent; the ancestor does not exist.");
            }

            current = current.GetParent(0);

            n -= 1;
        }

        return current;
    }
}