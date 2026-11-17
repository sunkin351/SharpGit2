using System.Globalization;
using System.Text;

using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Merge;
using SharpGit2.Managed.Notes;
using SharpGit2.Managed.Submodule;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Rebase;

/// <summary>
/// The rebase operations: starting, stepping, committing, finishing and aborting rebases, and their state files.
/// </summary>
internal static class GitRebases
{
    private const string RebaseApplyDirectory = "rebase-apply";
    private const string RebaseMergeDirectory = "rebase-merge";

    private const string HeadNameFile = "head-name";
    private const string OrigHeadFile = "orig-head";
    private const string HeadFile = "head";
    private const string OntoFile = "onto";
    private const string OntoNameFile = "onto_name";
    private const string QuietFile = "quiet";
    private const string InteractiveFile = "interactive";

    private const string MessageNumberFile = "msgnum";
    private const string EndFile = "end";
    private const string CurrentFile = "current";
    private const string RewrittenFile = "rewritten";

    private const string OrigDetachedHead = "detached HEAD";

    // The ref that records the HEAD before a rebase: ORIG_HEAD.
    private const string OrigHeadReference = "ORIG_HEAD";

    // File modes of the rebase directory and its files.
    private const UnixFileMode RebaseDirectoryMode = (UnixFileMode)0b111_111_111;
    private const UnixFileMode RebaseFileMode = (UnixFileMode)0b110_110_110;

    // ASCII whitespace, trimmed from the ends of the state file contents.
    private static readonly char[] AsciiWhitespace = [' ', '\t', '\n', '\v', '\f', '\r'];

    /// <summary>
    /// The kinds of rebase: merge-style, or in memory.
    /// </summary>
    internal enum RebaseType
    {
        None = 0,
        Apply = 1,
        Merge = 2,
        Interactive = 3,
    }

    /// <summary>
    /// Starts a rebase: checks the repository and the commits, writes the state, and sets up the operations.
    /// </summary>
    internal static GitRebase Init(
        GitRepository repo,
        GitAnnotatedCommit? branch,
        GitAnnotatedCommit? upstream,
        GitAnnotatedCommit? onto,
        GitRebaseOptions? givenOptions)
    {
        if (upstream == null && onto == null)
        {
            throw new ArgumentException("The upstream or the onto commit must be given.", nameof(upstream));
        }

        ThrowIfNotOwned(repo, branch, nameof(branch));
        ThrowIfNotOwned(repo, upstream, nameof(upstream));
        ThrowIfNotOwned(repo, onto, nameof(onto));

        onto ??= upstream!;

        bool inMemory = givenOptions?.InMemory == true;

        if (!inMemory)
        {
            if (repo.IsBare)
            {
                // The repository must not be bare.
                throw new GitBareRepositoryException("cannot rebase. This operation is not allowed against bare repositories.");
            }

            EnsureNotInProgress(repo);
            EnsureNotDirty(repo, true, true, false);
        }

        if (branch == null)
        {
            // Look up HEAD and the commit it points to, which the rebase starts from.
            var head = repo.GetHead() ?? throw new GitUnbornBranchException(
                $"reference '{repo.References.Lookup(Constants.GitHeadFile).SymbolicTarget}' not found");

            branch = repo.GetAnnotatedCommit(head);
        }

        var rebase = Alloc(repo, givenOptions);

        rebase.IsInMemory = inMemory;
        rebase.Type = RebaseType.Merge;

        try
        {
            InitOperations(rebase, branch, upstream, onto);

            if (inMemory)
            {
                InitInMemory(rebase, onto);
            }
            else
            {
                InitMerge(rebase, branch, onto);
            }
        }
        catch
        {
            Cleanup(rebase);
            throw;
        }

        return rebase;
    }

