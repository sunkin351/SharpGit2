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

[PublicAPI]
public sealed class GitCommit : GitObject
{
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
    private static Encoding? TryGetStrictEncoding(string encodingName)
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

    public GitSignature Author { get; private set; }
    public GitSignature Committer { get; private set; }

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

    public ref readonly GitObjectID TreeId => ref this.tree;

    public DateTimeOffset CommitTime => this.Committer.When;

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
    /// The commit grammar, shared by parsing and validation so the two cannot disagree.
    /// </summary>
    /// <param name="target">
    /// The commit to fill in, or <see langword="null"/> to only check the syntax. Nothing is allocated in that case.
    /// </param>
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

        data = data.Slice(header.Length + endOfLine + 1);

        if (data.StartsWith(header)) // Multiple committers are not tolerated.
        {
            error = BadCommit;
            return false;
        }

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

    protected override bool TryPeelInternal([NotNullWhen(true)] out GitObject? peeledObject)
    {
        peeledObject = this.GetTree();
        return true;
    }

    internal static void WriteCommitData(
        IBufferWriter<byte> destination,
        GitSignature author,
        GitSignature committer,
        string? message,
        Encoding messageEncoding,
        in GitObjectID tree,
        ReadOnlySpan<GitObjectID> parents)
    {
        ArgumentNullException.ThrowIfNull(destination);

        author.ThrowIfNotWritable(nameof(author));
        committer.ThrowIfNotWritable(nameof(committer));

        WriteOidHeader(destination, "tree "u8, in tree);

        for (int i = 0; i < parents.Length; ++i)
        {
            WriteOidHeader(destination, "parent "u8, in parents[i]);
        }

        author.WriteToBuffer("author "u8, destination);
        committer.WriteToBuffer("committer "u8, destination);

        if (message != null && !string.Equals(messageEncoding.WebName, "utf-8", StringComparison.OrdinalIgnoreCase))
        {
            destination.Write("encoding "u8);

            Encoding.UTF8.GetBytes(messageEncoding.WebName, destination);

            var span = destination.GetSpan(2);
            span[1] = (byte)'\n'; // Reverse order to allow the JIT to skip the second bounds check
            span[0] = (byte)'\n';
            destination.Advance(2);
        }
        else
        {
            destination.GetSpan(1)[0] = (byte)'\n';
            destination.Advance(1);
        }

        if (message != null)
        {
            messageEncoding.GetBytes(message, destination);
        }
    }

    public GitCommit GetParent(int index)
    {
        var parents = ImmutableCollectionsMarshal.AsArray(this.Parents);
        if (parents != null && (uint)index < (uint)parents.Length)
        {
            return (GitCommit)this.Repository.ObjectLookup(in parents[index], GitObjectType.Commit);
        }

        throw new IndexOutOfRangeException("Invalid parent index!");
    }

    public GitCommit NthGenerationAncestor(int n)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(n);

        if (n == 0)
            return this;

        var current = this; // No need to duplicate, objects should not be modifiable.

        while (n > 0)
        {
            current = current.GetParent(0);

            n -= 1;
        }

        return current;
    }
}