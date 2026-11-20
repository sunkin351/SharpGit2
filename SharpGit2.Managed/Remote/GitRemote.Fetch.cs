using System.Diagnostics;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.RefSpec;

namespace SharpGit2.Managed.Remote;

/// <summary>
/// Fetching: downloading, updating the remote-tracking references and FETCH_HEAD, and pruning.
/// </summary>
public sealed partial class GitRemote
{
    private const string RefSpecTags = "refs/tags/*:refs/tags/*";

    /// <summary>
    /// The progress of the last download.
    /// </summary>
    public GitIndexerProgress Stats => this.stats;

    /// <summary>
    /// Connects if needed and downloads the objects the remote has and the repository lacks, without updating any
    /// reference.
    /// </summary>
    /// <param name="refSpecs">The refspecs to fetch, or null/empty for the remote's configured fetch refspecs.</param>
    /// <param name="options">The fetch options, or null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the download.</param>
    /// <exception cref="InvalidOperationException">The remote has no repository (see <see cref="CreateDetached"/>).</exception>
    public async Task DownloadAsync(
        IEnumerable<string>? refSpecs = null,
        GitFetchOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        using var activity = this.StartFetchActivity(refSpecs, options);

        try
        {
            await this.DownloadCoreAsync(refSpecs, options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            GitTrace.Failed(activity, e);
            throw;
        }
    }

    private Activity? StartFetchActivity(IEnumerable<string>? refSpecs, GitFetchOptions? options)
    {
        var activity = GitTrace.StartOperation(GitTrace.ActivityNames.Fetch);

        if (activity != null)
        {
            GitTrace.TagRemote(activity, this.Name, this.Url);
            activity.SetTag(GitTrace.TagNames.RefSpecs, refSpecs?.ToArray() ?? []);
            activity.SetTag(GitTrace.TagNames.Depth, options?.Depth ?? 0);
        }

        return activity;
    }

    private async Task DownloadCoreAsync(
        IEnumerable<string>? refSpecs = null,
        GitFetchOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        this.ThrowIfDetached();

        await this.ConnectOrResetOptionsAsync(GitDirection.Fetch, GitRemoteConnectOptions.FromFetchOptions(options), cancellationToken)
            .ConfigureAwait(false);

        await this.DownloadInternalAsync(refSpecs, options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Connects if needed, downloads, disconnects, updates the remote-tracking references (and FETCH_HEAD), and
    /// prunes when asked.
    /// </summary>
    /// <param name="refSpecs">The refspecs to fetch, or null/empty for the remote's configured fetch refspecs.</param>
    /// <param name="options">The fetch options, or null for the defaults.</param>
    /// <param name="reflogMessage">The reflog message for updated references, or null for "fetch &lt;name or url&gt;".</param>
    /// <param name="cancellationToken">Cancels the download.</param>
    /// <exception cref="InvalidOperationException">The remote has no repository (see <see cref="CreateDetached"/>).</exception>
    public async Task FetchAsync(
        IEnumerable<string>? refSpecs = null,
        GitFetchOptions? options = null,
        string? reflogMessage = null,
        CancellationToken cancellationToken = default)
    {
        using var activity = this.StartFetchActivity(refSpecs, options);

        try
        {
            await this.FetchCoreAsync(refSpecs, options, reflogMessage, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            GitTrace.Failed(activity, e);
            throw;
        }
    }

    private async Task FetchCoreAsync(
        IEnumerable<string>? refSpecs = null,
        GitFetchOptions? options = null,
        string? reflogMessage = null,
        CancellationToken cancellationToken = default)
    {
        this.ThrowIfDetached();

        var tagOption = this.downloadTags;
        var updateFlags = GitRemoteUpdateFlags.FetchHead;

        await this.ConnectOrResetOptionsAsync(GitDirection.Fetch, GitRemoteConnectOptions.FromFetchOptions(options), cancellationToken)
            .ConfigureAwait(false);

        if (options != null)
        {
            updateFlags = options.UpdateFlags;
            tagOption = options.DownloadTags;
        }

        try
        {
            // Connect and download everything
            await this.DownloadInternalAsync(refSpecs, options, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // The download is done, so the connection is no longer needed
            this.Disconnect();
        }

        // Create the remote-tracking references for all of the remote's branches
        this.UpdateTips(options?.Callbacks, updateFlags, tagOption, reflogMessage ?? $"fetch {this.Name ?? this.Url}");

        bool prune = options?.Prune switch
        {
            GitFetchPruneType.Prune => true,
            GitFetchPruneType.NoPrune => false,
            _ => this.pruneRefs
        };

        if (prune)
        {
            this.Prune(options?.Callbacks);
        }
    }

    /// <summary>
    /// Updates the remote-tracking references (and FETCH_HEAD) from what the remote advertised during the last
    /// download.
    /// </summary>
    /// <param name="callbacks">Receives <see cref="IGitRemoteCallbacks.UpdateReference"/> calls, may be null.</param>
    /// <param name="updateFlags">Whether to write FETCH_HEAD and report unchanged references.</param>
    /// <param name="downloadTags">How to handle tags; Unspecified uses <see cref="AutoTag"/>.</param>
    /// <param name="reflogMessage">The reflog message for updated references, or null for the default one.</param>
    public void UpdateTips(
        IGitRemoteCallbacks? callbacks = null,
        GitRemoteUpdateFlags updateFlags = GitRemoteUpdateFlags.FetchHead,
        GitRemoteAutoTagOption downloadTags = GitRemoteAutoTagOption.Unspecified,
        string? reflogMessage = null)
    {
        using var activity = GitTrace.StartOperation(GitTrace.ActivityNames.UpdateTips);
        GitTrace.TagRemote(activity, this.Name, this.Url);

        try
        {
            this.UpdateTipsCore(callbacks, updateFlags, downloadTags, reflogMessage);
        }
        catch (Exception e)
        {
            GitTrace.Failed(activity, e);
            throw;
        }
    }

    private void UpdateTipsCore(
        IGitRemoteCallbacks? callbacks = null,
        GitRemoteUpdateFlags updateFlags = GitRemoteUpdateFlags.FetchHead,
        GitRemoteAutoTagOption downloadTags = GitRemoteAutoTagOption.Unspecified,
        string? reflogMessage = null)
    {
        var repository = this.ThrowIfDetached();

        // When pushing, the push object updates its own tips
        if (this.push != null)
        {
            this.push.UpdateTips(callbacks);
            return;
        }

        var tagSpec = GitRefSpec.Parse(RefSpecTags, true);
        var refs = this.EnumerateRemoteReferences().ToList();

        var tagOption = downloadTags == GitRemoteAutoTagOption.Unspecified ? this.downloadTags : downloadTags;

        TruncateFetchHead(repository, updateFlags);

        if (tagOption == GitRemoteAutoTagOption.All)
        {
            this.UpdateTipsForSpec(callbacks, updateFlags, tagOption, tagSpec, tagSpec, refs, reflogMessage);
        }

        foreach (var spec in this.activeRefSpecs)
        {
            if (spec.Push)
            {
                continue;
            }

            this.UpdateTipsForSpec(callbacks, updateFlags, tagOption, tagSpec, spec, refs, reflogMessage);
        }

        // Opportunistic updates are only tried when the fetch and configured refspecs differ
        if (this.passedRefSpecs)
        {
            this.OpportunisticUpdates(callbacks, refs, reflogMessage);
        }
    }

    /// <summary>
    /// Deletes the remote-tracking references whose branch no longer exists on the remote (symbolic references
    /// like "origin/HEAD" are kept).
    /// </summary>
    /// <param name="callbacks">Receives <see cref="IGitRemoteCallbacks.UpdateReference"/> calls, may be null.</param>
    public void Prune(IGitRemoteCallbacks? callbacks = null)
    {
        using var activity = GitTrace.StartOperation(GitTrace.ActivityNames.Prune);
        GitTrace.TagRemote(activity, this.Name, this.Url);

        try
        {
            this.PruneCore(callbacks);
        }
        catch (Exception e)
        {
            GitTrace.Failed(activity, e);
            throw;
        }
    }

    private void PruneCore(IGitRemoteCallbacks? callbacks = null)
    {
        var repository = this.ThrowIfDetached();
        var zeroId = new GitObjectID(repository.ObjectIdType);

        var remoteRefs = this.EnumerateRemoteReferences().Select(head => head.Name).ToHashSet(StringComparer.Ordinal);

        // The references matching the destination of an active refspec
        var candidates = repository.References.EnumerateReferenceNames()
            .Where(name => this.MatchingDestinationRefSpec(name) != null)
            .ToList();

        // Drop the candidates for which at least one refspec still finds a remote reference
        candidates.RemoveAll(name =>
        {
            foreach (var spec in this.activeRefSpecs)
            {
                if (!spec.DestinationMatches(name))
                {
                    continue;
                }

                if (spec.TryTransformReverse(name, out string? source) && remoteRefs.Contains(source))
                {
                    return true;
                }
            }

            return false;
        });

        // What is left is removed, except symbolic references such as origin/HEAD: they never match a remote
        // reference, and they must be kept.
        foreach (string name in candidates)
        {
            // The reference is meant to go, so one that is already gone is not an error
            if (!repository.References.TryLookup(name, out var reference)
                || reference.ReferenceType == GitReferenceType.Symbolic)
            {
                continue;
            }

            var id = reference.DirectTarget;
            reference.Delete();

            callbacks?.UpdateReference(name, in id, in zeroId, null);
        }
    }

    private GitRepository ThrowIfDetached()
    {
        return this.Repository ?? throw new InvalidOperationException("Cannot download detached remote");
    }

    /// <summary>
    /// Connects if needed; when already connected, gives the transport the connect options to use.
    /// </summary>
    private async Task ConnectOrResetOptionsAsync(GitDirection direction, GitRemoteConnectOptions options, CancellationToken cancellationToken)
    {
        if (!this.Connected)
        {
            await this.ConnectAsync(direction, options, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            this.transport!.SetConnectOptions(options);
        }
    }

    /// <summary>
    /// Downloads from an already connected remote.
    /// </summary>
    private async Task DownloadInternalAsync(IEnumerable<string>? refSpecs, GitFetchOptions? options, CancellationToken cancellationToken)
    {
        var refs = this.EnumerateRemoteReferences().ToList();

        GitValueList<GitRefSpec> passedSpecs = new(2);

        if (refSpecs != null)
        {
            foreach (string refSpec in refSpecs)
            {
                passedSpecs.Add(GitRefSpec.Parse(refSpec, true));
            }
        }

        this.passedRefSpecs = passedSpecs.Count > 0;

        this.passiveRefSpecs.Clear();
        foreach (var spec in this.referenceSpecs)
        {
            spec.DoWhatIMeanOnce(refs, ref this.passiveRefSpecs);
        }

        this.activeRefSpecs.Clear();
        foreach (var spec in this.passedRefSpecs ? passedSpecs : this.referenceSpecs)
        {
            spec.DoWhatIMeanOnce(refs, ref this.activeRefSpecs);
        }

        this.push = null;

        await this.NegotiateFetchAsync(options, cancellationToken).ConfigureAwait(false);

        await this.DownloadPackAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Works out what we want, and tells the server what we want and have.
    /// </summary>
    internal async ValueTask NegotiateFetchAsync(GitFetchOptions? options, CancellationToken cancellationToken = default)
    {
        using var activity = GitTrace.StartOperation(GitTrace.ActivityNames.Negotiate);

        try
        {
            await this.NegotiateFetchCoreAsync(options, cancellationToken).ConfigureAwait(false);

            activity?.SetTag(GitTrace.TagNames.Wants, this.references.Count);
            activity?.SetTag(GitTrace.TagNames.NeedPack, this.needPack);
        }
        catch (Exception e)
        {
            GitTrace.Failed(activity, e);
            throw;
        }
    }

    private async ValueTask NegotiateFetchCoreAsync(GitFetchOptions? options, CancellationToken cancellationToken = default)
    {
        var repository = this.ThrowIfDetached();
        var transport = this.TransportOrThrow();

        this.needPack = false;

        if (options != null)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(options.Depth);
            this.negotiation.Depth = options.Depth;
        }

        var remoteOidType = transport.OidType;

        if (remoteOidType != repository.ObjectIdType)
        {
            throw new GitNetException(
                $"The remote uses {remoteOidType} object ids, but the repository uses {repository.ObjectIdType}");
        }

        this.FilterWants(options);

        // Nothing is wanted, so there's no need to negotiate
        if (!this.needPack)
        {
            return;
        }

        // With everything set up, send the server our wants and our haves
        this.negotiation.Refs = [.. this.references];
        this.negotiation.ShallowRoots = repository.GetShallowRoots();

        await transport.NegotiateFetchAsync(repository, this.negotiation, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Downloads the pack with the objects that were asked for, unless there is nothing to download.
    /// </summary>
    private async ValueTask DownloadPackAsync(CancellationToken cancellationToken)
    {
        // Nothing to download: no activity, like there's no pack
        if (!this.needPack)
        {
            return;
        }

        using var activity = GitTrace.StartOperation(GitTrace.ActivityNames.DownloadPack);

        try
        {
            await this.DownloadPackCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            GitTrace.Failed(activity, e);
            throw;
        }
        finally
        {
            if (activity != null)
            {
                var stats = this.stats;
                activity.SetTag(GitTrace.TagNames.TotalObjects, (long)stats.TotalObjects);
                activity.SetTag(GitTrace.TagNames.ReceivedObjects, (long)stats.ReceivedObjects);
                activity.SetTag(GitTrace.TagNames.LocalObjects, (long)stats.LocalObjects);
                activity.SetTag(GitTrace.TagNames.TotalDeltas, (long)stats.TotalDeltas);
                activity.SetTag(GitTrace.TagNames.ReceivedBytes, (long)stats.ReceivedBytes);
            }
        }
    }

    private async ValueTask DownloadPackCoreAsync(CancellationToken cancellationToken)
    {
        if (!this.needPack)
        {
            return;
        }

        var repository = this.ThrowIfDetached();
        var transport = this.TransportOrThrow();

        await transport.DownloadPackAsync(repository, this.stats, cancellationToken).ConfigureAwait(false);

        repository.WriteShallowRoots([.. transport.GetShallowRoots()]);
    }

    /// <summary>
    /// Works out which references to ask the server for, from the refspecs and the tag option.
    /// </summary>
    private void FilterWants(GitFetchOptions? options)
    {
        var tagSpec = GitRefSpec.Parse(RefSpecTags, true);
        var tagOption = this.downloadTags;

        if (options != null && options.DownloadTags != GitRemoteAutoTagOption.Unspecified)
        {
            tagOption = options.DownloadTags;
        }

        this.references.Clear();

        // An empty fetch refspec means the user gave none. That is fine: only the remote's HEAD is of interest,
        // and it is stored in FETCH_HEAD after the fetch.
        if (this.activeRefSpecs.Count == 0)
        {
            GitRefSpec.Parse(Constants.GitHeadFile, true).DoWhatIMeanOnce(this.references, ref this.activeRefSpecs);
        }

        // Handle remote heads
        foreach (var head in this.EnumerateRemoteReferences())
        {
            this.MaybeWant(head, tagSpec, tagOption);
        }

        // Handle explicitly specified OID specs
        foreach (var spec in this.activeRefSpecs)
        {
            if (!IsHexObjectId(spec.Source, this.Repository!.ObjectIdType))
            {
                continue;
            }

            this.MaybeWantOid(spec);
        }

        this.MarkLocal();
    }

    /// <summary>
    /// Whether the string is a full hexadecimal object id of the given type.
    /// </summary>
    private static bool IsHexObjectId(string value, GitObjectIDType oidType)
    {
        return value.Length == oidType.HexSize && !value.AsSpan().ContainsAnyExcept(Utilities.HexCharacters);
    }

    /// <summary>
    /// Adds a remote head to the references to fetch when a refspec or the tag option asks for it.
    /// </summary>
    private void MaybeWant(GitRemoteHead head, GitRefSpec tagSpec, GitRemoteAutoTagOption tagOption)
    {
        // Peeled tag entries ("refs/tags/x^{}") are not valid reference names
        if (!GitReference.IsReferenceNameValid(head.Name))
        {
            return;
        }

        // --tags adds a request for every tag, on top of what the remote's refspecs ask for.
        bool match = tagOption == GitRemoteAutoTagOption.All && tagSpec.SourceMatches(head.Name);

        if (match || this.MatchingRefSpec(head.Name) != null)
        {
            this.references.Add(head);
        }
    }

    /// <summary>
    /// Adds the object named by a refspec's source, which is an object id rather than a reference.
    /// </summary>
    private void MaybeWantOid(GitRefSpec spec)
    {
        var head = new GitRemoteHead()
        {
            Oid = GitObjectID.Parse(spec.Source, this.Repository!.ObjectIdType)
        };

        if (spec.Destination != null)
        {
            head.Name = spec.Destination;
        }

        this.localHeads.Add(head);
        this.references.Add(head);
    }

    /// <summary>
    /// Marks the wanted heads that the repository already has as local, and asks for a pack when one is missing.
    /// </summary>
    private void MarkLocal()
    {
        var odb = this.Repository!.ObjectDatabase;

        foreach (var head in this.references)
        {
            // An object we already have is not asked for again, unless we're unshallowing or changing the history depth:
            // then it is asked for even though it exists locally.
            if (this.negotiation.Depth == 0 && odb.Exists(head.Oid))
            {
                head.IsLocal = true;
            }
            else
            {
                this.needPack = true;
            }
        }
    }

    /// <summary>
    /// Truncates FETCH_HEAD before a fetch writes it, unless no FETCH_HEAD is wanted and the file does not exist yet.
    /// </summary>
    private static void TruncateFetchHead(GitRepository repository, GitRemoteUpdateFlags updateFlags)
    {
        string path = Path.Combine(repository.RequireGitDirectory(), Constants.GitFetchHeadFile);

        // When the update is suppressed, don't create an empty file
        if ((updateFlags & GitRemoteUpdateFlags.FetchHead) == 0 && !File.Exists(path))
        {
            return;
        }

        using (File.Create(path))
        {
        }

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, Constants.RefsFileMode);
        }
    }

    /// <summary>
    /// Updates the references of one refspec from the remote heads, or from the object id the refspec names.
    /// </summary>
    private void UpdateTipsForSpec(
        IGitRemoteCallbacks? callbacks,
        GitRemoteUpdateFlags updateFlags,
        GitRemoteAutoTagOption tagOption,
        GitRefSpec tagSpec,
        GitRefSpec spec,
        List<GitRemoteHead> refs,
        string? logMessage)
    {
        var repository = this.Repository!;
        var updateHeads = new List<GitRemoteHead>(16);

        // Update tips based on the remote heads
        foreach (var head in refs)
        {
            this.UpdateOneTip(updateHeads, spec, head, tagSpec, updateFlags, tagOption, logMessage, callbacks);
        }

        // Handle specified oid sources
        if (IsHexObjectId(spec.Source, repository.ObjectIdType))
        {
            var id = GitObjectID.Parse(spec.Source, repository.ObjectIdType);

            if (spec.Destination != null)
            {
                this.UpdateRef(spec.Destination, in id, spec, logMessage, callbacks);
            }

            updateHeads.Add(new GitRemoteHead { Oid = id, Name = spec.Source });
        }

        if ((updateFlags & GitRemoteUpdateFlags.FetchHead) != 0)
        {
            this.WriteFetchHead(spec, updateHeads);
        }
    }

    /// <summary>
    /// Updates the reference of one remote head, if a refspec maps it to one.
    /// </summary>
    private void UpdateOneTip(
        List<GitRemoteHead> updateHeads,
        GitRefSpec spec,
        GitRemoteHead head,
        GitRefSpec tagSpec,
        GitRemoteUpdateFlags updateFlags,
        GitRemoteAutoTagOption tagOption,
        string? logMessage,
        IGitRemoteCallbacks? callbacks)
    {
        var repository = this.Repository!;

        // Ignore malformed ref names, which also skips peeled tags such as tag^{}.
        if (!GitReference.IsReferenceNameValid(head.Name))
        {
            return;
        }

        bool autoTag = false;
        string? referenceName = null;

        // For a tag, check whether the auto-follow rules say to fetch it
        if (tagSpec.SourceMatches(head.Name))
        {
            if (tagOption == GitRemoteAutoTagOption.Auto)
            {
                autoTag = true;
            }

            if (tagOption != GitRemoteAutoTagOption.None)
            {
                referenceName = head.Name;
            }
        }

        // If the tag isn't auto-followed, check whether a refspec matches it
        if (!autoTag && spec.SourceMatches(head.Name))
        {
            if (spec.Destination != null)
            {
                if (!spec.TryTransform(head.Name, out referenceName))
                {
                    return;
                }
            }
            else
            {
                // A refspec with no destination is stored in FETCH_HEAD, even when nothing else is updated
                updateHeads.Add(head);
                return;
            }
        }

        // With no reference name left, the entry isn't wanted
        if (string.IsNullOrEmpty(referenceName))
        {
            return;
        }

        // In autotag mode, only create tags for objects the repository already has
        if (autoTag && !repository.ObjectDatabase.Exists(head.Oid))
        {
            return;
        }

        if (!autoTag)
        {
            updateHeads.Add(head);
        }

        bool found = repository.References.TryNameToId(referenceName, out var oldId);

        if (found && !spec.Force && !GitGraph.IsDescendantOf(repository, head.Oid, in oldId))
        {
            return;
        }

        if (!found)
        {
            oldId = new GitObjectID(repository.ObjectIdType);

            if (autoTag)
            {
                updateHeads.Add(head);
            }
        }

        bool updated = oldId != head.Oid;

        if (updated)
        {
            // In autotag mode, existing local tags are never overwritten
            if (autoTag && found)
            {
                return;
            }

            repository.References.Create(referenceName, head.Oid, !autoTag, logMessage);
        }

        if (callbacks == null || (!updated && (updateFlags & GitRemoteUpdateFlags.ReportUnchanged) == 0))
        {
            return;
        }

        callbacks.UpdateReference(referenceName, in oldId, head.Oid, spec);
    }

    /// <summary>
    /// Points the reference at the id: creates it when missing, else updates it if it still has the value read earlier.
    /// </summary>
    private void UpdateRef(string referenceName, in GitObjectID id, GitRefSpec spec, string? message, IGitRemoteCallbacks? callbacks)
    {
        var repository = this.Repository!;

        bool found = repository.References.TryNameToId(referenceName, out var oldId);

        if (found && oldId == id)
        {
            return;
        }

        // The reference was found: make sure it has not changed since it was read
        if (!found)
        {
            oldId = new GitObjectID(repository.ObjectIdType);
            repository.References.Create(referenceName, in id, true, message);
        }
        else
        {
            repository.References.CreateMatching(referenceName, in id, true, in oldId, message);
        }

        callbacks?.UpdateReference(referenceName, in oldId, in id, spec);
    }

    /// <summary>
    /// Writes the FETCH_HEAD entries for the updated heads.
    /// </summary>
    private void WriteFetchHead(GitRefSpec spec, List<GitRemoteHead> updateHeads)
    {
        // No heads, nothing to do
        if (updateHeads.Count == 0)
        {
            return;
        }

        var repository = this.Repository!;

        // If the refspec is "*" (not "dir/*"), include tags
        bool includeAllFetchHeads = spec.Source == Constants.RefsHeadsDir + "*";

        GitRemoteHead? mergeRemoteRef;

        // Determine what to merge: for a wildcard refspec, just use HEAD
        if (spec.IsWildcard)
        {
            mergeRemoteRef = repository.References.TryLookup(Constants.GitHeadFile, out var headRef)
                ? this.RemoteHeadForReference(spec, updateHeads, headRef)
                : null;
        }
        else
        {
            // With a single refspec fetched, it is the only entry in FETCH_HEAD
            mergeRemoteRef = RemoteHeadForFetchSpecSource(updateHeads, spec.Source);
        }

        var entries = new List<GitFetchHeadEntry>(updateHeads.Count);

        // Create the FETCH_HEAD file
        foreach (var remoteRef in updateHeads)
        {
            bool mergeThisFetchHead = ReferenceEquals(mergeRemoteRef, remoteRef);

            if (!includeAllFetchHeads && !spec.SourceMatches(remoteRef.Name) && !mergeThisFetchHead)
            {
                continue;
            }

            entries.Add(GitFetchHead.CreateEntry(remoteRef.Oid, mergeThisFetchHead, remoteRef.Name, this.Url));
        }

        GitFetchHead.Write(repository, entries);
    }

    /// <summary>
    /// Gets the updated head whose name is the refspec's source, or null when there is none.
    /// </summary>
    private static GitRemoteHead? RemoteHeadForFetchSpecSource(List<GitRemoteHead> updateHeads, string? fetchSpecSource)
    {
        return fetchSpecSource == null ? null : updateHeads.Find(head => head.Name == fetchSpecSource);
    }

    /// <summary>
    /// The remote head that the given local branch (usually HEAD) tracks.
    /// </summary>
    private GitRemoteHead? RemoteHeadForReference(GitRefSpec spec, List<GitRemoteHead> updateHeads, GitReference reference)
    {
        string? referenceName;

        if (reference.TryResolve(out var resolved))
        {
            referenceName = resolved.ReferenceName;
        }
        else if (reference.ReferenceType == GitReferenceType.Symbolic)
        {
            // On an unborn branch, act as if nothing happened
            referenceName = reference.SymbolicTarget;
        }
        else
        {
            // The reference may not resolve, e.g. if it points at something invalid; then there is no remote head for it.
            referenceName = null;
        }

        if (referenceName == null || !this.TryGetReferenceToUpdate(spec, referenceName, out string? remoteName))
        {
            return null;
        }

        return RemoteHeadForFetchSpecSource(updateHeads, remoteName);
    }

    /// <summary>
    /// When <paramref name="referenceName"/> is a branch whose upstream is this remote, gets the name of that upstream
    /// branch on the remote.
    /// </summary>
    private bool TryGetReferenceToUpdate(GitRefSpec spec, string referenceName, out string? remoteName)
    {
        remoteName = null;

        var repository = this.Repository!;

        if (!GitReference.ReferenceNameIsBranch(referenceName)
            || referenceName.Length == Constants.RefsHeadsDir.Length
            || this.Name == null)
        {
            return false;
        }

        // Having no upstream is not an error
        string? upstreamRemote = repository.BranchUpstreamRemote(referenceName);

        if (upstreamRemote != this.Name)
        {
            return false;
        }

        string? upstreamName;
        try
        {
            upstreamName = repository.BranchUpstreamName(referenceName);
        }
        catch (GitRemoteNotFoundException)
        {
            return false;
        }

        if (upstreamName == null || !spec.DestinationMatches(upstreamName))
        {
            return false;
        }

        return spec.TryTransformReverse(upstreamName, out remoteName);
    }

    /// <summary>
    /// When explicit refspecs were fetched, also update the remote-tracking branches the configured refspecs map
    /// them to, without adding them to FETCH_HEAD.
    /// </summary>
    private void OpportunisticUpdates(IGitRemoteCallbacks? callbacks, List<GitRemoteHead> refs, string? message)
    {
        foreach (var head in refs)
        {
            if (!GitReference.IsReferenceNameValid(head.Name))
            {
                continue;
            }

            foreach (var active in this.activeRefSpecs)
            {
                if (!active.SourceMatches(head.Name))
                {
                    continue;
                }

                foreach (var passive in this.passiveRefSpecs)
                {
                    if (!passive.SourceMatches(head.Name))
                    {
                        continue;
                    }

                    // A refspec used for this fetch matches the source of one of the configured refspecs, so that remote-tracking
                    // branch is updated, but not added to FETCH_HEAD
                    if (passive.Destination != null && passive.TryTransform(head.Name, out string? referenceName))
                    {
                        this.UpdateRef(referenceName, head.Oid, passive, message, callbacks);
                    }
                }
            }
        }
    }
}
