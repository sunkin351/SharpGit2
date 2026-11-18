using System.Diagnostics.CodeAnalysis;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed;

public sealed partial class GitLocalBranch
{
    // Whether HEAD points to this branch
    private bool BranchIsHead()
    {
        var references = this.Repository.References;

        // A missing or unborn HEAD isn't this branch
        if (!references.TryLookup(Constants.GitHeadFile, out var head))
        {
            return false;
        }

        if (head.ReferenceType == GitReferenceType.Symbolic)
        {
            head = references.LookupResolved(head.SymbolicTarget!);

            if (head == null)
            {
                return false;
            }
        }

        return head.ReferenceName == this.ReferenceName;
    }

    // Whether a worktree of the repository has this branch checked out
    internal bool BranchIsCheckedOut()
    {
        string branchReferenceName = this.ReferenceName;

        try
        {
            return IsCheckedOutInAnyWorktree(this.Repository, branchReferenceName);
        }
        catch (GitRepositoryNotFoundException)
        {
            // A worktree, or the common directory (e.g. one without HEAD), that can't be opened counts as not checked out,
            // not as an error
            return false;
        }
    }

    private static bool IsCheckedOutInAnyWorktree(GitRepository repository, string branchReferenceName)
    {
        foreach (var worktree in repository.EnumerateWorktreesInternal())
        {
            if (worktree.IsBare)
            {
                continue;
            }

            if (!worktree.References.TryLookup(Constants.GitHeadFile, out var head)
                || head.ReferenceType != GitReferenceType.Symbolic)
            {
                continue;
            }

            if (head.SymbolicTarget == branchReferenceName)
            {
                return true;
            }
        }

        return false;
    }

    // The upstream reference this branch tracks, from its configuration
    internal bool BranchTryGetUpstream([NotNullWhen(true)] out GitReference? upstream)
    {
        var owner = this.Repository;

        string? upstreamName = owner.BranchUpstreamName(this.ReferenceName);

        if (upstreamName == null)
        {
            upstream = null;
            return false;
        }

        return owner.References.TryLookup(upstreamName, out upstream);
    }

    // Sets the upstream of this branch, or removes it when the name is null
    private void BranchSetUpstream(string? branchName)
    {
        var owner = this.Repository;
        var config = owner.Config;

        var shortName = this.NameSpan;

        // We're unsetting, delegate and bail-out
        if (branchName == null)
        {
            // A missing entry is an error; the remote entry is deleted first
            DeleteUpstreamEntry(config, shortName, "remote");
            DeleteUpstreamEntry(config, shortName, "merge");
            return;
        }

        // Resolve the name to a branch first
        GitBranch upstream;
        if (owner.BranchTryLookup(branchName, out GitLocalBranch? localUpstream))
        {
            upstream = localUpstream;
        }
        else if (owner.BranchTryLookupRemote(branchName, out GitRemoteBranch? remoteUpstream))
        {
            upstream = remoteUpstream;
        }
        else
        {
            throw new GitBranchNotFoundException($"Cannot set upstream for branch '{shortName}': no branch named '{branchName}'!");
        }

        // Local-tracking branches use "." as the remote (this repository), and their branch name is the reference name itself.
        // Any other branch needs the name of its remote-tracking counterpart on that remote.
        bool local = upstream is GitLocalBranch;

        string remoteName = local
            ? "."
            : owner.BranchRemoteName(upstream.ReferenceName)
              ?? throw new GitReferenceException($"could not determine remote for '{upstream.ReferenceName}'");

        // Write the new upstream name into the configuration
        config.Set($"branch.{shortName}.remote", remoteName);

        string mergeRefSpec;
        if (local)
        {
            // For a local branch, the upstream reference name is used as is
            mergeRefSpec = upstream.ReferenceName;
        }
        else
        {
            // The name is mapped through the remote's fetch refspecs; the remote exists, since its refspecs just matched
            using var remote = owner.RemoteLookup(remoteName);

            var refSpec = remote.MatchingDestinationRefSpec(upstream.ReferenceName);

            if (refSpec == null || !refSpec.TryTransformReverse(upstream.ReferenceName, out mergeRefSpec!))
            {
                // This fails after branch.<name>.remote has been written
                throw new GitReferenceException(
                    $"cannot map '{upstream.ReferenceName}' back to a reference on remote '{remoteName}'");
            }
        }

        // Write the merge refspec into the configuration
        config.Set($"branch.{shortName}.merge", mergeRefSpec);
    }

    private static void DeleteUpstreamEntry(GitConfig config, ReadOnlySpan<char> shortName, string key)
    {
        if (!config.DeleteEntry($"branch.{shortName}.{key}"))
        {
            // Fails with the configuration's "could not find key" message, as git reports for the same case
            throw new GitConfigException($"branch '{shortName}' has no upstream information");
        }
    }

    // Renames a local branch
    private GitLocalBranch BranchMove(string newName, bool force)
    {
        ArgumentNullException.ThrowIfNull(newName);

        string newReferenceName = GitPath.PosixJoin(Constants.RefsHeadsDir, newName);

        GitReference newReference;

        // Update the reference first, then the configuration, so a failure leaves the configuration intact
        try
        {
            newReference = this.Rename(
                newReferenceName,
                force,
                $"branch: renamed {this.ReferenceName} to {newReferenceName}");
        }
        catch (GitExistsException e)
        {
            throw new GitBranchExistsException($"A branch named '{newName}' already exists!", e);
        }

        string oldConfigSection = $"branch.{this.NameSpan}";
        string newConfigSection = $"branch.{newName}";

        GitConfig.RenameSection(this.Repository, oldConfigSection, newConfigSection);

        // The renamed reference is under refs/heads/ too, so the factory made it a local branch
        return (GitLocalBranch)newReference;
    }

    // Deletes a local branch
    private void BranchDelete()
    {
        if (this.BranchIsHead())
        {
            throw new GitReferenceException(
                $"Cannot delete branch '{this.ReferenceName}' as it is the current HEAD of the repository!");
        }

        if (this.BranchIsCheckedOut())
        {
            throw new GitReferenceException(
                $"Cannot delete branch '{this.ReferenceName}' as it is the current HEAD of a linked repository!");
        }

        GitConfig.RenameSection(this.Repository, $"branch.{this.NameSpan}", null);

        this.Delete();
    }
}

public partial class GitReference
{
    /// <summary>
    /// The branch name of a local (<c>refs/heads/</c>) or remote-tracking (<c>refs/remotes/</c>) branch reference name.
    /// </summary>
    internal static ReadOnlySpan<char> GetBranchName(string referenceName)
    {
        ArgumentException.ThrowIfNullOrEmpty(referenceName);

        if (referenceName.StartsWith(Constants.RefsHeadsDir)) // local branch
        {
            return referenceName.AsSpan(Constants.RefsHeadsDir.Length);
        }
        else if (referenceName.StartsWith(Constants.RefsRemotesDir)) // remote branch
        {
            return referenceName.AsSpan(Constants.RefsRemotesDir.Length);
        }
        else
        {
            throw new ArgumentException("Invalid branch reference name!");
        }
    }

    internal static void ThrowNotLocalBranch(string referenceName)
    {
        throw new GitReferenceException($"Reference '{referenceName}' is not a local branch!");
    }

    // Whether the name is valid for a new local branch
    internal static bool BranchNameIsValid(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.StartsWith('-') || name == Constants.GitHeadFile)
        {
            return false;
        }

        return IsReferenceNameValid($"{Constants.RefsHeadsDir}{name}");
    }
}
