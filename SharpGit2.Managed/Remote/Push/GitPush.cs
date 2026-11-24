using System.Runtime.InteropServices;

using JetBrains.Annotations;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.RefSpec;

namespace SharpGit2.Managed.Remote.Push;

/// <summary>
/// One push to a remote: the references to update, the pack to send and the server's report.
/// </summary>
/// <remarks>
/// Created by <see cref="GitRemote.UploadAsync"/>; transports receive it in <see cref="Transport.GitTransport.PushAsync"/>,
/// send <see cref="Specs"/> and <see cref="PackBuilder"/>, then record the result with <see cref="UnpackOk"/> and
/// <see cref="AddStatus"/>.
/// </remarks>
[PublicAPI]
public sealed class GitPush
{
    private readonly IGitRemoteCallbacks? callbacks;
    private readonly uint parallelism;
    private readonly List<GitPushUpdate> updates = [];
    private List<GitRemoteHead> remoteRefs = [];

    internal readonly List<GitPushSpec> specs = [];
    internal readonly List<GitPushStatus> status = [];

    /// <summary>
    /// Starts a push to <paramref name="remote"/> with the given options.
    /// </summary>
    internal GitPush(GitRemote remote, GitPushOptions? options)
    {
        this.Remote = remote;
        this.Repository = remote.Repository ?? throw new InvalidOperationException("Cannot push from a detached remote.");
        this.callbacks = options?.Callbacks;
        this.parallelism = options?.PackBuilderParallelism ?? 1;
        this.RemotePushOptions = options?.RemotePushOptions.IsDefault == false ? [.. options.RemotePushOptions] : [];
    }

    /// <summary>The repository being pushed from.</summary>
    public GitRepository Repository { get; }

    /// <summary>The remote being pushed to.</summary>
    public GitRemote Remote { get; }

    /// <summary>
    /// The pack with the objects the remote lacks. Built while the push runs.
    /// </summary>
    public GitPackBuilder PackBuilder { get; private set; } = null!;

    /// <summary>
    /// The references to update, with their old (remote) and new (local) object IDs.
    /// </summary>
    public IReadOnlyList<GitPushSpec> Specs => this.specs;

    /// <summary>
    /// The updates announced to <see cref="IGitRemoteCallbacks.PushNegotiation"/>.
    /// </summary>
    public IReadOnlyList<GitPushUpdate> Updates => this.updates;

    /// <summary>
    /// Whether to ask the server for a report (the "report-status" capability). Always true.
    /// </summary>
    public bool ReportStatus => true;

    /// <summary>
    /// The push options to deliver to the server's hooks.
    /// </summary>
    public IReadOnlyList<string> RemotePushOptions { get; }

    /// <summary>
    /// Whether the server unpacked the pack. Set by the transport.
    /// </summary>
    public bool UnpackOk { get; set; }

    /// <summary>
    /// The server's answer for each reference, as recorded by the transport.
    /// </summary>
    public IReadOnlyList<GitPushStatus> Status => this.status;

    /// <summary>
    /// Records the server's answer for <paramref name="reference"/>: <paramref name="message"/> is null when the
    /// update was accepted, otherwise the reason it was rejected.
    /// </summary>
    public void AddStatus(string reference, string? message)
    {
        ArgumentNullException.ThrowIfNull(reference);

        this.status.Add(new GitPushStatus(reference, message));
    }

    /// <summary>
    /// Adds a refspec that says which references to push, as in <c>refs/heads/main:refs/heads/main</c>.
    /// </summary>
    internal void AddRefSpec(string refSpec)
    {
        if (!GitRefSpec.TryParse(refSpec, false, out var parsed))
        {
            throw new ArgumentException($"invalid refspec {refSpec}", nameof(refSpec));
        }

        if (!string.IsNullOrEmpty(parsed.Source))
        {
            this.CheckLocalReference(parsed.Source);
        }

        // The destination must be a full reference name, such as refs/heads/main
        if (parsed.Destination is not { } destination || !destination.StartsWith("refs/", StringComparison.Ordinal))
        {
            throw new GitInvalidReferenceNameException($"not a valid reference '{parsed.Destination}'");
        }

        var zero = new GitObjectID(this.Repository.ObjectIdType);

        this.specs.Add(new GitPushSpec { RefSpec = parsed, NewOid = zero, OldOid = zero });
    }