    /// <summary>
    /// Opens the rebase in progress, from its state files.
    /// </summary>
    internal static GitRebase Open(GitRepository repo, GitRebaseOptions? givenOptions)
    {
        var rebase = Alloc(repo, givenOptions);

        rebase.Type = GetStateType(repo, out string? statePath);

        if (rebase.Type == RebaseType.None)
        {
            throw new GitRebaseNotFoundException("there is no rebase in progress");
        }

        rebase.StatePath = statePath;

        string origHeadName = ReadRequiredFile(rebase, HeadNameFile);

        if (origHeadName == OrigDetachedHead)
        {
            rebase.HeadDetached = true;
        }

        // Older git versions wrote 'head' here, so that is accepted too.
        if (!TryReadOid(rebase, OrigHeadFile, out rebase.OrigHeadId)
            && !TryReadOid(rebase, HeadFile, out rebase.OrigHeadId))
        {
            throw MissingFile(OrigHeadFile);
        }

        if (!TryReadOid(rebase, OntoFile, out rebase.OntoIdField))
        {
            throw MissingFile(OntoFile);
        }

        if (!rebase.HeadDetached)
        {
            rebase.OrigHeadName = origHeadName;
        }

        switch (rebase.Type)
        {
            case RebaseType.Interactive:
                throw new GitRebaseException("interactive rebase is not supported");
            case RebaseType.Merge:
                OpenMerge(rebase);
                break;
            case RebaseType.Apply:
                throw new GitRebaseException("patch application rebase is not supported");
        }

        return rebase;
    }

    /// <summary>
    /// Aborts the rebase: HEAD goes back to the original branch (or commit), and the index and working directory
    /// are reset to it.
    /// </summary>
    internal static void Abort(GitRebase rebase)
    {
        if (rebase.IsInMemory)
        {
            return;
        }

        var repo = rebase.Repository;

        if (rebase.HeadDetached)
        {
            repo.ReferenceCreate(Constants.GitHeadFile, in rebase.OrigHeadId, true, "rebase: aborting");
        }
        else
        {
            repo.ReferenceCreate(Constants.GitHeadFile, rebase.OrigHeadName!, true, "rebase: aborting");
        }

        var origHeadCommit = (GitCommit)repo.ObjectLookup(in rebase.OrigHeadId, GitObjectType.Commit);

        if (!repo.Reset(origHeadCommit, GitResetType.Hard, rebase.Options.CheckoutOptions))
        {
            // The error from the notification callback is returned, and the rebase state is kept.
            throw new OperationCanceledException("The checkout was canceled by its notification callback.");
        }

        Cleanup(rebase);
    }

    /// <summary>
    /// Applies the next operation: merges the changes of its commit into HEAD, or into the in-memory index.
    /// </summary>
    /// <returns><see langword='false'/> when every operation was applied; then the rebase is finished.</returns>
    internal static bool Next(GitRebase rebase, out GitRebaseOperation operation)
    {
        if (!MoveNext(rebase))
        {
            operation = default;
            return false;
        }

        if (rebase.IsInMemory)
        {
            NextInMemory(rebase);
        }
        else
        {
            NextMerge(rebase);
        }

        operation = rebase.OperationList[rebase.Current];
        return true;
    }

    /// <summary>
    /// Commits the operation applied by the last Next call.
    /// </summary>
    internal static GitObjectID Commit(
        GitRebase rebase,
        GitSignature? author,
        GitSignature committer,
        string? message,
        Encoding? messageEncoding)
    {
        if (!rebase.Started)
        {
            // Committing before the first operation is an error.
            throw new InvalidOperationException("There is no operation to commit: call Next first.");
        }

        return rebase.IsInMemory
            ? CommitInMemory(rebase, author, committer, message, messageEncoding)
            : CommitMerge(rebase, author, committer, message, messageEncoding);
    }

    /// <summary>
    /// Finishes the rebase: moves the original branch to HEAD, copies the notes, and removes the rebase state.
    /// </summary>
    internal static void Finish(GitRebase rebase, GitSignature? signature)
    {
        if (rebase.IsInMemory)
        {
            return;
        }

        if (!rebase.HeadDetached)
        {
            ReturnToOrigHead(rebase);
        }

        CopyNotes(rebase, signature);
        Cleanup(rebase);
    }

