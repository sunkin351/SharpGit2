using System.Runtime.ExceptionServices;

using SharpGit2.Managed.Remote.Push;

namespace SharpGit2.Managed.Remote;

/// <summary>
/// Pushing: uploading the references and objects, and updating the remote-tracking references.
/// </summary>
public sealed partial class GitRemote
{
    /// <summary>
    /// The last push, or null. Holds the server's answer for each reference.
    /// </summary>
    public GitPush? LastPush => this.push;

    /// <summary>
    /// Connects if needed and sends the references and the objects the remote lacks, without updating any local
    /// reference.
    /// </summary>
    /// <param name="refSpecs">The refspecs to push ("src:dst", ":dst" deletes), or null/empty for the remote's
    /// configured push refspecs.</param>
    /// <param name="options">The push options, or null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the upload.</param>
    /// <remarks>
    /// A reference update the server rejects does not throw; check <see cref="IGitRemoteCallbacks.PushUpdateReference"/>
    /// or <see cref="LastPush"/>.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The remote has no repository (see <see cref="CreateDetached"/>).</exception>
    /// <exception cref="GitNonFastForwardException">An update would lose commits on the remote and is not forced.</exception>
    public async Task UploadAsync(
        IEnumerable<string>? refSpecs = null,
        GitPushOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        using var activity = GitTrace.StartOperation(GitTrace.ActivityNames.Upload);
        GitTrace.TagRemote(activity, this.Name, this.PushUrl ?? this.Url);
        activity?.SetTag(GitTrace.TagNames.RefSpecs, refSpecs?.ToArray() ?? []);

        try
        {
            await this.UploadCoreAsync(refSpecs, options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            GitTrace.Failed(activity, e);
            throw;
        }
        finally
        {
            if (activity != null && this.push is { } push)
            {
                activity.SetTag(GitTrace.TagNames.PushedReferences, push.Status.Count);
                activity.SetTag(GitTrace.TagNames.RejectedReferences, push.Status.Count(status => !status.Accepted));
            }
        }
    }

    private async Task UploadCoreAsync(
        IEnumerable<string>? refSpecs = null,
        GitPushOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        this.ThrowIfDetached();

        var connectOptions = GitRemoteConnectOptions.FromPushOptions(options);

        await this.ConnectOrResetOptionsAsync(GitDirection.Push, connectOptions, cancellationToken).ConfigureAwait(false);

        var refs = this.EnumerateRemoteReferences().ToList();

        this.activeRefSpecs.Clear();
        foreach (var spec in this.referenceSpecs)
        {
            spec.DoWhatIMeanOnce(refs, ref this.activeRefSpecs);
        }

        var push = this.push = new GitPush(this, options);

        var passed = refSpecs?.ToList();

        if (passed is { Count: > 0 })
        {
            foreach (string refSpec in passed)
            {
                push.AddRefSpec(refSpec);
            }
        }
        else
        {
            foreach (var spec in this.referenceSpecs)
            {
                if (spec.Push)
                {
                    push.AddRefSpec(spec.InputString);
                }
            }
        }

        Exception? error = null;

        try
        {
            await push.FinishAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            error = ex;
        }

        // The per-reference results are reported even when the push failed
        if (connectOptions.Callbacks is { } callbacks)
        {
            try
            {
                foreach (var status in push.Status)
                {
                    callbacks.PushUpdateReference(status.Reference, status.Message);
                }
            }
            catch (Exception ex) when (error == null)
            {
                error = ex;
            }
        }

        if (error != null)
        {
            ExceptionDispatchInfo.Throw(error);
        }
    }

    /// <summary>
    /// Connects if needed, uploads, updates the remote-tracking references for the accepted updates, and disconnects.
    /// </summary>
    /// <inheritdoc cref="UploadAsync" path="/param"/>
    /// <inheritdoc cref="UploadAsync" path="/remarks"/>
    /// <inheritdoc cref="UploadAsync" path="/exception"/>
    public async Task PushAsync(
        IEnumerable<string>? refSpecs = null,
        GitPushOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        using var activity = GitTrace.StartOperation(GitTrace.ActivityNames.Push);
        GitTrace.TagRemote(activity, this.Name, this.PushUrl ?? this.Url);
        activity?.SetTag(GitTrace.TagNames.RefSpecs, refSpecs?.ToArray() ?? []);

        try
        {
            await this.PushCoreAsync(refSpecs, options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            GitTrace.Failed(activity, e);
            throw;
        }
    }

    private async Task PushCoreAsync(
        IEnumerable<string>? refSpecs = null,
        GitPushOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        this.ThrowIfDetached();

        try
        {
            await this.UploadAsync(refSpecs, options, cancellationToken).ConfigureAwait(false);

            this.UpdateTips(options?.Callbacks);
        }
        finally
        {
            this.Disconnect();
        }
    }
}
