using System.Globalization;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Remote.Push;

namespace SharpGit2.Managed.Remote.Transport;

/// <summary>
/// Talks directly to a repository on the local file system.
/// </summary>
internal sealed class GitLocalTransport : GitTransport
{
    private readonly GitRemote owner;
    private string? url;
    private GitDirection direction;
    private volatile bool cancelled;
    private GitRepository? repository;
    private GitRemoteConnectOptionsInternal connectOptions;
    private readonly List<GitRemoteHead> references = [];
    private GitObjectIDType oidType;
    private bool connected, haveRefs, disposed;

    public GitLocalTransport(GitRemote owner)
    {
        this.owner = owner;
    }

    public override GitRemoteCapabilities Capabilities => GitRemoteCapabilities.TipOID | GitRemoteCapabilities.ReachableOid;

    /// <summary>
    /// The object format of the remote repository; stays available after <see cref="Close"/>.
    /// </summary>
    public override GitObjectIDType OidType => this.oidType;

    public override bool IsConnected => this.connected;

    public override ValueTask ConnectAsync(
        string url,
        GitDirection direction,
        GitRemoteConnectOptions? options,
        CancellationToken cancelToken = default)
    {
        try
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            ArgumentNullException.ThrowIfNull(url);

            if (direction is not GitDirection.Fetch and not GitDirection.Push)
            {
                throw new ArgumentException("Direction is not a valid value!", nameof(direction));
            }

            if (this.connected)
            {
                return ValueTask.CompletedTask;
            }

            // Potentially should be different, as this is primarily for validating http headers
            // and looking up the config for redirections if not specified, but neither are used in this
            // local transport implementation for obvious reasons.
            this.connectOptions = GitRemoteConnectOptions.NormalizeInternal(options, this.owner.Repository);

            cancelToken.ThrowIfCancellationRequested();

            this.references.Clear();
            this.cancelled = false;

            this.url = url;
            this.direction = direction;

            // 'url' may be a "file://" URL or a path
            var repo = GitRepository.Open(GitNetUrl.PathFromUrlOrPath(url));

            try
            {
                this.StoreReferences(repo, cancelToken);
            }
            catch
            {
                repo.Dispose();
                throw;
            }

            this.repository = repo;
            this.oidType = repo.ObjectIdType;
            this.connected = true;

            return ValueTask.CompletedTask;
        }
        catch (Exception e)
        {
            return ValueTask.FromException(e);
        }
    }

    public override void Cancel()
    {
        this.cancelled = true;
    }

    public override void Close()
    {
        // The advertised references and object format stay available after disconnecting
        this.connected = false;

        this.repository?.Dispose();
        this.repository = null;

        this.url = null;
    }

    public override void Dispose()
    {
        if (this.disposed)
            return;

        this.Close();
        this.references.Clear();
        this.haveRefs = false;

        this.disposed = true;
    }

    public override void SetConnectOptions(GitRemoteConnectOptions options)
    {
        if (!this.connected)
        {
            throw new GitNetException("Cannot reconfigure a transport that is not connected!");
        }

        this.connectOptions = GitRemoteConnectOptions.NormalizeInternal(options, this.owner.Repository);
    }

    public override IEnumerable<GitRemoteHead> EnumerateRemoteReferences()
    {
        if (!this.haveRefs)
        {
            throw new GitNetException("The transport has not yet loaded the refs!");
        }

        return this.references.AsReadOnly();
    }

    /// <summary>
    /// Writes the pack straight into the remote repository and updates its references.
    /// </summary>
    public override async ValueTask PushAsync(GitPush push, CancellationToken cancelToken = default)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        ArgumentNullException.ThrowIfNull(push);

        var remoteCallbacks = this.connectOptions.Callbacks;

        // The URL may be a URL or a path, so convert it to a path. The URL the transport connected to is used,
        // not the fetch URL, so a "pushurl" applies.
        using (var remoteRepo = GitRepository.Open(GitNetUrl.PathFromUrlOrPath(this.url ?? throw new GitNetException("remote is disconnected"))))
        {
            // Pushing to a non-bare repository isn't supported yet. Supporting it would mean checking the
            // configuration to see whether the default refusal should be overridden. Only pushing to the current
            // branch is affected, but every push to a non-bare repository is refused.
            if (!remoteRepo.IsBare)
            {
                throw new GitBareRepositoryException("local push doesn't (yet) support pushing to non-bare repos.");
            }

            cancelToken.ThrowIfCancellationRequested();

            string packDirectory = Path.Combine(remoteRepo.GetItemPath(GitRepositoryItemType.Objects), "pack");

            push.PackBuilder.WriteTo(
                packDirectory,
                0,
                remoteCallbacks == null
                    ? null
                    : stats => remoteCallbacks.PushTransferProgress(stats.ReceivedObjects, stats.TotalObjects, (long)stats.ReceivedBytes));

            push.UnpackOk = true;

            foreach (var spec in push.Specs)
            {
                string reference = spec.RefSpec.Destination!;
                string? message = null;

                try
                {
                    LocalPushUpdateRemoteReference(remoteRepo, spec.RefSpec.Source, reference, in spec.NewOid, in spec.OldOid);
                }
                catch (GitInvalidReferenceNameException)
                {
                    message = "funny refname";
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    message = string.IsNullOrEmpty(e.Message) ? "Unspecified error encountered" : e.Message;
                }

                push.AddStatus(reference, message);
            }
        }

        if (push.Specs.Count > 0)
        {
            // Reconnect so the advertised references show the result. No connect options are passed.
            string url = this.url!;
            this.Close();
            await this.ConnectAsync(url, GitDirection.Push, null, cancelToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Fills in <see cref="GitRemoteHead.LocalOid"/> for every advertised reference.
    /// </summary>
    public override ValueTask NegotiateFetchAsync(GitRepository repository, GitFetchNegotiation fetchData, CancellationToken cancelToken)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(repository);

            if (fetchData.Depth != 0)
            {
                throw new NotSupportedException("Shallow fetch is not supported by the local transport!");
            }

            foreach (var head in this.references)
            {
                cancelToken.ThrowIfCancellationRequested();

                if (TryResolveLocal(repository, head.Name, out var localId))
                {
                    head.LocalOid = localId;
                }
            }

            return ValueTask.CompletedTask;
        }
        catch (Exception e)
        {
            return ValueTask.FromException(e);
        }
    }

    /// <summary>
    /// Resolves an advertised name ("refs/heads/x" or a peeled "refs/tags/x^{}") in the local repository, using revision
    /// parsing. Returns false when the name doesn't resolve.
    /// </summary>
    private static bool TryResolveLocal(GitRepository repository, string name, out GitObjectID id)
    {
        const string PeeledSuffix = "^{}";

        bool peel = name.EndsWith(PeeledSuffix, StringComparison.Ordinal);
        string referenceName = peel ? name[..^PeeledSuffix.Length] : name;

        if (!repository.References.TryLookup(referenceName, out var reference)
            || !reference.TryResolve(out var resolved))
        {
            id = default;
            return false;
        }

        id = resolved.DirectTarget;

        if (peel && repository.Objects.TryLookup(in id, out var obj) && obj.TryPeel(GitObjectType.Any, out var target))
        {
            id = target.ObjectID;
        }

        return true;
    }

    public override IEnumerable<GitObjectID> GetShallowRoots()
    {
        return [];
    }

    /// <summary>
    /// Packs everything the remote advertised that the local repository's references don't already reach, and writes
    /// it into the local object database.
    /// </summary>
    public override ValueTask DownloadPackAsync(GitRepository repository, GitIndexerProgress stats, CancellationToken cancelToken)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(repository);
            ArgumentNullException.ThrowIfNull(stats);

            var remoteRepository = this.repository ?? throw new GitNetException("The transport is not connected!");
            var callbacks = this.connectOptions.Callbacks;

            var walk = new GitRevWalk(remoteRepository);
            walk.Sorting(GitRevWalk.SortType.Time);

            var builder = new GitPackBuilder(remoteRepository);
            builder.SetCallbacks(this.LocalCounting);

            stats.TotalObjects = 0;
            stats.IndexedObjects = 0;
            stats.ReceivedObjects = 0;
            stats.ReceivedBytes = 0;

            foreach (var rhead in this.references)
            {
                cancelToken.ThrowIfCancellationRequested();

                var obj = remoteRepository.Objects.Lookup(rhead.Oid, GitObjectType.Any);

                if (obj is GitCommit)
                {
                    // The revision walk includes only the wanted commits
                    walk.Push(rhead.Oid);
                }
                else
                {
                    // A tag or another wanted object is added on its own
                    builder.InsertRecursive(rhead.Oid, rhead.Name);
                }
            }

            // Hides what the local references already have, so the pack leaves it out
            foreach (var reference in repository.References)
            {
                if (reference.ReferenceType != GitReferenceType.Direct)
                {
                    continue;
                }

                try
                {
                    walk.Hide(in reference.DirectTarget);
                }
                catch (Exception e) when (e is GitObjectNotFoundException or GitInvalidObjectException)
                {
                    // The reference is local, so its target may not exist on the remote, and may not be a commit.
                }
            }

            builder.InsertWalk(walk);

            if (callbacks != null)
            {
                callbacks.SideBandProgress($"Counting objects {builder.ObjectCount}\r");

                // One last one with the newline
                callbacks.SideBandProgress($"Counting objects {builder.ObjectCount}\r\n");
            }

            // Write the data to the local object database
            using var writePack = repository.ObjectDatabase.WritePack(callbacks == null ? null : callbacks.TransferProgress);

            // Auto-detect
            builder.SetParallelism(0);

            builder.WriteTo(writePack, stats, cancelToken);

            writePack.Commit(stats, cancelToken);

            return ValueTask.CompletedTask;
        }
        catch (Exception e)
        {
            return ValueTask.FromException(e);
        }
    }

    /// <summary>
    /// Forwards the progress of counting objects to the callbacks.
    /// </summary>
    private void LocalCounting(GitPackBuilderStage stage, uint current, uint total)
    {
        if (this.connectOptions.Callbacks is not { } callbacks)
        {
            return;
        }

        string progressInfo = stage switch
        {
            GitPackBuilderStage.AddingObjects => $"Counting objects {current}\r",
            GitPackBuilderStage.Deltafication => string.Create(CultureInfo.InvariantCulture,
                $"Compressing objects: {(float)current / total * 100:0}% ({current}/{total}){(current == total ? ", done\n" : "\r")}"),
            _ => ""
        };

        callbacks.SideBandProgress(progressInfo);
    }

    /// <summary>
    /// Reads the local repository's references and stores them as the advertised ones.
    /// </summary>
    private void StoreReferences(GitRepository repo, CancellationToken cancelToken)
    {
        this.references.Clear();
        this.haveRefs = false;

        var names = repo.References.EnumerateReferenceNames().Order(StringComparer.Ordinal).ToList();

        // Add HEAD only when fetching
        if (this.direction == GitDirection.Fetch)
        {
            this.AddReference(repo, Constants.GitHeadFile);
        }

        foreach (string name in names)
        {
            if (this.cancelled)
            {
                throw new OperationCanceledException("The operation was cancelled!");
            }

            cancelToken.ThrowIfCancellationRequested();

            this.AddReference(repo, name);
        }

        this.haveRefs = true;
    }

    /// <summary>
    /// Adds one reference to the advertised list; a tag also adds its peeled target.
    /// </summary>
    private void AddReference(GitRepository repo, string referenceName)
    {
        const string PeeledSuffix = "^{}";

        if (!repo.References.TryLookup(referenceName, out var reference))
        {
            // This reference was deleted between the time it was enumerated and now.
            return;
        }

        if (!reference.TryResolve(out var resolved))
        {
            // It's fine if HEAD doesn't resolve: an empty repository's HEAD often points to a missing branch, so it is skipped
            if (referenceName == Constants.GitHeadFile)
            {
                return;
            }

            throw new GitReferenceException("Could not resolve reference: " + referenceName);
        }

        var head = new GitRemoteHead()
        {
            Name = referenceName,
            Oid = resolved.DirectTarget,
            SymRefTarget = reference.ReferenceType == GitReferenceType.Symbolic ? reference.SymbolicTarget : null
        };

        this.references.Add(head);

        var obj = repo.ObjectLookup(head.Oid, GitObjectType.Any);

        // Only an annotated tag needs handling, and only when fetching
        if (obj is not GitTag || this.direction != GitDirection.Fetch)
        {
            return;
        }

        // For a tag, also add its fully peeled target
        if (obj.TryPeel(GitObjectType.Any, out var target))
        {
            this.references.Add(new GitRemoteHead()
            {
                Name = referenceName + PeeledSuffix,
                Oid = target.ObjectID
            });
        }
    }

    private static void LocalPushUpdateRemoteReference(
        GitRepository remoteRepo,
        string? leftReference,
        string? rightReference,
        in GitObjectID leftOid,
        in GitObjectID rightOid)
    {
        // An empty source means the reference is deleted
        if (!string.IsNullOrEmpty(leftReference))
        {
            // Create or update a ref
            remoteRepo.References.Create(rightReference!, in leftOid, !rightOid.IsZero, null);
        }
        else if (remoteRepo.References.TryLookup(rightReference!, out var reference))
        {
            // Delete a ref; one that doesn't exist is fine
            reference.Delete();
        }
    }
}