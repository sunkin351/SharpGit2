using System.Diagnostics;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Remote.Push;

namespace SharpGit2.Managed.Remote.Transport;

internal sealed class GitLocalTransport : GitTransport
{
    private GitRemote owner;
    private string url;
    private GitDirection direction;
    private volatile int cancelled;
    private GitRepository repository;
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

    public override void Connect(Uri url, GitDirection direction, GitRemoteConnectOptions options)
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
            return;

        this.connectOptions = options.NormalizeInternal(this.owner.Repository);

        this.references.Clear();

        string localPath = url.AbsolutePath;

        this.url = localPath;
        this.direction = direction;

        this.repository = GitRepository.Open(localPath);

        try
        {
            this.StoreReferences();
        }
        catch
        {
            this.repository.Dispose();
            this.repository = null!;
            throw;
        }

        this.connected = true;
    }

    public override void Cancel()
    {
        throw new NotImplementedException();
    }

    public override void Close()
    {
        throw new NotImplementedException();
    }

    public override void Dispose()
    {
        throw new NotImplementedException();
    }

    public override void SetConnectOptions(GitRemoteConnectOptions options)
    {
        if (!this.connected)
        {
            throw new GitNetException("Cannot reconfigure a transport that is not connected!");
        }

        this.connectOptions = options.NormalizeInternal(this.owner.Repository);
    }

    public override IEnumerable<GitRemoteHead> EnumerateRemoteReferences()
    {
        return this.references;
    }

    public override void Push(GitPush push)
    {
        var remoteCallbacks = this.connectOptions.Callbacks;

        GitRepository? remoteRepo = this.repository;
        bool shouldDispose = false;

        Debug.Assert(remoteRepo != null);

        if (!this.connected || this.direction != GitDirection.Push)
        {
            var path = this.owner.PushUrl ?? this.owner.Url;

            if (path == null)
            {
                throw new InvalidOperationException("Push url was not specified???");
            }

            if (!path.IsFile)
            {
                throw new InvalidOperationException("Push url was not a file path!");
            }

            remoteRepo = GitRepository.Open(path.AbsolutePath);
            shouldDispose = true;
        }

        try
        {
            Debug.Assert(remoteRepo != null);

            // Pushing to a non-bare repository isn't supported yet. Supporting it would mean checking the
            // configuration to see whether the default refusal should be overridden.

            // Only pushing to the current branch is affected, but every push to a non-bare repository is refused
            if (!remoteRepo.IsBare)
            {
                throw new InvalidOperationException("Local push doesn't (yet) support pushing to non-bare repositories.");
            }

            string objectsPath = remoteRepo.GetItemPath(GitRepositoryItemType.Objects);

            push.PackBuilder.WriteTo(Path.Combine(objectsPath, "pack"), 0, (in stats) => remoteCallbacks?.PushTransferProgress(stats.ReceivedObjects, stats.TotalObjects, (long)stats.ReceivedBytes));

            push.UnpackOk = true;

            foreach (var spec in push.Specs)
            {
                string? reference = spec.RefSpec.Destination;

                LocalPushUpdateRemoteReference(remoteRepo, spec.RefSpec.Source, reference, in spec.LeftOid, in spec.RightOid);
            }

            throw new NotImplementedException();

        }
        finally
        {
            if (shouldDispose)
            {
                remoteRepo.Dispose();
            }
        }
    }

    public override void NegotiateFetch(GitRepository repository, in GitFetchNegotiation fetchData)
    {
        throw new NotImplementedException();
    }

    public override IEnumerable<GitObjectID> GetShallowRoots()
    {
        return [];
    }

    public override void DownloadPack(GitRepository repository, ref GitIndexerProgress stats)
    {
        throw new NotImplementedException();
    }

    private void StoreReferences()
    {
        this.references.Clear();

        var names = this.repository.References.EnumerateReferenceNames().Order();

        if (this.direction == GitDirection.Fetch)
        {
            this.AddReference(Constants.GitHeadFile);
        }

        foreach (string name in names)
        {
            this.AddReference(name);
        }

        this.haveRefs = true;
    }

    private void AddReference(string referenceName)
    {
        const string peeled = "\0^{}";

        var reference = this.repository.References.Lookup(referenceName);

        if (reference == null)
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