using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using JetBrains.Annotations;

using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed;

// Creating commits.
public partial class GitRepository
{
    /// <summary>Creates commits in the repository.</summary>
    public CommitCollection Commits => new(this);

    /// <summary>Creates commits in a repository, returned by <see cref="Commits"/>.</summary>
    [PublicAPI]
    public readonly struct CommitCollection(GitRepository parentRepository)
    {
        /// <inheritdoc cref="Create(GitSignature, GitSignature, string, GitTree, GitCommitCreateOptions?, ReadOnlySpan{GitCommit})"/>
        public GitObjectID Create(
            GitSignature author,
            GitSignature committer,
            string message,
            GitTree tree,
            params ReadOnlySpan<GitCommit> parents)
        {
            return parentRepository.CommitCreate(author, committer, message, tree, null, parents);
        }

        /// <summary>
        /// Creates a commit and writes it to the object database.
        /// </summary>
        /// <remarks>
        /// The message is written as given; it is not cleaned up like <c>git commit</c> does.
        /// </remarks>
        /// <param name="author">Who wrote the change, and when.</param>
        /// <param name="committer">Who made the commit, and when.</param>
        /// <param name="message">The full message.</param>
        /// <param name="tree">The tree of the commit.</param>
        /// <param name="options">Options for the commit, or <see langword="null"/> for the defaults.</param>
        /// <param name="parents">The parents of the commit, in order; none for a root commit.</param>
        /// <returns>The ID of the new commit.</returns>
        /// <exception cref="ArgumentException">
        /// A signature can't be written into a new object; the message contains a NUL, or its encoding isn't
        /// compatible with ASCII; an extra header is invalid (see <see cref="GitCommitHeader"/>); the tree or a parent
        /// belongs to another repository; or <see cref="GitCommitCreateOptions.UpdateReference"/> exists and doesn't
        /// point to the first parent.
        /// </exception>
        public GitObjectID Create(
            GitSignature author,
            GitSignature committer,
            string message,
            GitTree tree,
            GitCommitCreateOptions? options,
            params ReadOnlySpan<GitCommit> parents)
        {
            return parentRepository.CommitCreate(author, committer, message, tree, options, parents);
        }

        /// <inheritdoc cref="Create(GitSignature, GitSignature, string, in GitObjectID, GitCommitCreateOptions?, ReadOnlySpan{GitObjectID})"/>
        public GitObjectID Create(
            GitSignature author,
            GitSignature committer,
            string message,
            in GitObjectID tree,
            params ReadOnlySpan<GitObjectID> parents)
        {
            return parentRepository.CommitCreateFromIds(author, committer, message, in tree, null, parents);
        }

        /// <summary>
        /// Creates a commit from object IDs and writes it to the object database.
        /// </summary>
        /// <remarks>
        /// When <see cref="GitOptions.StrictInputValidation"/> is enabled (the default), the tree and the parents must
        /// exist in the repository and have the right types.
        /// </remarks>
        /// <exception cref="ArgumentException">
        /// The tree or a parent is missing or has the wrong type (when validating), or any reason listed for
        /// <see cref="Create(GitSignature, GitSignature, string, GitTree, GitCommitCreateOptions?, ReadOnlySpan{GitCommit})"/>.
        /// </exception>
        /// <inheritdoc cref="Create(GitSignature, GitSignature, string, GitTree, GitCommitCreateOptions?,
        /// ReadOnlySpan{GitCommit})"/>
        public GitObjectID Create(
            GitSignature author,
            GitSignature committer,
            string message,
            in GitObjectID tree,
            GitCommitCreateOptions? options,
            params ReadOnlySpan<GitObjectID> parents)
        {
            return parentRepository.CommitCreateFromIds(author, committer, message, in tree, options, parents);
        }

        /// <inheritdoc cref="Create(GitSignature, GitSignature, ReadOnlySpan{byte}, string?, GitTree, GitCommitCreateOptions?, ReadOnlySpan{GitCommit})"/>
        public GitObjectID Create(
            GitSignature author,
            GitSignature committer,
            ReadOnlySpan<byte> message,
            string? messageEncoding,
            GitTree tree,
            params ReadOnlySpan<GitCommit> parents)
        {
            return parentRepository.CommitCreateRaw(author, committer, message, messageEncoding, tree, null, parents);
        }

        /// <summary>
        /// Creates a commit from a message that is already encoded, and writes it to the object database.
        /// </summary>
        /// <remarks>
        /// The message bytes are written as given, and <paramref name="messageEncoding"/> is written as the
        /// <c>encoding</c> header verbatim. This re-creates a message that couldn't be decoded (see
        /// <see cref="GitCommitMessage"/>), like the one given to a <see cref="GitCommitCreateCallback"/>.
        /// </remarks>
        /// <param name="author">Who wrote the change, and when.</param>
        /// <param name="committer">Who made the commit, and when.</param>
        /// <param name="message">The full message, encoded.</param>
        /// <param name="messageEncoding">
        /// The name of the message's encoding, like <see cref="GitCommit.MessageEncoding"/>; <see langword="null"/> for
        /// UTF-8 (no <c>encoding</c> header).
        /// </param>
        /// <param name="tree">The tree of the commit.</param>
        /// <param name="options">
        /// Options for the commit, or <see langword="null"/> for the defaults. Its
        /// <see cref="GitCommitCreateOptions.MessageEncoding"/> must not be set: the message is already encoded.
        /// </param>
        /// <param name="parents">The parents of the commit, in order; none for a root commit.</param>
        /// <returns>The ID of the new commit.</returns>
        /// <exception cref="ArgumentException">
        /// <see cref="GitCommitCreateOptions.MessageEncoding"/> is set, <paramref name="messageEncoding"/> is empty or
        /// contains a newline or NUL, or any reason listed for
        /// <see cref="Create(GitSignature, GitSignature, string, GitTree, GitCommitCreateOptions?, ReadOnlySpan{GitCommit})"/>.
        /// </exception>
        public GitObjectID Create(
            GitSignature author,
            GitSignature committer,
            ReadOnlySpan<byte> message,
            string? messageEncoding,
            GitTree tree,
            GitCommitCreateOptions? options,
            params ReadOnlySpan<GitCommit> parents)
        {
            return parentRepository.CommitCreateRaw(author, committer, message, messageEncoding, tree, options, parents);
        }

        /// <summary>
        /// Creates a copy of <paramref name="commitToAmend"/> with the given parts replaced, and with the same parents.
        /// Every part that is <see langword="null"/> is taken from
        /// <paramref name="commitToAmend"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// To amend a commit that isn't the tip of a branch, pass <see langword="null"/> as
        /// <paramref name="updateReference"/> and rewrite its descendants yourself.
        /// </para>
        /// <para>
        /// A kept message loses its leading newlines, a new message without an encoding is written in the
        /// encoding of <paramref name="commitToAmend"/>, and a kept message with a new encoding is not re-encoded:
        /// only its <c>encoding</c> header changes.
        /// </para>
        /// </remarks>
        /// <param name="commitToAmend">The commit to copy.</param>
        /// <param name="updateReference">
        /// The name of a reference that points to <paramref name="commitToAmend"/> (directly or through symbolic
        /// references, like <c>HEAD</c>), to update to point to the new commit; or <see langword="null"/>.
        /// </param>
        /// <param name="author">The new author.</param>
        /// <param name="committer">The new committer.</param>
        /// <param name="message">The new message.</param>
        /// <param name="messageEncoding">The new message encoding (see <see
        /// cref="GitCommitCreateOptions.MessageEncoding"/>).</param>
        /// <param name="tree">The new tree.</param>
        /// <returns>The ID of the new commit.</returns>
        /// <exception cref="GitReferenceNotFoundException"><paramref name="updateReference"/> doesn't exist.</exception>
        /// <exception cref="GitReferenceException">
        /// <paramref name="updateReference"/> doesn't point to <paramref name="commitToAmend"/>.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// <paramref name="message"/> is given without <paramref name="messageEncoding"/>, and the encoding of
        /// <paramref name="commitToAmend"/> isn't available to this process.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// <paramref name="tree"/> belongs to another repository, or the parts are invalid (see
        /// <see cref="Create(GitSignature, GitSignature, string, GitTree, GitCommitCreateOptions?,
        /// ReadOnlySpan{GitCommit})"/>).
        /// </exception>
        public GitObjectID Amend(
            GitCommit commitToAmend,
            string? updateReference,
            GitSignature? author = null,
            GitSignature? committer = null,
            string? message = null,
            Encoding? messageEncoding = null,
            GitTree? tree = null)
        {
            return parentRepository.CommitAmend(commitToAmend, updateReference, author, committer, message, messageEncoding, tree);
        }

        /// <inheritdoc cref="CreateBuffer(GitSignature, GitSignature, string, GitTree, Encoding?, ReadOnlySpan{GitCommit})"/>
        public byte[] CreateBuffer(
            GitSignature author,
            GitSignature committer,
            string message,
            GitTree tree,
            params ReadOnlySpan<GitCommit> parents)
        {
            return parentRepository.CommitCreateBuffer(author, committer, message, tree, null, parents);
        }

        /// <summary>
        /// Creates the contents of a commit without writing it, for example
        /// to sign them and pass both to <see cref="CreateWithSignature"/>.
        /// </summary>
        /// <param name="author">Who wrote the change, and when.</param>
        /// <param name="committer">Who made the commit, and when.</param>
        /// <param name="message">The full message.</param>
        /// <param name="tree">The tree of the commit.</param>
        /// <param name="messageEncoding">The message encoding (see <see
        /// cref="GitCommitCreateOptions.MessageEncoding"/>).</param>
        /// <param name="parents">The parents of the commit, in order; none for a root commit.</param>
        /// <returns>The raw contents of the commit.</returns>
        /// <exception cref="ArgumentException">
        /// The parts are invalid, see <see cref="Create(GitSignature, GitSignature, string, GitTree,
        /// GitCommitCreateOptions?, ReadOnlySpan{GitCommit})"/>.
        /// </exception>
        public byte[] CreateBuffer(
            GitSignature author,
            GitSignature committer,
            string message,
            GitTree tree,
            Encoding? messageEncoding,
            params ReadOnlySpan<GitCommit> parents)
        {
            return parentRepository.CommitCreateBuffer(author, committer, message, tree, messageEncoding, parents);
        }

        /// <inheritdoc cref="CreateBuffer(IBufferWriter{byte}, GitSignature, GitSignature, string, GitTree, Encoding?, ReadOnlySpan{GitCommit})"/>
        public void CreateBuffer(
            IBufferWriter<byte> destination,
            GitSignature author,
            GitSignature committer,
            string message,
            GitTree tree,
            params ReadOnlySpan<GitCommit> parents)
        {
            parentRepository.CommitCreateBuffer(destination, author, committer, message, tree, null, parents);
        }

        /// <summary>
        /// Writes the contents of a commit to <paramref name="destination"/> without writing the commit.
        /// </summary>
        /// <param name="destination">Where to write the raw contents of the commit.</param>
        /// <inheritdoc cref="CreateBuffer(GitSignature, GitSignature, string, GitTree, Encoding?, ReadOnlySpan{GitCommit})"/>
        /// <param name="author">Who wrote the change, and when.</param>
        /// <param name="committer">Who made the commit, and when.</param>
        /// <param name="message">The full message.</param>
        /// <param name="tree">The tree of the commit.</param>
        /// <param name="messageEncoding">The message encoding (see <see cref="GitCommitCreateOptions.MessageEncoding"/>).</param>
        /// <param name="parents">The parents of the commit, in order; none for a root commit.</param>
        public void CreateBuffer(
            IBufferWriter<byte> destination,
            GitSignature author,
            GitSignature committer,
            string message,
            GitTree tree,
            Encoding? messageEncoding,
            params ReadOnlySpan<GitCommit> parents)
        {
            parentRepository.CommitCreateBuffer(destination, author, committer, message, tree, messageEncoding, parents);
        }

        /// <summary>
        /// Creates the contents of a commit from a message that is already encoded, without writing it.
        /// </summary>
        /// <param name="author">Who wrote the change, and when.</param>
        /// <param name="committer">Who made the commit, and when.</param>
        /// <param name="message">The full message, encoded.</param>
        /// <param name="messageEncoding">
        /// The name of the message's encoding, written as the <c>encoding</c> header verbatim; <see langword="null"/>
        /// for UTF-8 (no header).
        /// </param>
        /// <param name="tree">The tree of the commit.</param>
        /// <param name="parents">The parents of the commit, in order; none for a root commit.</param>
        /// <returns>The raw contents of the commit.</returns>
        /// <exception cref="ArgumentException">
        /// <paramref name="messageEncoding"/> is empty or contains a newline or NUL, or the parts are invalid (see
        /// <see cref="Create(GitSignature, GitSignature, string, GitTree, GitCommitCreateOptions?,
        /// ReadOnlySpan{GitCommit})"/>).
        /// </exception>
        public byte[] CreateBuffer(
            GitSignature author,
            GitSignature committer,
            ReadOnlySpan<byte> message,
            string? messageEncoding,
            GitTree tree,
            params ReadOnlySpan<GitCommit> parents)
        {
            return parentRepository.CommitCreateBufferRaw(author, committer, message, messageEncoding, tree, parents);
        }

        /// <summary>
        /// Writes the contents of a commit from a message that is already encoded to <paramref name="destination"/>,
        /// without writing the commit.
        /// </summary>
        /// <param name="destination">Where to write the raw contents of the commit.</param>
        /// <inheritdoc cref="CreateBuffer(GitSignature, GitSignature, ReadOnlySpan{byte}, string?, GitTree,
        /// ReadOnlySpan{GitCommit})"/>
        /// <param name="author">Who wrote the change, and when.</param>
        /// <param name="committer">Who made the commit, and when.</param>
        /// <param name="message">The full message, encoded.</param>
        /// <param name="messageEncoding">
        /// The name of the message's encoding, written as the <c>encoding</c> header verbatim; <see langword="null"/>
        /// for UTF-8 (no header).
        /// </param>
        /// <param name="tree">The tree of the commit.</param>
        /// <param name="parents">The parents of the commit, in order; none for a root commit.</param>
        public void CreateBuffer(
            IBufferWriter<byte> destination,
            GitSignature author,
            GitSignature committer,
            ReadOnlySpan<byte> message,
            string? messageEncoding,
            GitTree tree,
            params ReadOnlySpan<GitCommit> parents)
        {
            parentRepository.CommitCreateBufferRaw(destination, author, committer, message, messageEncoding, tree, parents);
        }

        /// <summary>
        /// Writes a commit from its raw contents with a signature added as a header. No reference is updated.
        /// </summary>
        /// <remarks>
        /// The signature header is added after the existing headers. A newline in the signature is written as a
        /// continuation line (a newline followed by a space), and a newline at its end (as gpg and ssh write) ends the
        /// header, like git does. <see cref="TryExtractSignature"/> returns the signature without that last newline.
        /// </remarks>
        /// <param name="commitContent">The raw contents of the commit, as from <see cref="CreateBuffer(GitSignature,
        /// GitSignature, string, GitTree, Encoding?, ReadOnlySpan{GitCommit})"/>.</param>
        /// <param name="signature">The signature, or empty to write the commit unsigned.</param>
        /// <param name="signatureField">The header to store the signature in, or <see langword="null"/> for
        /// <c>gpgsig</c>.</param>
        /// <returns>The ID of the new commit.</returns>
        /// <exception cref="ArgumentException">
        /// <paramref name="commitContent"/> is not a valid commit, or its tree or parents are missing or have the wrong
        /// type (when <see cref="GitOptions.StrictInputValidation"/> is enabled); either contains a NUL; or
        /// <paramref name="signatureField"/> is not a valid header (see <see cref="GitCommitHeader"/>).
        /// </exception>
        public GitObjectID CreateWithSignature(ReadOnlySpan<byte> commitContent, ReadOnlySpan<byte> signature, string? signatureField = null)
        {
            return parentRepository.CommitCreateWithSignature(commitContent, signature, signatureField);
        }

        /// <summary>
        /// Extracts the signature of a commit and the data it signs.
        /// </summary>
        /// <remarks>
        /// The signed data is the commit without the signature header. Continuation lines of the signature are joined
        /// with newlines, without their leading space. Only the headers are searched (not the message).
        /// </remarks>
        /// <param name="commitId">The commit to read.</param>
        /// <param name="signature">The signature, when the commit is signed.</param>
        /// <param name="signedData">The signed data, when the commit is signed.</param>
        /// <param name="field">The header holding the signature, or <see langword="null"/> for <c>gpgsig</c>.</param>
        /// <returns>Whether the commit has the signature header.</returns>
        /// <exception cref="GitObjectNotFoundException">The object doesn't exist.</exception>
        /// <exception cref="GitObjectDatabaseException">The object isn't a commit.</exception>
        /// <exception cref="GitInvalidObjectException">The signature header is malformed.</exception>
        /// <exception cref="ArgumentException"><paramref name="field"/> is empty or contains a space, newline or
        /// NUL.</exception>
        public bool TryExtractSignature(
            in GitObjectID commitId,
            [NotNullWhen(true)] out byte[]? signature,
            [NotNullWhen(true)] out byte[]? signedData,
            string? field = null)
        {
            return parentRepository.CommitTryExtractSignature(in commitId, out signature, out signedData, field);
        }

        /// <summary>
        /// Commits the staged changes, like <c>git commit -m &lt;message&gt;</c>.
        /// </summary>
        /// <remarks>
        /// The tree is written from <see cref="Index"/>. The parents are HEAD (none when it's unborn) and the commits in
        /// <c>MERGE_HEAD</c>, and HEAD is updated to the new commit. The message is written as given.
        /// </remarks>
        /// <param name="message">The full message.</param>
        /// <param name="options">Options for the commit, or <see langword="null"/> for the defaults.</param>
        /// <returns>The ID of the new commit.</returns>
        /// <exception cref="GitUnchangedException">
        /// Nothing is staged, and <see cref="GitCommitOptions.AllowEmptyCommit"/> is not set.
        /// </exception>
        /// <exception cref="GitConfigNotFoundException">
        /// The author or committer isn't given, and <c>user.name</c> or <c>user.email</c> is not set.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// The parts are invalid, see <see cref="Create(GitSignature, GitSignature, string, GitTree,
        /// GitCommitCreateOptions?, ReadOnlySpan{GitCommit})"/>.
        /// </exception>
        public GitObjectID CreateFromStage(string message, GitCommitOptions? options = null)
        {
            return parentRepository.CommitCreateFromStage(message, options);
        }

        /// <summary>
        /// Commits <paramref name="tree"/> on top of HEAD.
        /// </summary>
        /// <remarks>
        /// Like <see cref="CreateFromStage"/>, but with the given tree instead of the index.
        /// </remarks>
        /// <param name="tree">The tree of the commit.</param>
        /// <exception cref="GitUnchangedException">
        /// <paramref name="tree"/> is the tree of HEAD, and <see cref="GitCommitOptions.AllowEmptyCommit"/> is not set.
        /// </exception>
        /// <inheritdoc cref="CreateFromStage"/>
        /// <param name="message">The full message.</param>
        /// <param name="options">Options for the commit, or <see langword="null"/> for the defaults.</param>
        public GitObjectID CreateFromTree(GitTree tree, string message, GitCommitOptions? options = null)
        {
            return parentRepository.CommitCreateFromTree(tree, message, options);
        }

        /// <summary>
        /// Replaces the HEAD commit with one of the staged changes, like <c>git commit --amend</c>.
        /// </summary>
        /// <remarks>
        /// The new commit has the parents of the HEAD commit, and HEAD is updated to it. The author defaults to that of
        /// the HEAD commit and the committer to <see cref="GitRepository.GetDefaultSignature"/>. Without a message, the
        /// HEAD commit's message (without its leading newlines) and encoding are kept, whatever
        /// <see cref="GitCommitOptions.MessageEncoding"/> says.
        /// </remarks>
        /// <param name="message">The new message, or <see langword="null"/> to keep the message of the HEAD commit.</param>
        /// <param name="options">Options for the commit, or <see langword="null"/> for the defaults.</param>
        /// <returns>The ID of the new commit.</returns>
        /// <exception cref="GitReferenceException">HEAD is unborn.</exception>
        /// <exception cref="GitConfigNotFoundException">
        /// The committer isn't given, and <c>user.name</c> or <c>user.email</c> is not set.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// The parts are invalid, see <see cref="Create(GitSignature, GitSignature, string, GitTree,
        /// GitCommitCreateOptions?, ReadOnlySpan{GitCommit})"/>.
        /// </exception>
        public GitObjectID AmendFromStage(string? message = null, GitCommitOptions? options = null)
        {
            return parentRepository.CommitAmendFromStage(message, options);
        }

        /// <summary>
        /// Replaces the HEAD commit with one of <paramref name="tree"/>.
        /// </summary>
        /// <remarks>
        /// Like <see cref="AmendFromStage"/>, but with the given tree instead of the index.
        /// </remarks>
        /// <param name="tree">The tree of the new commit.</param>
        /// <inheritdoc cref="AmendFromStage"/>
        /// <param name="message">The new message, or <see langword="null"/> to keep the message of the HEAD commit.</param>
        /// <param name="options">Options for the commit, or <see langword="null"/> for the defaults.</param>
        public GitObjectID AmendFromTree(GitTree tree, string? message = null, GitCommitOptions? options = null)
        {
            return parentRepository.CommitAmendFromTree(tree, message, options);
        }
    }