    /// <summary>
    /// The checkout options for applying an operation: a copy of the rebase's own, normalized for apply.
    /// </summary>
    private static GitCheckoutOptions NormalizeCheckoutOptionsForApply(GitRebase rebase, GitCommit currentCommit)
    {
        var options = rebase.Options.CheckoutOptions?.Clone() ?? new GitCheckoutOptions();

        options.AncestorLabel ??= "ancestor";

        // Only merge-style rebases are handled here.
        options.OurLabel ??= rebase.OntoNameField;

        // The raw summary bytes are used; an undecodable message is summarized as UTF-8 (with replacement
        // characters), like the reflog summary.
        options.TheirLabel ??= currentCommit.GetReflogSummary();

        return options;
    }

    /// <summary>
    /// Moves to the next operation; <see langword='false'/> when there are none left.
    /// </summary>
    private static bool MoveNext(GitRebase rebase)
    {
        int next = rebase.Started ? rebase.Current + 1 : 0;

        if (next == rebase.OperationList.Count)
        {
            return false;
        }

        rebase.Started = true;
        rebase.Current = next;

        return true;
    }

    /// <summary>
    /// The commit of the operation being applied and the tree of its parent (none for a root commit).
    /// </summary>
    private static GitCommit LookupCurrentCommit(GitRebase rebase, out GitTree? parentTree)
    {
        var operation = rebase.OperationList[rebase.Current];
        var currentCommit = (GitCommit)rebase.Repository.ObjectLookup(operation.Id, GitObjectType.Commit);

        int parentCount = currentCommit.Parents.Length;

        if (parentCount > 1)
        {
            throw new GitRebaseException("cannot rebase a merge commit");
        }

        parentTree = parentCount != 0 ? currentCommit.GetParent(0).GetTree() : null;

        return currentCommit;
    }

    /// <summary>
    /// Applies the next operation as a merge into HEAD and the working directory.
    /// </summary>
    private static void NextMerge(GitRebase rebase)
    {
        var repo = rebase.Repository;
        var operation = rebase.OperationList[rebase.Current];

        var currentCommit = LookupCurrentCommit(rebase, out var parentTree);
        var currentTree = currentCommit.GetTree();
        var headTree = repo.GetHeadTree();

        var checkoutOptions = NormalizeCheckoutOptionsForApply(rebase, currentCommit);
        var checkoutStrategy = checkoutOptions.Strategy;

        using var indexWriter = GitIndexWriter.InitializeForOperation(repo, ref checkoutStrategy);

        checkoutOptions.Strategy = checkoutStrategy;

        SetupFile(rebase, MessageNumberFile, $"{rebase.Current + 1}\n");
        SetupFile(rebase, CurrentFile, $"{operation.Id}\n");

        var index = GitMerge.MergeTrees(repo, parentTree, headTree, currentTree, rebase.Options.MergeOptions);

        GitMerge.CheckResult(repo, index);

        if (!repo.CheckoutIndex(index, checkoutOptions))
        {
            // The error from the notification callback is returned; false from Next already means done.
            throw new OperationCanceledException("The checkout was canceled by its notification callback.");
        }

        indexWriter.Commit();
    }

    /// <summary>
    /// Applies the next operation in memory: merges into the rebase's own index, leaving the repository alone.
    /// </summary>
    private static void NextInMemory(GitRebase rebase)
    {
        var repo = rebase.Repository;

        var currentCommit = LookupCurrentCommit(rebase, out var parentTree);
        var currentTree = currentCommit.GetTree();
        var headTree = rebase.LastCommit!.GetTree();

        var index = GitMerge.MergeTrees(repo, parentTree, headTree, currentTree, rebase.Options.MergeOptions);

        if (rebase.Index == null)
        {
            rebase.Index = index;
        }
        else
        {
            // The index handed out by InMemoryIndex stays the same object
            rebase.Index.ReadIndex(index);
        }
    }

    /// <summary>
    /// Gets the index of an in-memory rebase.
    /// </summary>
    internal static GitIndex GetInMemoryIndex(GitRebase rebase)
    {
        // There is no index before the first Next, and an in-memory index exists only for a rebase that is in memory.
        return rebase.Index ?? throw new InvalidOperationException(rebase.IsInMemory
            ? "There is no in-memory index yet: call Next first."
            : "The rebase isn't in memory: its index is the repository's.");
    }