    /// <summary>
    /// Checks that the local source reference resolves to an existing object.
    /// </summary>
    private void CheckLocalReference(string reference)
    {
        try
        {
            GitRevParse.RevParseSingle(this.Repository, reference);
        }
        catch (Exception ex) when (ex is GitReferenceNotFoundException or GitObjectNotFoundException)
        {
            throw new GitReferenceException($"src refspec '{reference}' does not match any existing object", ex);
        }
        catch (GitException ex)
        {
            throw new GitInvalidReferenceNameException($"not a valid reference '{reference}'", ex);
        }
    }

    /// <summary>
    /// Updates the remote-tracking references for every accepted update.
    /// </summary>
    internal void UpdateTips(IGitRemoteCallbacks? callbacks)
    {
        foreach (var update in this.status)
        {
            // Skip updates the server rejected; they carry a message
            if (update.Message != null)
            {
                continue;
            }

            // Find the corresponding remote ref
            var fetchSpec = this.Remote.MatchingRefSpec(update.Reference);

            if (fetchSpec == null || !fetchSpec.TryTransform(update.Reference, out string? remoteReferenceName))
            {
                continue;
            }

            // Find matching push ref spec
            int index = this.specs.FindIndex(spec => spec.RefSpec.Destination == update.Reference);

            // No refspec matches this update, so no remote-tracking reference is updated
            if (index < 0)
            {
                continue;
            }

            var pushSpec = this.specs[index];
            bool fireCallback = true;

            // Update the remote ref
            if (pushSpec.NewOid.IsZero)
            {
                if (this.Repository.References.TryLookup(remoteReferenceName, out var remoteReference))
                {
                    remoteReference.Delete();
                }
                else
                {
                    fireCallback = false;
                }
            }
            else
            {
                this.Repository.References.Create(remoteReferenceName, in pushSpec.NewOid, true, "update by push");
            }

            if (fireCallback)
            {
                callbacks?.UpdateReference(remoteReferenceName, in pushSpec.OldOid, in pushSpec.NewOid, pushSpec.RefSpec);
            }
        }
    }

    /// <summary>
    /// Sends the push and checks that the server unpacked it.
    /// </summary>
    /// <remarks>
    /// Rejected reference updates do not throw; they are in <see cref="Status"/> with a message.
    /// </remarks>
    internal async Task FinishAsync(CancellationToken cancellationToken)
    {
        if (!this.Remote.Connected)
        {
            throw new GitNetException("remote is disconnected");
        }

        var capabilities = this.Remote.Capabilities;

        if (this.RemotePushOptions.Count > 0 && (capabilities & GitRemoteCapabilities.PushOptions) == 0)
        {
            throw new GitNetException("push-options not supported by remote");
        }

        // Read the remote's references before the push is sent
        this.remoteRefs = [.. this.Remote.EnumerateRemoteReferences()];

        await this.DoPushAsync(cancellationToken).ConfigureAwait(false);

        if (!this.UnpackOk)
        {
            throw new GitNetException("unpacking the sent packfile failed on the remote");
        }
    }

