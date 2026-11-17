using System.Text;

using JetBrains.Annotations;

using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed;

/// <summary>
/// An extra header of a new commit, written after the <c>committer</c> (and <c>encoding</c>) header as
/// <c>&lt;field&gt; &lt;value&gt;</c>.
/// </summary>
/// <remarks>
/// A newline in <see cref="Value"/> is written as a continuation line (a newline followed by a space), like git
/// does for multi-line headers such as <c>gpgsig</c> or <c>mergetag</c>. A newline at the end of the value ends the
/// header line, like git does.
/// </remarks>
/// <param name="Field">
/// The header name. It may not be empty, may not contain a space, newline or NUL, and may not be one of the headers
/// the commit format reserves (<c>tree</c>, <c>parent</c>, <c>author</c>, <c>committer</c>, <c>encoding</c>).
/// </param>
/// <param name="Value">The header value, written as UTF-8. It may not contain a NUL.</param>
[PublicAPI]
public readonly record struct GitCommitHeader(string Field, string Value);

/// <summary>
/// Signs a commit that is about to be written.
/// </summary>
/// <param name="repository">The repository the commit is written to.</param>
/// <param name="commitContent">The raw contents of the commit, which is the data to sign.</param>
/// <param name="builder">Adds the signature header(s), such as <c>gpgsig</c>, to the commit.</param>
/// <returns>
/// <see langword="true"/> to write the commit with the headers added to <paramref name="builder"/>, or
/// <see langword="false"/> to write it unsigned, ignoring any headers added.
/// Throw to stop the commit from being written.
/// </returns>
public delegate bool GitCommitSigner(GitRepository repository, ReadOnlySpan<byte> commitContent, GitCommitSignatureBuilder builder);

/// <summary>
/// Creates a commit in place of the operation that would create it, for example to sign it, or to write it somewhere
/// else; used by <see cref="Rebase.GitRebaseOptions.CommitCreate"/>.
/// </summary>
/// <remarks>
/// To write the commit as given, use <see cref="GitRepository.CommitCollection"/>: <c>Create</c> or
/// <c>CreateBuffer</c> with a <see cref="string"/> message (encoded with <paramref name="messageEncoding"/>), or with
/// the bytes of a message that couldn't be decoded.
/// </remarks>
/// <param name="repository">The repository the commit is for.</param>
/// <param name="author">The author of the commit.</param>
/// <param name="committer">The committer of the commit.</param>
/// <param name="message">
/// The message: a <see cref="string"/>, or the raw bytes of a message reused from a commit that couldn't be decoded
/// (see <see cref="GitCommitMessage"/>).
/// </param>
/// <param name="messageEncoding">
/// The name of the message's encoding, for the <c>encoding</c> header; <see langword="null"/> for UTF-8.
/// </param>
/// <param name="tree">The tree of the commit.</param>
/// <param name="parents">The parents of the commit, in order.</param>
/// <returns>
/// The ID of the commit that was written, which must exist in <paramref name="repository"/>; or
/// <see langword="null"/> to have the commit written normally. Throw to stop the operation.
/// </returns>
public delegate GitObjectID? GitCommitCreateCallback(
    GitRepository repository,
    GitSignature author,
    GitSignature committer,
    GitCommitMessage message,
    string? messageEncoding,
    GitTree tree,
    ReadOnlySpan<GitCommit> parents);

/// <summary>
/// Adds headers to a commit from a <see cref="GitCommitSigner"/>. It can only be used during the callback it was
/// given to.
/// </summary>
[PublicAPI]
public sealed class GitCommitSignatureBuilder
{
    private readonly List<GitCommitHeader> headers = [];
    private bool closed;

    internal GitCommitSignatureBuilder()
    {
    }

    internal IReadOnlyList<GitCommitHeader> Headers => this.headers;