    /// <summary>
    /// Implements <see cref="CommitCollection.Create(GitSignature, GitSignature, string, GitTree, GitCommitCreateOptions?, ReadOnlySpan{GitCommit})"/>.
    /// </summary>
    internal GitObjectID CommitCreate(
        GitSignature author,
        GitSignature committer,
        string message,
        GitTree tree,
        GitCommitCreateOptions? options,
        ReadOnlySpan<GitCommit> parents)
    {
        ArgumentNullException.ThrowIfNull(message);
        this.ThrowIfNotOwned(tree, nameof(tree));

        var parentIds = new GitObjectID[parents.Length];

        for (int i = 0; i < parents.Length; ++i)
        {
            this.ThrowIfNotOwned(parents[i], nameof(parents));
            parentIds[i] = parents[i].ObjectID;
        }

        // The objects are known to exist, so they aren't validated again
        return this.CreateCommit(author, committer, message, in tree.ObjectID, parentIds, options, false);
    }

    /// <summary>
    /// Implements <see cref="CommitCollection.Create(GitSignature, GitSignature, string, in GitObjectID, GitCommitCreateOptions?, ReadOnlySpan{GitObjectID})"/>.
    /// </summary>
    internal GitObjectID CommitCreateFromIds(
        GitSignature author,
        GitSignature committer,
        string message,
        in GitObjectID tree,
        GitCommitCreateOptions? options,
        ReadOnlySpan<GitObjectID> parents)
    {
        ArgumentNullException.ThrowIfNull(message);

        return this.CreateCommit(author, committer, message, in tree, parents, options, true);
    }