    /// <summary>
    /// Commits the operation applied in memory, from the rebase's index, without touching the working directory.
    /// </summary>
    private static GitObjectID CommitInMemory(
        GitRebase rebase,
        GitSignature? author,
        GitSignature committer,
        string? message,
        Encoding? messageEncoding)
    {
        var commit = CommitCreate(rebase, rebase.Index!, rebase.LastCommit!, author, committer, message, messageEncoding);

        rebase.LastCommit = commit;

        return commit.ObjectID;
    }

    /// <summary>
    /// Creates the commit of an operation: from the index, with the original author and message unless given.
    /// </summary>
    private static GitCommit CommitCreate(
        GitRebase rebase,
        GitIndex index,
        GitCommit parentCommit,
        GitSignature? author,
        GitSignature committer,
        string? message,
        Encoding? messageEncoding)
    {
        var repo = rebase.Repository;
        var operation = rebase.OperationList[rebase.Current];

        if (index.HasConflicts())
        {
            throw new GitUnmergedException("conflicts have not been resolved");
        }

        var currentCommit = (GitCommit)repo.ObjectLookup(operation.Id, GitObjectType.Commit);
        var parentTree = parentCommit.GetTree();

        // Write the index to a tree object, then look the tree up.
        var treeId = index.WriteTree(repo);
        var tree = (GitTree)repo.ObjectLookup(in treeId, GitObjectType.Tree);

        if (GitObjectID.Equals(in treeId, in parentTree.ObjectID))
        {
            throw new GitAppliedException("this patch has already been applied");
        }

        author ??= currentCommit.Author;

        GitCommitMessage callbackMessage;
        byte[] messageBytes;
        string? encodingName;

        if (message == null)
        {
            // The raw message without its leading newlines, in the commit's encoding.
            encodingName = currentCommit.MessageEncoding;
            messageBytes = currentCommit.GetMessageBytesWithoutLeadingNewlines().ToArray();
            callbackMessage = currentCommit.Message is string text ? text.TrimStart('\n') : messageBytes;
        }
        else
        {
            var encoding = messageEncoding ?? Encoding.UTF8;

            encodingName = GitRepository.GetEncodingHeaderName(encoding);
            messageBytes = GitRepository.EncodeMessage(message, encoding, nameof(message));
            callbackMessage = message;
        }

        GitObjectID? commitId = null;

        if (rebase.Options.CommitCreate is { } commitCreate)
        {
            commitId = commitCreate(repo, author.Value, committer, callbackMessage, encodingName, tree, [parentCommit]);
        }

        // The signer is only used when there is no commit create callback.
        commitId ??= repo.CommitCreateEncoded(
            author.Value,
            committer,
            messageBytes,
            encodingName,
            tree,
            [parentCommit.ObjectID],
            rebase.Options.CommitCreate == null ? rebase.Options.Signer : null);

        return (GitCommit)repo.ObjectLookup(commitId.Value, GitObjectType.Commit);
    }

    /// <summary>
    /// Commits the operation of a merge-style rebase from the index, with HEAD as its parent.
    /// </summary>
    private static GitObjectID CommitMerge(
        GitRebase rebase,
        GitSignature? author,
        GitSignature committer,
        string? message,
        Encoding? messageEncoding)
    {
        var repo = rebase.Repository;
        var operation = rebase.OperationList[rebase.Current];

        EnsureNotDirty(repo, false, true, true);

        // HEAD, peeled to its commit
        var head = repo.GetHead() ?? throw new GitUnbornBranchException(
            $"reference '{repo.References.Lookup(Constants.GitHeadFile).SymbolicTarget}' not found");
        var headCommit = (GitCommit)head.Peel(GitObjectType.Commit);

        var commit = CommitCreate(rebase, repo.Index, headCommit, author, committer, message, messageEncoding);

        // Update HEAD to the new commit.
        repo.ReferenceUpdateForCommit(null, Constants.GitHeadFile, in commit.ObjectID, "rebase");

        SetupFile(rebase, RewrittenFile, $"{operation.Id} {commit.ObjectID}\n", true);

        return commit.ObjectID;
    }