    /// <summary>
    /// Adds a header after the commit's existing headers. Headers are written in the order they are added.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The header is not valid; see <see cref="GitCommitHeader"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">The signing callback has already returned.</exception>
    public void AddHeader(string field, string value)
    {
        if (this.closed)
        {
            throw new InvalidOperationException("Headers can only be added while the signing callback runs.");
        }

        var header = new GitCommitHeader(field, value);

        GitCommit.ValidateExtraHeader(header, nameof(field), nameof(value));

        this.headers.Add(header);
    }

    internal void Close() => this.closed = true;
}

/// <summary>
/// Options for <see cref="GitRepository.CommitCollection.Create(GitSignature, GitSignature, string, GitTree, GitCommitCreateOptions?, ReadOnlySpan{GitCommit})"/>.
/// An instance can be reused for any number of commits.
/// </summary>
[PublicAPI]
public sealed class GitCommitCreateOptions
{
    /// <summary>
    /// The name of a reference to update to point to the new commit, or <see langword="null"/> to not update any.
    /// </summary>
    /// <remarks>
    /// A symbolic reference is resolved to the direct reference it points to, so <c>HEAD</c> updates the current
    /// branch. A reference that doesn't exist yet is created. One that exists must point to the first parent of the
    /// new commit, otherwise the commit is not created.
    /// </remarks>
    public string? UpdateReference { get; set; }

    /// <summary>
    /// The character encoding to write the message with, or <see langword="null"/> for UTF-8. Any other encoding
    /// is recorded in the commit's <c>encoding</c> header, by its <see cref="Encoding.WebName"/>.
    /// </summary>
    /// <remarks>
    /// The encoding has to be compatible with ASCII for NUL and newline, as git requires; UTF-16 and UTF-32 are not.
    /// </remarks>
    public Encoding? MessageEncoding { get; set; }

    /// <summary>
    /// Extra headers to write into the commit, in order; see <see cref="GitCommitHeader"/>.
    /// </summary>
    public IReadOnlyList<GitCommitHeader>? ExtraHeaders { get; set; }

    /// <summary>
    /// A callback to sign the commit, or <see langword="null"/> to not sign it.
    /// </summary>
    public GitCommitSigner? Signer { get; set; }
}

/// <summary>
/// Options for committing like <c>git commit</c> does, with
/// <see cref="GitRepository.CommitCollection.CreateFromStage"/> and its siblings. An instance can be reused for any
/// number of commits.
/// </summary>
[PublicAPI]
public sealed class GitCommitOptions
{
    /// <summary>
    /// Whether a commit without changes (with the same tree as HEAD) may be created. When <see langword="false"/>
    /// (the default), creating one throws <see cref="GitUnchangedException"/>. Amending ignores this.
    /// </summary>
    public bool AllowEmptyCommit { get; set; }

    /// <summary>
    /// The author, or <see langword="null"/> for <see cref="GitRepository.GetDefaultSignature"/> (when creating) or the
    /// author of the amended commit (when amending).
    /// </summary>
    public GitSignature? Author { get; set; }

    /// <summary>
    /// The committer, or <see langword="null"/> for <see cref="GitRepository.GetDefaultSignature"/>.
    /// </summary>
    /// <remarks>
    /// The default comes from the configuration only; the <c>GIT_COMMITTER_*</c> environment variables
    /// are not read (see <see cref="GitRepository.GetDefaultCommitterFromEnvironment"/>).
    /// </remarks>
    public GitSignature? Committer { get; set; }

    /// <inheritdoc cref="GitCommitCreateOptions.MessageEncoding"/>
    public Encoding? MessageEncoding { get; set; }

    /// <inheritdoc cref="GitCommitCreateOptions.ExtraHeaders"/>
    public IReadOnlyList<GitCommitHeader>? ExtraHeaders { get; set; }

    /// <inheritdoc cref="GitCommitCreateOptions.Signer"/>
    public GitCommitSigner? Signer { get; set; }
}