    /// <summary>
    /// Implements <see cref="CommitCollection.CreateFromStage"/>.
    /// </summary>
    internal GitObjectID CommitCreateFromStage(string message, GitCommitOptions? options)
    {
        ArgumentNullException.ThrowIfNull(message);

        var index = this.Index;

        if (options is not { AllowEmptyCommit: true })
        {
            this.ThrowIfEmptyCommit(null, index);
        }

        var treeId = index.WriteTree(this);

        return this.CommitFromTree(this.Objects.LookupTree(in treeId), message, options);
    }

    /// <summary>
    /// Implements <see cref="CommitCollection.CreateFromTree"/>.
    /// </summary>
    internal GitObjectID CommitCreateFromTree(GitTree tree, string message, GitCommitOptions? options)
    {
        ArgumentNullException.ThrowIfNull(message);
        this.ThrowIfNotOwned(tree, nameof(tree));

        if (options is not { AllowEmptyCommit: true })
        {
            this.ThrowIfEmptyCommit(tree, null);
        }

        return this.CommitFromTree(tree, message, options);
    }

    /// <summary>
    /// Implements <see cref="CommitCollection.AmendFromStage"/>.
    /// </summary>
    internal GitObjectID CommitAmendFromStage(string? message, GitCommitOptions? options)
    {
        var treeId = this.Index.WriteTree(this);

        return this.CommitAmendFromTree(this.Objects.LookupTree(in treeId), message, options);
    }