    /// <summary>
    /// Builds the pack and sends the push over the connected transport.
    /// </summary>
    private async Task DoPushAsync(CancellationToken cancellationToken)
    {
        var transport = this.Remote.transport ?? throw new GitNetException("remote is disconnected");

        // A pack must be sent when a reference is created or updated, even if the server already has every
        // object; in that case the pack is empty.
        this.PackBuilder = new GitPackBuilder(this.Repository);
        this.PackBuilder.SetParallelism(this.parallelism);

        if (this.callbacks is { } packCallbacks)
        {
            this.PackBuilder.SetCallbacks((stage, current, total) => packCallbacks.PackProgress((int)stage, current, total));
        }

        this.CalculateWork();

        this.callbacks?.PushNegotiation(this.updates);

        this.QueueObjects();

        await transport.PushAsync(this, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Fills in the local and remote object IDs of every spec.
    /// </summary>
    private void CalculateWork()
    {
        var specs = CollectionsMarshal.AsSpan(this.specs);

        foreach (ref var spec in specs)
        {
            if (!string.IsNullOrEmpty(spec.RefSpec.Source))
            {
                // Creating or updating needs the local reference to exist
                try
                {
                    spec.NewOid = GitRevParse.RevParseSingle(this.Repository, spec.RefSpec.Source).Oid;
                }
                catch (GitException ex)
                {
                    throw new GitReferenceException($"src refspec {spec.RefSpec.Source} does not match any", ex);
                }
            }

            // The remote reference may not exist yet, as when the push creates it
            foreach (var head in this.remoteRefs)
            {
                if (string.Equals(spec.RefSpec.Destination, head.Name, StringComparison.Ordinal))
                {
                    spec.OldOid = head.Oid;
                    break;
                }
            }

            // Record the update with the old and new IDs of the reference
            this.updates.Add(new GitPushUpdate(spec.RefSpec.Source, spec.RefSpec.Destination!, spec.OldOid, spec.NewOid));
        }
    }

    /// <summary>
    /// Puts everything the remote lacks into the pack, and refuses updates that are not fast-forwards unless forced.
    /// </summary>
    private void QueueObjects()
    {
        var odb = this.Repository.ObjectDatabase;

        var walk = new GitRevWalk(this.Repository);
        walk.Sorting(GitRevWalk.SortType.Time);

        foreach (var spec in this.specs)
        {
            // Deleting a remote reference adds nothing to the pack
            if (spec.NewOid.IsZero)
            {
                continue;
            }

            // Up-to-date
            if (spec.NewOid == spec.OldOid)
            {
                continue;
            }

            if (!odb.TryReadHeader(in spec.NewOid, out _, out var type))
            {
                throw new GitObjectNotFoundException($"Object '{spec.NewOid}' could not be found!");
            }

            GitObjectID id;

            if (type == GitObjectType.Tag)
            {
                var target = this.EnqueueTag(in spec.NewOid);

                type = target is GitCommit ? GitObjectType.Commit : GitObjectType.Any;
                id = target.Oid;
            }
            else
            {
                id = spec.NewOid;
            }

            if (type == GitObjectType.Commit)
            {
                walk.Push(in id);
            }
            else
            {
                // Insert the tree's contents too: pushing a tree (or a tag of one) without them fails the server's
                // connectivity check ("missing necessary objects"), as it does with git.
                this.PackBuilder.InsertRecursive(in id, null);
            }

            if (!spec.RefSpec.Force)
            {
                if (spec.OldOid.IsZero)
                {
                    continue;
                }

                if (!odb.Exists(in spec.OldOid))
                {
                    throw new GitNonFastForwardException(
                        "cannot push because a reference that you are trying to update on the remote contains commits that are not present locally.");
                }

                if (!GitGraph.TryGetMergeBase(this.Repository, in spec.NewOid, in spec.OldOid, out var mergeBase)
                    || mergeBase != spec.OldOid)
                {
                    throw new GitNonFastForwardException("cannot push non-fastforwardable reference");
                }
            }
        }

        foreach (var head in this.remoteRefs)
        {
            if (head.Oid.IsZero)
            {
                continue;
            }

            try
            {
                walk.Hide(head.Oid);
            }
            catch (Exception ex) when (ex is GitObjectNotFoundException or GitInvalidObjectException)
            {
                // The remote has objects we don't, or the reference doesn't point to a committish
            }
        }

        this.PackBuilder.InsertWalk(walk);
    }

    /// <summary>
    /// Inserts all tags until a non-tag object, which is returned.
    /// </summary>
    private GitObject EnqueueTag(in GitObjectID id)
    {
        var obj = this.Repository.Objects.Lookup(in id, GitObjectType.Tag);

        while (obj is GitTag tag)
        {
            this.PackBuilder.Insert(tag.Oid, null);
            obj = tag.GetTarget();
        }

        return obj;
    }
}
