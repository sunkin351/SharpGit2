using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Remote.Push;

namespace SharpGit2.Managed.Remote.Transport;

internal sealed class GitLocalTransport : GitTransport
{
    private GitRemote owner;
    private Uri? url;
    private GitDirection direction;
    private volatile int cancelled;
    private GitRepository? repository;
    private GitRemoteConnectOptionsInternal connectOptions;
    private List<GitRemoteHead> references;
    private bool connected, haveRefs, disposed;

    public GitLocalTransport(GitRemote owner)
    {
        this.owner = owner;
    }

    public override GitRemoteCapabilities Capabilities => GitRemoteCapabilities.TipOID | GitRemoteCapabilities.ReachableOid;
    public override GitObjectIDType OidType => this.repository.ObjectIdType;
    public override bool IsConnected => this.connected;

    public override ValueTask ConnectAsync(
        Uri url,
        GitDirection direction,
        GitRemoteConnectOptions? options,
        CancellationToken cancelToken = default)
    {
        try
        {
            if (!url.IsFile)
            {
                throw new ArgumentException("Url is expected to be a local file path!", nameof(url));
            }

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

            if (cancelToken.IsCancellationRequested)
            {
                return ValueTask.FromCanceled(cancelToken);
            }

            this.references.Clear();

            this.url = url;
            this.direction = direction;

            this.repository = GitRepository.Open(url.AbsolutePath);

            try
            {
                cancelToken.ThrowIfCancellationRequested();

                this.StoreReferences(cancelToken);
            }
            catch (Exception e)
            {
                this.repository.Dispose();
                this.repository = null!;
                return ValueTask.FromException(e);
            }

            this.connected = true;
            return ValueTask.CompletedTask;
        }
        catch (Exception e)
        {
            return ValueTask.FromException(e);
        }
    }

    public override void Close()
    {
        this.connected = false;

        this.repository?.Dispose();
        this.repository = null;

        this.url = null;
    }

    public override void Dispose()
    {
        if (this.disposed)
            return;

        this.references.Clear();
        this.Close();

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
        return this.references;
    }

    public override ValueTask PushAsync(GitPush push, CancellationToken cancelToken = default)
    {
        try
        {
            var remoteCallbacks = this.connectOptions.Callbacks;

            using var remoteRepo = GitRepository.Open(this.url!.AbsolutePath);

            // Pushing to a non-bare repository isn't supported yet. Supporting it would mean checking the
            // configuration to see whether the default refusal should be overridden.

            // Only pushing to the current branch is affected, but every push to a non-bare repository is refused
            if (!remoteRepo.IsBare)
            {
                throw new InvalidOperationException("Local push doesn't (yet) support pushing to non-bare repositories.");
            }

            string objectsPath = remoteRepo.GetItemPath(GitRepositoryItemType.Objects);

            push.PackBuilder.WriteTo(Path.Combine(objectsPath, "pack"), 0, (stats) => remoteCallbacks?.PushTransferProgress(stats.ReceivedObjects, stats.TotalObjects, (long)stats.ReceivedBytes));

            push.UnpackOk = true;

            foreach (var spec in push.Specs)
            {
                string? reference = spec.RefSpec.Destination;
                string statusMessage = "";
                bool okay = true;

                try
                {
                    LocalPushUpdateRemoteReference(remoteRepo, spec.RefSpec.Source, reference, in spec.NewOid, in spec.OldOid);
                }
                catch (GitInvalidReferenceNameException)
                {
                    statusMessage = "funny refname";
                    okay = false;
                }
                catch (GitReferenceNotFoundException)
                {
                    statusMessage = "Remote branch not found to delete";
                    okay = false;
                }
                catch (Exception e)
                {
                    statusMessage = e.Message;
                    okay = false;
                }

                push.Status.Add((reference!, statusMessage, okay));
            }

            if (push.Specs.Count > 0)
            {
                var url = this.url;
                this.Close();
                return this.ConnectAsync(url, GitDirection.Push, null, cancelToken);
            }

            return ValueTask.CompletedTask;
        }
        catch (Exception e)
        {
            return ValueTask.FromException(e);
        }
    }

    public override ValueTask NegotiateFetchAsync(GitRepository repository, GitFetchNegotiation fetchData, CancellationToken cancelToken)
    {
        if (fetchData.Depth != 0)
        {
            throw new GitNetException("Shallow fetch is not supported by the local transport!");
        }



        throw new NotImplementedException();
    }

    public override IEnumerable<GitObjectID> GetShallowRoots()
    {
        return [];
    }