    /// <summary>
    /// Implements <see cref="CommitCollection.AmendFromTree"/>.
    /// </summary>
    internal GitObjectID CommitAmendFromTree(GitTree tree, string? message, GitCommitOptions? options)
    {
        this.ThrowIfNotOwned(tree, nameof(tree));

        var head = this.GetHead() ?? throw new GitReferenceException("Cannot amend: HEAD is unborn.");
        var headCommit = (GitCommit)head.Peel(GitObjectType.Commit);

        var author = options?.Author ?? headCommit.Author;
        var committer = options?.Committer ?? this.GetDefaultSignature();

        byte[] messageBytes;
        string? encodingName;

        if (message != null)
        {
            var encoding = options?.MessageEncoding ?? Encoding.UTF8;

            messageBytes = EncodeMessage(message, encoding, nameof(message));
            encodingName = GetEncodingHeaderName(encoding);
        }
        else
        {
            // The message and its encoding are taken from the HEAD commit, overriding the encoding in the options
            messageBytes = headCommit.GetMessageBytesWithoutLeadingNewlines().ToArray();
            encodingName = headCommit.MessageEncoding;
        }

        var commitId = this.CreateCommitCore(
            null,
            author,
            committer,
            messageBytes,
            encodingName,
            in tree.ObjectID,
            headCommit.Parents.AsSpan(),
            options?.ExtraHeaders,
            options?.Signer,
            false);

        this.ReferenceUpdateForCommit(head, head.ReferenceName, in commitId, "commit");

        return commitId;
    }