    /// <summary>
    /// Gets the notes reference whose notes are copied to the rebased commits, or <see langword="null"/> to copy none.
    /// </summary>
    private static string? NotesRefLookup(GitRebase rebase)
    {
        if (rebase.Options.RewriteNotesRef is { } rewriteNotesRef)
        {
            return rewriteNotesRef;
        }

        var config = rebase.Repository.Config;

        bool doRewrite = config.GetBoolean("notes.rewrite.rebase") ?? true;

        return doRewrite ? config.GetString("notes.rewriteref") : null;
    }

    /// <summary>
    /// Copies the note of a commit to the commit it was rebased to.
    /// </summary>
    private static void CopyNote(GitRebase rebase, string notesRef, in GitObjectID from, in GitObjectID to, GitSignature? committer)
    {
        var repo = rebase.Repository;

        if (!GitNotes.TryRead(repo, in from, notesRef, out var note))
        {
            return;
        }

        if (committer == null)
        {
            // The default signature, or one named 'unknown' when there is none.
            committer = repo.TryGetDefaultSignature(out var who) ? who : GitSignature.Now("unknown", "unknown");
        }

        ReadOnlySpan<byte> message = note.Message is string text ? Encoding.UTF8.GetBytes(text) : note.Message is byte[] bytes ? bytes : [];

        GitNotes.Create(repo, note.Author, committer.Value, in to, message, false, notesRef);
    }

    /// <summary>
    /// Copies the notes of the rebased commits.
    /// </summary>
    private static void CopyNotes(GitRebase rebase, GitSignature? committer)
    {
        if (NotesRefLookup(rebase) is not { } notesRef)
        {
            return;
        }

        // When no commit was made (every patch was already applied) there is nothing to copy.
        string rewritten = ReadFile(rebase, RewrittenFile, false) ?? "";

        var idType = rebase.Repository.ObjectIdType;
        var pairList = rewritten.AsSpan();
        int lineNumber = 1;

        while (!pairList.IsEmpty)
        {
            int end = pairList.IndexOf('\n');

            if (end < 0)
            {
                throw InvalidLine(lineNumber);
            }

            var line = pairList[..end];
            pairList = pairList[(end + 1)..];

            int space = line.IndexOf(' ');

            if (space < 0)
            {
                throw InvalidLine(lineNumber);
            }

            var fromText = line[..space];
            var toText = line[(space + 1)..];

            if (fromText.Length != idType.HexSize || toText.Length != idType.HexSize
                || !GitObjectID.TryParse(fromText, out var from, idType)
                || !GitObjectID.TryParse(toText, out var to, idType))
            {
                throw InvalidLine(lineNumber);
            }

            CopyNote(rebase, notesRef, in from, in to, committer);

            lineNumber++;
        }

        static GitRebaseException InvalidLine(int lineNumber) => new($"invalid rewritten file at line {lineNumber}");
    }

    /// <summary>
    /// Moves the original branch to the rebased commits, and checks it out.
    /// </summary>
    private static void ReturnToOrigHead(GitRebase rebase)
    {
        var repo = rebase.Repository;
        string origHeadName = rebase.OrigHeadName!;

        string branchMessage = $"rebase finished: {origHeadName} onto {rebase.OntoIdField}";
        string headMessage = $"rebase finished: returning to {origHeadName}";

        // HEAD, peeled to its commit
        var terminalRef = repo.GetHead() ?? throw new GitUnbornBranchException(
            $"reference '{repo.References.Lookup(Constants.GitHeadFile).SymbolicTarget}' not found");
        var terminalCommit = terminalRef.Peel(GitObjectType.Commit);

        repo.ReferenceCreateMatching(origHeadName, in terminalCommit.ObjectID, true, in rebase.OrigHeadId, branchMessage);
        repo.ReferenceCreate(Constants.GitHeadFile, origHeadName, true, headMessage);
    }