    public override ValueTask DownloadPackAsync(GitRepository repository, GitIndexerProgress stats, CancellationToken cancelToken)
    {
        var remoteRepository = this.repository!;

        var walk = new GitRevWalk(remoteRepository);
        walk.Sorting(GitRevWalk.SortType.Time);

        var builder = new GitPackBuilder(remoteRepository);

        builder.SetCallbacks(this.DownloadPack_Counting);

        stats.TotalObjects = 0;
        stats.IndexedObjects = 0;
        stats.ReceivedObjects = 0;
        stats.ReceivedBytes = 0;

        foreach (var rhead in this.references)
        {
            var obj = remoteRepository.Objects.Lookup(in rhead.oid);

            if (obj is GitCommit)
            {
                walk.Push(in rhead.oid);
            }
            else
            {
                builder.InsertRecursive(in rhead.oid, rhead.Name);
            }
        }

        foreach (var reference in repository.References)
        {
            if (reference.ReferenceType == GitReferenceType.Direct)
            {
                // TODO: Handle not found and invalid
                walk.Hide(in reference.DirectTarget);
            }
        }

        builder.InsertWalk(walk);

        var callbacks = this.connectOptions.Callbacks;

        var odb = repository.ObjectDatabase;

        callbacks?.SideBandProgress($"Counting objects {builder.ObjectCount}\n");

        using var writePack = odb.WritePack(callbacks == null ? null : callbacks.TransferProgress);

        // Auto-detect
        builder.SetParallelism(0);

        builder.WriteTo(writePack);

        writePack.Commit(stats);

        return ValueTask.CompletedTask;
    }

    private void DownloadPack_Counting(GitPackBuilderStage stage, uint current, uint total)
    {
        if (this.connectOptions.Callbacks is not { } callbacks)
        {
            return;
        }

        string progressInfo = "";
        switch (stage)
        {
            case GitPackBuilderStage.AddingObjects:
                progressInfo = $"Counting objects {current}\r";
                break;
            case GitPackBuilderStage.Deltafication:
            {
                float percent = (float)((double)current / total * 100);
                progressInfo = current == total
                    ? $"Compressing objects: {percent:0.0} ({current}/{total}), done\n"
                    : $"Compressing objects: {percent:0.0} ({current}/{total})\r";
                break;
            }
        }

        callbacks.SideBandProgress(progressInfo);
    }

    private void StoreReferences(CancellationToken cancelToken)
    {
        this.references.Clear();

        var names = this.repository!.References.EnumerateReferenceNames().Order();

        if (this.direction == GitDirection.Fetch)
        {
            this.AddReference(Constants.GitHeadFile);
        }

        foreach (string name in names)
        {
            if (cancelToken.IsCancellationRequested)
            {
                this.references.Clear();
                throw new OperationCanceledException(cancelToken);
            }

            this.AddReference(name);
        }

        this.haveRefs = true;
    }

    private void AddReference(string referenceName)
    {
        const string peeled = "\0^{}";

        if (!this.repository.References.TryLookup(referenceName, out var reference))
        {
            // This reference was deleted between the time it was enumerated and now.
            return;
        }

        var resolved = reference.Resolve();

        // It's fine if the head reference doesn't resolve. Empty repositories typically have a HEAD that doesn't point to anything real.
        if (resolved == null && referenceName != Constants.GitHeadFile)
        {
            throw new GitReferenceException("Could not resolve reference: " + referenceName);
        }

        var head = new GitRemoteHead()
        {
            Name = referenceName,
            oid = resolved?.DirectTarget ?? default,
        };

        if (reference.ReferenceType == GitReferenceType.Symbolic)
        {
            head.SymRefTarget = reference.SymbolicTarget;
        }

        this.references.Add(head);

        var obj = this.repository.ObjectLookup(in head.oid, GitObjectType.Any);

        // Only an annotated tag needs handling, and only when fetching
        if (obj is not GitTag || this.direction != GitDirection.Fetch)
        {
            return;
        }

        if (obj.TryPeel(GitObjectType.Any, out var target))
        {
            head.Name = referenceName + peeled;
            head.oid = target.ObjectID;

            this.references.Add(head);
        }
    }

    private static void LocalPushUpdateRemoteReference(
        GitRepository remoteRepo,
        string? leftReference,
        string? rightReference,
        in GitObjectID leftOid,
        in GitObjectID rightOid)
    {
        if (!string.IsNullOrEmpty(leftReference))
        {
            remoteRepo.References.Create(rightReference, in leftOid, !rightOid.IsZero, null);
        }
        else if (remoteRepo.References.TryLookup(rightReference, out var reference))
        {
            reference.Delete();
        }
    }
}