    /// <summary>
    /// Commits <paramref name="tree"/> with HEAD and <c>MERGE_HEAD</c> as parents, updating HEAD.
    /// </summary>
    private GitObjectID CommitFromTree(GitTree tree, string message, GitCommitOptions? options)
    {
        var author = options?.Author;
        var committer = options?.Committer;

        if (author == null || committer == null)
        {
            var defaultSignature = this.GetDefaultSignature();

            author ??= defaultSignature;
            committer ??= defaultSignature;
        }

        var encoding = options?.MessageEncoding ?? Encoding.UTF8;
        byte[] messageBytes = EncodeMessage(message, encoding, nameof(message));

        return this.CreateCommitCore(
            Constants.GitHeadFile,
            author.Value,
            committer.Value,
            messageBytes,
            GetEncodingHeaderName(encoding),
            in tree.ObjectID,
            Array.ConvertAll(this.GetCommitParents(), static commit => commit.ObjectID),
            options?.ExtraHeaders,
            options?.Signer,
            false);
    }

    /// <summary>
    /// The parents a commit made now would have: the commit HEAD points at (none when HEAD is unborn), then the
    /// commits in <c>MERGE_HEAD</c>, in order.
    /// </summary>
    /// <exception cref="GitObjectNotFoundException">A <c>MERGE_HEAD</c> entry isn't in the object database.</exception>
    public GitCommit[] GetCommitParents()
    {
        var head = this.GetHead();

        if (head == null)
        {
            return [];
        }

        var parents = new List<GitCommit> { (GitCommit)head.Peel(GitObjectType.Commit) };

        foreach (var mergeHead in this.EnumerateMergeHeads())
        {
            // Each one is looked up as a commit
            parents.Add(this.Objects.LookupCommit(in mergeHead));
        }

        return [.. parents];
    }

    /// <summary>
    /// Throws when <paramref name="tree"/> (or the tree of
    /// <paramref name="index"/>) is the tree of HEAD.
    /// </summary>
    private void ThrowIfEmptyCommit(GitTree? tree, GitIndex? index)
    {
        // An unborn HEAD compares as an empty tree
        var headTree = this.GetHead() is { } head ? (GitTree)head.Peel(GitObjectType.Tree) : null;

        var diff = tree != null
            ? GitDiff.TreeToTree(this, headTree, tree)
            : GitDiff.TreeToIndex(this, headTree, index);

        if (diff.Count == 0)
        {
            throw new GitUnchangedException("No changes are staged for commit.");
        }
    }

    /// <summary>
    /// Creates a commit with a message given as a string (test helper; see <see cref="CommitCollection"/>).
    /// </summary>
    internal GitObjectID CreateCommitInternal(
        string? updateRef,
        GitSignature author,
        GitSignature committer,
        string message,
        Encoding? messageEncoding,
        in GitObjectID tree,
        ReadOnlySpan<GitObjectID> parents,
        bool validate)
    {
        var options = new GitCommitCreateOptions { UpdateReference = updateRef, MessageEncoding = messageEncoding };

        return this.CreateCommit(author, committer, message, in tree, parents, options, validate);
    }

    private GitObjectID CreateCommit(
        GitSignature author,
        GitSignature committer,
        string message,
        in GitObjectID tree,
        ReadOnlySpan<GitObjectID> parents,
        GitCommitCreateOptions? options,
        bool validate)
    {
        var encoding = options?.MessageEncoding ?? Encoding.UTF8;
        byte[] messageBytes = EncodeMessage(message, encoding, nameof(message));

        return this.CreateCommitCore(
            options?.UpdateReference,
            author,
            committer,
            messageBytes,
            GetEncodingHeaderName(encoding),
            in tree,
            parents,
            options?.ExtraHeaders,
            options?.Signer,
            validate);
    }

