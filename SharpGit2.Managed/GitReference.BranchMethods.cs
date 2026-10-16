using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed;

public sealed partial class GitReference
{
    internal string BranchGetName()
    {
        return Utilities.GetPooledString(this.BranchGetNameSpan());
    }

    internal ReadOnlySpan<char> BranchGetNameSpan()
    {
        return GetBranchName(this.ReferenceName);
    }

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

    internal bool BranchIsHead()
    {
        if (!this.IsBranch)
        {
            return false;
        }

        var head = this.Repository.GetHead();

        if (head is null or { ReferenceType: GitReferenceType.Symbolic, ReferenceName: "HEAD" }) // Not found or unborn branch
        {
            return false;
        }

        return head.ReferenceName == this.ReferenceName;
    }

    internal bool BranchIsCheckedOut()
    {
        if (!this.IsBranch)
        {
            return false;
        }

        string branchReferenceName = this.ReferenceName;

        foreach (var worktree in this.Repository.EnumerateWorktreesInternal())
        {
            var head = worktree.References.Lookup(Constants.GitHeadFile);

            if (head is not { ReferenceType: GitReferenceType.Symbolic })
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

    internal bool BranchTryGetUpstream([NotNullWhen(true)] out GitReference? upstream)
    {
        upstream = null;

        var owner = this.Repository;

        string? upstreamName = owner.BranchUpstreamName(this.ReferenceName);

        if (upstreamName == null)
        {
            return false;
        }

        var reference = owner.ReferenceLookup(upstreamName);

        if (reference == null)
        {
            return false;
        }

        upstream = reference;
        return true;
    }

    internal void BranchSetUpstream(string? branchName)
    {
        string referenceName = this.ReferenceName;

        if (!ReferenceNameIsBranch(referenceName))
        {
            ThrowNotLocalBranch(referenceName);
        }

        var owner = this.Repository;
        var config = owner.Config;

        var shortName = GetBranchName(referenceName);

        if (string.IsNullOrEmpty(branchName))
        {
            config.DeleteEntry($"branch.{shortName}.remote");
            config.DeleteEntry($"branch.{shortName}.merge");
            return;
        }

        GitReference? upstream;
        bool local;
        if ((upstream = owner.BranchLookup(branchName, GitBranchType.Local)) != null)
        {
            local = true;
        }
        else if ((upstream = owner.BranchLookup(branchName, GitBranchType.Remote)) != null)
        {
            local = false;
        }
        else
        {
            throw new GitReferenceException($"Cannot set upstream for branch '{shortName}', given upstream branch was not found!");
        }

        string remoteName = local ? "." : owner.BranchRemoteName(upstream.ReferenceName)!;

        Debug.Assert(remoteName != null);

        config.Set($"branch.{shortName}.remote", remoteName);

        string mergeRefSpec;
        if (local)
        {
            mergeRefSpec = upstream.ReferenceName;
        }
        else
        {
            using var remote = owner.RemoteLookup(remoteName);

            if (remote == null)
                throw new GitConfigException($"Remote for upstream branch '{branchName}' could not be found!");

            var refSpec = remote.MatchingDestinationRefSpec(upstream.ReferenceName);

            if (refSpec == null)
            {
                throw new GitReferenceException("Upstream reference name did not match any destination reference Spec!");
            }

            if (!refSpec.TryTransformReverse(upstream.ReferenceName, out mergeRefSpec!))
            {
                // TODO: Need a descriptive message for this exception
                throw new GitReferenceException("");
            }
        }

        config.Set($"branch.{shortName}.merge", mergeRefSpec);
    }

    internal GitReference BranchMove(string newName, bool force)
    {
        if (!this.IsBranch)
        {
            ThrowNotLocalBranch(this.ReferenceName);
        }

        string newReferenceName = GitPath.PosixJoin(Constants.RefsHeadsDir, newName);

        var newReference = this.Rename(
            newReferenceName,
            force,
            $"branch: renamed {this.ReferenceName} to {newReferenceName}");

        string oldConfigSection = $"branch.{this.BranchGetNameSpan()}";
        string newConfigSection = $"branch.{newName}";

        GitConfig.RenameSection(this.Repository, oldConfigSection, newConfigSection);

        return newReference;
    }

    internal void BranchDelete()
    {
        if (this.BranchIsHead())
        {
            throw new GitReferenceException(
                $"Cannot delete branch '{this.ReferenceName}' as it is the current HEAD of the repository!");
        }

        if (this.IsBranch && this.BranchIsCheckedOut())
        {
            throw new GitReferenceException(
                $"Cannot delete branch '{this.ReferenceName}' as it is the current HEAD of a linked repository!");
        }

        string configSection = $"branch.{this.BranchGetNameSpan()}";

        GitConfig.RenameSection(this.Repository, configSection, null);

        this.Delete();
    }

    internal static void ThrowNotLocalBranch(string referenceName)
    {
        throw new GitReferenceException($"Reference '{referenceName}' is not a local branch!");
    }

    internal static bool BranchNameIsValid(string name)
    {
        if (string.IsNullOrEmpty(name) || name.StartsWith('-') || name == Constants.GitHeadFile)
        {
            return false;
        }

        return IsReferenceNameValid($"{Constants.RefsHeadsDir}{name}");
    }
}