    // Allocates the rebase object with a copy of the options.
    private static GitRebase Alloc(GitRepository repo, GitRebaseOptions? givenOptions)
    {
        return new GitRebase(repo, givenOptions?.Clone() ?? new GitRebaseOptions());
    }

    private static void ThrowIfNotOwned(GitRepository repo, GitAnnotatedCommit? commit, string paramName)
    {
        if (commit != null && !ReferenceEquals(commit.Commit?.Repository, repo))
        {
            throw new ArgumentException($"The commit '{commit.Id}' belongs to another repository.", paramName);
        }
    }

    /// <summary>
    /// Gets the kind of the rebase in progress, from the state directory it is kept in.
    /// </summary>
    private static RebaseType GetStateType(GitRepository repo, out string? statePath)
    {
        string path = Path.Join(repo.RepositoryPath, RebaseApplyDirectory);

        if (Directory.Exists(path))
        {
            statePath = path;
            return RebaseType.Apply;
        }

        path = Path.Join(repo.RepositoryPath, RebaseMergeDirectory);

        if (Directory.Exists(path))
        {
            statePath = path;

            return File.Exists(Path.Join(path, InteractiveFile)) ? RebaseType.Interactive : RebaseType.Merge;
        }

        statePath = null;
        return RebaseType.None;
    }

    /// <summary>
    /// Reads the right-trimmed contents of a state file, or <see langword='null'/> when it doesn't exist.
    /// </summary>
    private static string? ReadFile(GitRebase rebase, string filename, bool trim = true)
    {
        string path = Path.Join(rebase.StatePath, filename);

        try
        {
            string text = File.ReadAllText(path, Encoding.UTF8);

            return trim ? text.TrimEnd(AsciiWhitespace) : text;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException && !File.Exists(path))
        {
            // A directory in the file's place counts as 'not found' too.
            return null;
        }
    }

    /// <summary>
    /// <see cref="ReadFile"/> for a file the state must have.
    /// </summary>
    /// <remarks>
    /// A missing state file means the rebase state is broken, so it is a <see cref="GitRebaseException"/>
    /// (a <see cref="GitRebaseNotFoundException"/> means there is no rebase at all).
    /// </remarks>
    private static string ReadRequiredFile(GitRebase rebase, string filename)
    {
        return ReadFile(rebase, filename) ?? throw MissingFile(filename);
    }

    private static GitRebaseException MissingFile(string filename) => new($"the rebase state file '{filename}' does not exist");

    /// <summary>
    /// Reads an integer from a state file: <see langword="false"/> when the file doesn't exist.
    /// </summary>
    private static bool TryReadInt(GitRebase rebase, string filename, out int value)
    {
        if (ReadFile(rebase, filename) is not { } text)
        {
            value = 0;
            return false;
        }

        // Leading whitespace and a sign are allowed; everything else must be base-10 digits.
        if (!int.TryParse(text, NumberStyles.AllowLeadingWhite | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value)
            || value < 0)
        {
            throw new GitRebaseException($"the file '{filename}' contains an invalid numeric value");
        }

        return true;
    }

    /// <summary>
    /// Reads an object ID from a state file: <see langword="false"/> when the file doesn't exist.
    /// </summary>
    private static bool TryReadOid(GitRebase rebase, string filename, out GitObjectID id)
    {
        if (ReadFile(rebase, filename) is not { } text)
        {
            id = default;
            return false;
        }

        var idType = rebase.Repository.ObjectIdType;

        if (text.Length != idType.HexSize || !GitObjectID.TryParse(text, out id, idType))
        {
            throw new GitRebaseException($"the file '{filename}' contains an invalid object ID");
        }

        return true;
    }