    /// <summary>
    /// Implements <see cref="CommitCollection.Amend"/>.
    /// </summary>
    internal GitObjectID CommitAmend(
        GitCommit commitToAmend,
        string? updateReference,
        GitSignature? author,
        GitSignature? committer,
        string? message,
        Encoding? messageEncoding,
        GitTree? tree)
    {
        ArgumentNullException.ThrowIfNull(commitToAmend);
        this.ThrowIfNotOwned(commitToAmend, nameof(commitToAmend));

        if (tree != null)
        {
            this.ThrowIfNotOwned(tree, nameof(tree));
        }

        // The encoding header: a new encoding replaces it; otherwise the stored name is kept verbatim
        string? encodingName = messageEncoding != null ? GetEncodingHeaderName(messageEncoding) : commitToAmend.MessageEncoding;
        byte[] messageBytes;

        if (message != null)
        {
            var encoding = messageEncoding;

            if (encoding == null && commitToAmend.MessageEncoding is { } storedName)
            {
                encoding = GitCommit.TryGetStrictEncoding(storedName)
                    ?? throw new NotSupportedException(
                        $"Cannot write the new message in the encoding '{storedName}' of the commit '{commitToAmend.ObjectID}': it is not available through `System.Text.Encoding.GetEncoding(string name)`. Pass the encoding to use, or register it with Encoding.RegisterProvider().");
            }

            messageBytes = EncodeMessage(message, encoding ?? Encoding.UTF8, nameof(message));
        }
        else
        {
            messageBytes = commitToAmend.GetMessageBytesWithoutLeadingNewlines().ToArray();
        }

        GitReference? reference = null;

        if (updateReference != null)
        {
            reference = this.ReferenceLookupResolved(updateReference, 5);

            if (reference is not { ReferenceType: GitReferenceType.Direct })
            {
                throw new GitReferenceNotFoundException($"The reference '{updateReference}' to update does not exist.");
            }

            if (!GitObjectID.Equals(in reference.DirectTarget, in commitToAmend.ObjectID))
            {
                throw new GitReferenceException(
                    $"The commit to amend '{commitToAmend.ObjectID}' is not the tip of '{reference.ReferenceName}'.");
            }
        }

        var commitId = this.CreateCommitCore(
            null,
            author ?? commitToAmend.Author,
            committer ?? commitToAmend.Committer,
            messageBytes,
            encodingName,
            in (tree ?? commitToAmend.GetTree()).ObjectID,
            commitToAmend.Parents.AsSpan(),
            null,
            null,
            false);

        if (reference != null)
        {
            this.ReferenceUpdateForCommit(reference, reference.ReferenceName, in commitId, "commit");
        }

        return commitId;
    }

    /// <summary>
    /// Validates, writes the commit, signs it, and updates the reference.
    /// </summary>
    private GitObjectID CreateCommitCore(
        string? updateRef,
        GitSignature author,
        GitSignature committer,
        ReadOnlySpan<byte> message,
        string? encodingName,
        in GitObjectID tree,
        ReadOnlySpan<GitObjectID> parents,
        IReadOnlyList<GitCommitHeader>? extraHeaders,
        GitCommitSigner? signer,
        bool validate)
    {
        ValidateCommitParts(author, committer, message, encodingName, extraHeaders);

        GitReference? reference = null;

        if (updateRef != null)
        {
            reference = this.ReferenceLookupResolved(updateRef, 10);

            Debug.Assert(reference == null || reference.ReferenceType == GitReferenceType.Direct);
        }

        this.ValidateTreeAndParents(in tree, parents, reference, validate);

        using var header = new ArrayPoolBufferWriter<byte>();

        GitCommit.WriteCommitHeader(header, author, committer, encodingName, in tree, parents, extraHeaders);

        using var buffer = new ArrayPoolBufferWriter<byte>(header.WrittenCount + 1 + message.Length);

        WriteContent(buffer, header.WrittenSpan, message);

        if (signer != null)
        {
            var builder = new GitCommitSignatureBuilder();
            bool signed;

            try
            {
                signed = signer(this, buffer.WrittenSpan, builder);
            }
            finally
            {
                builder.Close();
            }

            if (signed && builder.Headers.Count > 0)
            {
                // The headers go after the existing ones
                for (int i = 0; i < builder.Headers.Count; ++i)
                {
                    GitCommit.WriteHeaderField(header, builder.Headers[i].Field, builder.Headers[i].Value);
                }

                buffer.Clear();
                WriteContent(buffer, header.WrittenSpan, message);
            }
        }

        var odb = this.ObjectDatabase;

        odb.Freshen(in tree);

        var commitId = odb.Write(buffer.WrittenSpan, GitObjectType.Commit);

        if (updateRef != null)
        {
            this.ReferenceUpdateForCommit(reference, updateRef, in commitId, "commit");
        }

        return commitId;

        static void WriteContent(ArrayPoolBufferWriter<byte> destination, ReadOnlySpan<byte> header, ReadOnlySpan<byte> message)
        {
            destination.Write(header);
            destination.Write("\n"u8);
            destination.Write(message);
        }
    }

    /// <summary>
    /// Checks the parts of a new commit that don't depend on the repository.
    /// </summary>
    private static void ValidateCommitParts(
        GitSignature author,
        GitSignature committer,
        ReadOnlySpan<byte> message,
        string? encodingName,
        IReadOnlyList<GitCommitHeader>? extraHeaders)
    {
        author.ThrowIfNotWritable(nameof(author));
        committer.ThrowIfNotWritable(nameof(committer));

        // git refuses a message with a NUL outright
        if (message.Contains((byte)0))
        {
            throw new ArgumentException("A commit message can not contain a NUL.", nameof(message));
        }

        if (encodingName != null && (encodingName.Length == 0 || encodingName.AsSpan().IndexOfAny("\n\0") >= 0))
        {
            throw new ArgumentException($"The message encoding name '{encodingName}' can not be written into a commit.", "messageEncoding");
        }

        if (extraHeaders != null)
        {
            for (int i = 0; i < extraHeaders.Count; ++i)
            {
                GitCommit.ValidateExtraHeader(extraHeaders[i], nameof(extraHeaders), nameof(extraHeaders));
            }
        }
    }

    /// <summary>
    /// Implements <see cref="CommitCollection.CreateBuffer(IBufferWriter{byte}, GitSignature, GitSignature, string,
    /// GitTree, Encoding?, ReadOnlySpan{GitCommit})"/>.
    /// </summary>
    internal void CommitCreateBuffer(
        IBufferWriter<byte> destination,
        GitSignature author,
        GitSignature committer,
        string message,
        GitTree tree,
        Encoding? messageEncoding,
        ReadOnlySpan<GitCommit> parents)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(message);
        this.ThrowIfNotOwned(tree, nameof(tree));

        var parentIds = new GitObjectID[parents.Length];

        for (int i = 0; i < parents.Length; ++i)
        {
            this.ThrowIfNotOwned(parents[i], nameof(parents));
            parentIds[i] = parents[i].ObjectID;
        }

        var encoding = messageEncoding ?? Encoding.UTF8;
        byte[] messageBytes = EncodeMessage(message, encoding, nameof(message));

        this.WriteCommitBuffer(destination, author, committer, messageBytes, GetEncodingHeaderName(encoding), in tree.ObjectID, parentIds);
    }

    /// <summary>
    /// Implements <see cref="CommitCollection.CreateBuffer(IBufferWriter{byte}, GitSignature, GitSignature, ReadOnlySpan{byte}, string?, GitTree, ReadOnlySpan{GitCommit})"/>.
    /// </summary>
    internal void CommitCreateBufferRaw(
        IBufferWriter<byte> destination,
        GitSignature author,
        GitSignature committer,
        ReadOnlySpan<byte> message,
        string? messageEncoding,
        GitTree tree,
        ReadOnlySpan<GitCommit> parents)
    {
        ArgumentNullException.ThrowIfNull(destination);

        var parentIds = this.GetOwnedIds(tree, parents);

        this.WriteCommitBuffer(destination, author, committer, message, messageEncoding, in tree.ObjectID, parentIds);
    }

    /// <summary>
    /// Implements <see cref="CommitCollection.CreateBuffer(GitSignature, GitSignature, ReadOnlySpan{byte}, string?, GitTree, ReadOnlySpan{GitCommit})"/>.
    /// </summary>
    internal byte[] CommitCreateBufferRaw(
        GitSignature author,
        GitSignature committer,
        ReadOnlySpan<byte> message,
        string? messageEncoding,
        GitTree tree,
        ReadOnlySpan<GitCommit> parents)
    {
        using var buffer = new ArrayPoolBufferWriter<byte>();

        this.CommitCreateBufferRaw(buffer, author, committer, message, messageEncoding, tree, parents);

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// Implements <see cref="CommitCollection.Create(GitSignature, GitSignature, ReadOnlySpan{byte}, string?, GitTree, GitCommitCreateOptions?, ReadOnlySpan{GitCommit})"/>.
    /// </summary>
    internal GitObjectID CommitCreateRaw(
        GitSignature author,
        GitSignature committer,
        ReadOnlySpan<byte> message,
        string? messageEncoding,
        GitTree tree,
        GitCommitCreateOptions? options,
        ReadOnlySpan<GitCommit> parents)
    {
        if (options?.MessageEncoding != null)
        {
            throw new ArgumentException(
                "The message is already encoded: pass the name of its encoding instead of GitCommitCreateOptions.MessageEncoding.",
                nameof(options));
        }

        var parentIds = this.GetOwnedIds(tree, parents);

        // The objects are known to exist, so they aren't validated again
        return this.CreateCommitCore(
            options?.UpdateReference,
            author,
            committer,
            message,
            messageEncoding,
            in tree.ObjectID,
            parentIds,
            options?.ExtraHeaders,
            options?.Signer,
            false);
    }

    /// <summary>
    /// Writes a commit with an encoded message, signed by <paramref name="signer"/> (when given), without updating any
    /// reference; for the operations that create commits themselves (like rebase).
    /// </summary>
    internal GitObjectID CommitCreateEncoded(
        GitSignature author,
        GitSignature committer,
        ReadOnlySpan<byte> message,
        string? messageEncoding,
        GitTree tree,
        ReadOnlySpan<GitObjectID> parents,
        GitCommitSigner? signer)
    {
        return this.CreateCommitCore(null, author, committer, message, messageEncoding, in tree.ObjectID, parents, null, signer, false);
    }

    /// <summary>
    /// The ids of <paramref name="parents"/>, after checking that they and <paramref name="tree"/> belong to this
    /// repository.
    /// </summary>
    private GitObjectID[] GetOwnedIds(GitTree tree, ReadOnlySpan<GitCommit> parents)
    {
        this.ThrowIfNotOwned(tree, nameof(tree));

        var parentIds = new GitObjectID[parents.Length];

        for (int i = 0; i < parents.Length; ++i)
        {
            this.ThrowIfNotOwned(parents[i], nameof(parents));
            parentIds[i] = parents[i].ObjectID;
        }

        return parentIds;
    }

    /// <summary>
    /// Writes the contents of a commit, after the message is encoded.
    /// </summary>
    private void WriteCommitBuffer(
        IBufferWriter<byte> destination,
        GitSignature author,
        GitSignature committer,
        ReadOnlySpan<byte> message,
        string? encodingName,
        in GitObjectID tree,
        ReadOnlySpan<GitObjectID> parentIds)
    {
        ValidateCommitParts(author, committer, message, encodingName, null);

        // The tree and parents are validated here, although the objects are known to exist
        this.ValidateTreeAndParents(in tree, parentIds, null, true);

        GitCommit.WriteCommitHeader(destination, author, committer, encodingName, in tree, parentIds, null);
        destination.Write("\n"u8);
        destination.Write(message);
    }

    /// <summary>
    /// Implements <see cref="CommitCollection.CreateBuffer(GitSignature, GitSignature, string, GitTree, Encoding?, ReadOnlySpan{GitCommit})"/>.
    /// </summary>
    internal byte[] CommitCreateBuffer(
        GitSignature author,
        GitSignature committer,
        string message,
        GitTree tree,
        Encoding? messageEncoding,
        ReadOnlySpan<GitCommit> parents)
    {
        using var buffer = new ArrayPoolBufferWriter<byte>();

        this.CommitCreateBuffer(buffer, author, committer, message, tree, messageEncoding, parents);

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// Implements <see cref="CommitCollection.CreateWithSignature"/>.
    /// </summary>
    internal GitObjectID CommitCreateWithSignature(ReadOnlySpan<byte> commitContent, ReadOnlySpan<byte> signature, string? signatureField)
    {
        signatureField ??= "gpgsig";

        GitCommit.ValidateExtraHeader(new GitCommitHeader(signatureField, ""), nameof(signatureField), nameof(signature));

        // Neither may contain a NUL
        if (commitContent.Contains((byte)0))
        {
            throw new ArgumentException("The commit content can not contain a NUL.", nameof(commitContent));
        }

        if (signature.Contains((byte)0))
        {
            throw new ArgumentException("The signature can not contain a NUL.", nameof(signature));
        }

        // The first step is to verify that the content is a commit, and that its tree and parents exist
        if (!GitCommit.TryParseTreeAndParents(commitContent, this.ObjectIdType, out var tree, out var parents))
        {
            throw new ArgumentException("The commit content is not a valid commit.", nameof(commitContent));
        }

        this.ValidateTreeAndParents(in tree, parents, null, true);

        if (signature.IsEmpty)
        {
            return this.ObjectDatabase.Write(commitContent, GitObjectType.Commit);
        }

        // The signature goes after the last header line
        int headerEnd = commitContent.IndexOf("\n\n"u8);

        if (headerEnd < 0)
        {
            throw new ArgumentException("The commit content is malformed: it has no blank line after its headers.", nameof(commitContent));
        }

        headerEnd++;

        using var buffer = new ArrayPoolBufferWriter<byte>(commitContent.Length + signatureField.Length + signature.Length + 64);

        buffer.Write(commitContent[..headerEnd]);
        GitCommit.WriteHeaderField(buffer, signatureField, signature);
        buffer.Write(commitContent[headerEnd..]);

        return this.ObjectDatabase.Write(buffer.WrittenSpan, GitObjectType.Commit);
    }

    /// <summary>
    /// Implements <see cref="CommitCollection.TryExtractSignature"/>.
    /// </summary>
    internal bool CommitTryExtractSignature(
        in GitObjectID commitId,
        [NotNullWhen(true)] out byte[]? signature,
        [NotNullWhen(true)] out byte[]? signedData,
        string? field)
    {
        field ??= "gpgsig";

        if (field.Length == 0 || field.AsSpan().IndexOfAny(" \n\0") >= 0)
        {
            throw new ArgumentException($"The header field '{field}' is empty or contains a space, newline or NUL.", nameof(field));
        }

        var odbObject = this.ObjectDatabase.Read(in commitId)
            ?? throw new GitObjectNotFoundException($"The object '{commitId}' does not exist.");

        if (odbObject.ObjectType != GitObjectType.Commit)
        {
            GitObject.ThrowObjectTypeMismatch();
        }

        var data = odbObject.ObjectData;

        Span<byte> prefixBuffer = stackalloc byte[256];
        ReadOnlySpan<byte> prefix = GetFieldPrefix(field, prefixBuffer);

        using var signed = new ArrayPoolBufferWriter<byte>(Math.Max(data.Length, 1));
        int pos = 0;

        while (true)
        {
            int lf = data[pos..].IndexOf((byte)'\n');

            // The search ends with the headers, like git does
            if (lf <= 0)
            {
                break;
            }

            var line = data.Slice(pos, lf);
            int next = pos + lf + 1;

            if (!line.StartsWith(prefix))
            {
                signed.Write(data.Slice(pos, lf + 1));
                pos = next;
                continue;
            }

            using var value = new ArrayPoolBufferWriter<byte>();

            value.Write(line[prefix.Length..]);

            // Continuation lines start with a space
            while (next < data.Length && data[next] == (byte)' ')
            {
                int eol = data[(next + 1)..].IndexOf((byte)'\n');

                if (eol < 0)
                {
                    throw new GitInvalidObjectException($"The commit '{commitId}' has a malformed '{field}' header.");
                }

                value.Write("\n"u8);
                value.Write(data.Slice(next + 1, eol));
                next += eol + 2;
            }

            signed.Write(data[next..]);

            signature = value.WrittenSpan.ToArray();
            signedData = signed.WrittenSpan.ToArray();
            return true;
        }

        signature = null;
        signedData = null;
        return false;

        static ReadOnlySpan<byte> GetFieldPrefix(string field, Span<byte> buffer)
        {
            int length = Encoding.UTF8.GetByteCount(field) + 1;
            var prefix = length <= buffer.Length ? buffer[..length] : new byte[length];

            Encoding.UTF8.GetBytes(field, prefix);
            prefix[^1] = (byte)' ';

            return prefix;
        }
    }

    private void ValidateTreeAndParents(in GitObjectID tree, ReadOnlySpan<GitObjectID> parents, GitReference? currentTip, bool validate)
    {
        if (validate)
        {
            if (!this.IsValidObjectId(in tree, GitObjectType.Tree))
            {
                throw new ArgumentException("Tree object id is not valid!");
            }

            for (int i = 0; i < parents.Length; ++i)
            {
                if (!this.IsValidObjectId(in parents[i], GitObjectType.Commit))
                {
                    throw new ArgumentException("Parent object id is not valid!");
                }
            }
        }

        if (currentTip != null && (parents.Length == 0 || !GitObjectID.Equals(in currentTip.DirectTarget, in parents[0])))
        {
            throw new ArgumentException($"Current tip of branch '{currentTip.ReferenceName}' does not match the first parent in the commit parent list.");
        }
    }

    /// <summary>
    /// Encodes a message, checking that the encoding writes NUL and newline as single ASCII bytes (UTF-16 and UTF-32
    /// can't be used for commit messages).
    /// </summary>
    internal static byte[] EncodeMessage(string message, Encoding encoding, string paramName)
    {
        Span<byte> probe = stackalloc byte[16];

        if (encoding.GetByteCount("\0\n") != 2 || encoding.GetBytes("\0\n", probe) != 2 || probe[0] != 0 || probe[1] != (byte)'\n')
        {
            throw new ArgumentException($"The encoding '{encoding.WebName}' can not be used for commit messages, as it is not compatible with ASCII.", paramName);
        }

        return encoding.GetBytes(message);
    }

    /// <summary>
    /// The name to write into the <c>encoding</c> header, or <see langword="null"/> for UTF-8, which needs none.
    /// </summary>
    internal static string? GetEncodingHeaderName(Encoding encoding)
    {
        return string.Equals(encoding.WebName, "utf-8", StringComparison.OrdinalIgnoreCase) ? null : encoding.WebName;
    }

    internal void ThrowIfNotOwned(GitObject obj, string paramName)
    {
        ArgumentNullException.ThrowIfNull(obj, paramName);

        if (!ReferenceEquals(obj.Repository, this))
        {
            throw new ArgumentException($"The object '{obj.ObjectID}' belongs to another repository.", paramName);
        }
    }
}