    /// <summary>
    /// Reads the state of a merge-style rebase.
    /// </summary>
    private static void OpenMerge(GitRebase rebase)
    {
        // Read 'msgnum' if it exists; otherwise the number is 0.
        TryReadInt(rebase, MessageNumberFile, out int messageNumber);

        // Read 'end'
        if (!TryReadInt(rebase, EndFile, out int end))
        {
            throw MissingFile(EndFile);
        }

        if (messageNumber > end)
        {
            // An invalid value is rejected: stepping would otherwise read past the operations.
            throw new GitRebaseException($"the file '{MessageNumberFile}' contains an invalid numeric value");
        }

        if (messageNumber != 0)
        {
            rebase.Started = true;
            rebase.Current = messageNumber - 1;
        }

        // Read 'current' if it exists, and check that it is an object ID.
        TryReadOid(rebase, CurrentFile, out _);

        // Read cmt.*
        rebase.OperationList.Capacity = end;

        for (int i = 0; i < end; i++)
        {
            string name = $"cmt.{i + 1}";

            if (!TryReadOid(rebase, name, out var id))
            {
                throw MissingFile(name);
            }

            rebase.OperationList.Add(new GitRebaseOperation(GitRebaseOperationType.Pick, id, null));
        }

        // Read 'onto_name'
        rebase.OntoNameField = ReadRequiredFile(rebase, OntoNameFile);
    }

    /// <summary>
    /// Removes the rebase state.
    /// </summary>
    internal static void Cleanup(GitRebase rebase)
    {
        if (rebase.IsInMemory || rebase.StatePath == null)
        {
            return;
        }

        if (Directory.Exists(rebase.StatePath))
        {
            FileSystemHelpers.RemoveDirectoryRecursive(rebase.StatePath, null, DirectoryRemoveOptions.RemoveFiles);
        }
    }

    /// <summary>
    /// Writes a state file, or appends to it.
    /// </summary>
    internal static void SetupFile(GitRebase rebase, string filename, string contents, bool append = false)
    {
        var options = new FileStreamOptions
        {
            Mode = append ? FileMode.Append : FileMode.Create,
            Access = FileAccess.Write,
        };

        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = RebaseFileMode;
        }

        using var stream = new FileStream(Path.Join(rebase.StatePath, filename), options);

        stream.Write(Encoding.UTF8.GetBytes(contents));
    }

    /// <summary>
    /// Gets the name the rebase's onto commit is recorded under: its branch name, its reference name, or its ID.
    /// </summary>
    private static string GetOntoName(GitAnnotatedCommit onto)
    {
        string? refName = onto.ReferenceName;

        if (refName != null && refName.StartsWith(Constants.RefsHeadsDir, StringComparison.Ordinal))
        {
            return refName[Constants.RefsHeadsDir.Length..];
        }

        return refName ?? onto.Id.ToString();
    }

    /// <summary>
    /// Writes the state files of a merge-style rebase.
    /// </summary>
    private static void SetupFilesMerge(GitRebase rebase)
    {
        SetupFile(rebase, EndFile, $"{rebase.OperationList.Count}\n");
        SetupFile(rebase, OntoNameFile, $"{rebase.OntoNameField}\n");

        for (int i = 0; i < rebase.OperationList.Count; i++)
        {
            SetupFile(rebase, $"cmt.{i + 1}", $"{rebase.OperationList[i].Id}\n");
        }
    }

    /// <summary>
    /// Writes the state files of a rebase.
    /// </summary>
    private static void SetupFiles(GitRebase rebase)
    {
        if (FileSystemHelpers.p_mkdir(rebase.StatePath!, RebaseDirectoryMode) != FileSystemHelpers.FileSystemResult.Success)
        {
            throw new GitOSException($"failed to create rebase directory '{rebase.StatePath}'");
        }

        string origHeadName = rebase.HeadDetached ? OrigDetachedHead : rebase.OrigHeadName!;

        // Records our head as ORIG_HEAD.
        rebase.Repository.ReferenceCreate(OrigHeadReference, in rebase.OrigHeadId, true, null);

        SetupFile(rebase, HeadNameFile, $"{origHeadName}\n");
        SetupFile(rebase, OntoFile, $"{rebase.OntoIdField}\n");
        SetupFile(rebase, OrigHeadFile, $"{rebase.OrigHeadId}\n");
        SetupFile(rebase, QuietFile, rebase.Quiet ? "t\n" : "\n");

        SetupFilesMerge(rebase);
    }

    /// <summary>
    /// Checks that no rebase is in progress.
    /// </summary>
    private static void EnsureNotInProgress(GitRepository repo)
    {
        if (GetStateType(repo, out _) != RebaseType.None)
        {
            throw new GitRebaseException("there is an existing rebase in progress");
        }
    }

    /// <summary>
    /// Checks that the index and/or working directory have no changes, and optionally that the index has no conflicts.
    /// </summary>
    internal static void EnsureNotDirty(GitRepository repo, bool checkIndex, bool checkWorkDir, bool unmerged)
    {
        GitIndex? index = null;

        if (checkIndex)
        {
            var head = repo.GetHeadTree();

            index = repo.Index;

            if (GitDiff.TreeToIndex(repo, head, index).Count > 0)
            {
                throw Error("uncommitted changes exist in index");
            }
        }

        if (checkWorkDir)
        {
            var diffOptions = new GitDiffOptions { IgnoreSubmodules = GitSubmoduleIgnoreType.Untracked };

            if (GitDiff.IndexToWorkDir(repo, index, diffOptions).Count > 0)
            {
                throw Error("unstaged changes exist in workdir");
            }
        }

        GitException Error(string message) => unmerged ? new GitUnmergedException(message) : new GitRebaseException(message);
    }

    /// <summary>
    /// Initializes the operations: the commits of <paramref name="branch"/> that aren't in
    /// <paramref name="upstream"/>, oldest first, without merge commits.
    /// </summary>
    private static void InitOperations(GitRebase rebase, GitAnnotatedCommit branch, GitAnnotatedCommit? upstream, GitAnnotatedCommit onto)
    {
        upstream ??= onto;

        var repo = rebase.Repository;
        var revwalk = new GitRevWalk(repo);

        revwalk.Push(branch.Id);
        revwalk.Hide(upstream.Id);

        revwalk.Sorting(GitRevWalk.SortType.Reverse);

        while (revwalk.Next(out var id))
        {
            var commit = (GitCommit)repo.ObjectLookup(in id, GitObjectType.Commit);

            if (commit.Parents.Length > 1)
            {
                continue;
            }

            rebase.OperationList.Add(new GitRebaseOperation(GitRebaseOperationType.Pick, id, null));
        }
    }

    /// <summary>
    /// Initializes a merge-style rebase: its state files and operations.
    /// </summary>
    private static void InitMerge(GitRebase rebase, GitAnnotatedCommit branch, GitAnnotatedCommit onto)
    {
        var repo = rebase.Repository;

        rebase.StatePath = Path.Join(repo.RepositoryPath, RebaseMergeDirectory);

        if (branch.ReferenceName != null && branch.ReferenceName != Constants.GitHeadFile)
        {
            rebase.OrigHeadName = branch.ReferenceName;
        }
        else
        {
            rebase.HeadDetached = true;
        }

        rebase.OntoNameField = GetOntoName(onto);
        rebase.Quiet = rebase.Options.Quiet;

        rebase.OrigHeadId = branch.Id;
        rebase.OntoIdField = onto.Id;

        SetupFiles(rebase);

        string reflog = $"rebase: checkout {GetOntoName(onto)}";
        var ontoCommit = (GitCommit)repo.ObjectLookup(onto.Id, GitObjectType.Commit);

        if (!repo.CheckoutTree(ontoCommit, rebase.Options.CheckoutOptions))
        {
            // The error from the notification callback is returned, and the rebase state is removed.
            throw new OperationCanceledException("The checkout was canceled by its notification callback.");
        }

        repo.ReferenceCreate(Constants.GitHeadFile, onto.Id, true, reflog);
    }

    /// <summary>
    /// Initializes an in-memory rebase: the state is kept in memory only.
    /// </summary>
    private static void InitInMemory(GitRebase rebase, GitAnnotatedCommit onto)
    {
        rebase.LastCommit = (GitCommit)rebase.Repository.ObjectLookup(onto.Id, GitObjectType.Commit);
    }
}
