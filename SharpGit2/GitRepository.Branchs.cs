using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

using JetBrains.Annotations;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    /// <summary>Creates and deletes the branches of the repository.</summary>
    public BranchCollection Branches => new(this);

    /// <summary>Creates and deletes the branches of a repository, returned by <see cref="Branches"/>.</summary>
    [PublicAPI]
    public readonly struct BranchCollection(GitRepository parentRepository)
    {
        /// <summary>
        /// Creates a local branch pointing at <paramref name="target"/>.
        /// </summary>
        /// <exception cref="GitBranchExistsException">
        /// The branch exists and <paramref name="force"/> is <see langword="false"/>.
        /// </exception>
        public GitLocalBranch Create(string branchName, GitCommit target, bool force)
        {
            return parentRepository.BranchCreate(branchName, target, force);
        }

        /// <summary>
        /// Creates a local branch pointing at the commit of <paramref name="target"/>, using its description in the
        /// reflog message.
        /// </summary>
        /// <exception cref="GitBranchExistsException">
        /// The branch exists and <paramref name="force"/> is <see langword="false"/>.
        /// </exception>
        public GitLocalBranch Create(string branchName, GitAnnotatedCommit target, bool force)
        {
            return parentRepository.BranchCreate(branchName, target, force);
        }

        /// <summary>
        /// The local and remote-tracking branches, in reference iteration order.
        /// </summary>
        public IEnumerable<GitBranch> Enumerate()
        {
            return parentRepository.BranchEnumerate<GitBranch>();
        }

        /// <summary>
        /// The local branches.
        /// </summary>
        public IEnumerable<GitLocalBranch> EnumerateLocal()
        {
            return parentRepository.BranchEnumerate<GitLocalBranch>();
        }

        /// <summary>
        /// The remote-tracking branches.
        /// </summary>
        public IEnumerable<GitRemoteBranch> EnumerateRemote()
        {
            return parentRepository.BranchEnumerate<GitRemoteBranch>();
        }

        /// <summary>
        /// Looks up the local branch <c>refs/heads/&lt;branchName&gt;</c>.
        /// </summary>
        /// <exception cref="GitBranchNotFoundException">There is no such branch.</exception>
        public GitLocalBranch Lookup(string branchName)
        {
            return parentRepository.BranchLookup(branchName);
        }

        /// <inheritdoc cref="Lookup"/>
        /// <returns><see langword="false"/> when there is no such branch.</returns>
        public bool TryLookup(string branchName, [NotNullWhen(true)] out GitLocalBranch? branch)
        {
            return parentRepository.BranchTryLookup(branchName, out branch);
        }

        /// <summary>
        /// Looks up the remote-tracking branch <c>refs/remotes/&lt;branchName&gt;</c>, e.g. <c>origin/main</c>.
        /// </summary>
        /// <exception cref="GitBranchNotFoundException">There is no such branch.</exception>
        public GitRemoteBranch LookupRemote(string branchName)
        {
            return parentRepository.BranchLookupRemote(branchName);
        }

        /// <inheritdoc cref="LookupRemote"/>
        /// <returns><see langword="false"/> when there is no such branch.</returns>
        public bool TryLookupRemote(string branchName, [NotNullWhen(true)] out GitRemoteBranch? branch)
        {
            return parentRepository.BranchTryLookupRemote(branchName, out branch);
        }

        /// <summary>
        /// The name of the reference the local branch <paramref name="referenceName"/> tracks, from its
        /// configuration.
        /// </summary>
        /// <returns><see langword="null"/> when no upstream is configured.</returns>
        public string? GetUpstreamName(string referenceName)
        {
            return parentRepository.BranchUpstreamName(referenceName);
        }

        /// <summary>
        /// The remote whose fetch refspecs map to the remote-tracking branch <paramref name="referenceName"/>.
        /// </summary>
        /// <returns><see langword="null"/> when no remote matches.</returns>
        public string? GetRemoteName(string referenceName)
        {
            return parentRepository.BranchRemoteName(referenceName);
        }

        /// <summary>
        /// The <c>branch.&lt;name&gt;.remote</c> value of the local branch <paramref name="referenceName"/>.
        /// </summary>
        public string? GetUpstreamRemote(string referenceName)
        {
            return parentRepository.BranchUpstreamRemote(referenceName);
        }

        /// <summary>
        /// The <c>branch.&lt;name&gt;.merge</c> value of the local branch <paramref name="referenceName"/>.
        /// </summary>
        public string? GetUpstreamMerge(string referenceName)
        {
            return parentRepository.BranchUpstreamMerge(referenceName);
        }
    }

    internal GitLocalBranch BranchCreate(string branchName, GitCommit commit, bool force)
    {
        Span<char> commidId = stackalloc char[GitObjectID.MaxHexSize];

        bool success = commit.ObjectID.TryFormat(commidId, out int written);
        Debug.Assert(success);

        // Only the written characters: a SHA-1 id doesn't fill the buffer
        return this.CreateBranch(branchName, commit, commidId[..written], force);
    }

    internal GitLocalBranch BranchCreate(string branchName, GitAnnotatedCommit commit, bool force)
    {
        ArgumentNullException.ThrowIfNull(commit);

        return this.CreateBranch(branchName, commit.Commit, commit.Description, force);
    }

    // Enumerates the references and keeps those of the branch type
    internal IEnumerable<TBranch> BranchEnumerate<TBranch>() where TBranch : GitBranch
    {
        foreach (var reference in this.ReferencesEnumerate(null))
        {
            if (reference is TBranch branch)
            {
                yield return branch;
            }
        }
    }

    internal GitLocalBranch BranchLookup(string branchName)
    {
        return this.BranchTryLookup(branchName, out var branch)
            ? branch
            : throw new GitBranchNotFoundException($"Cannot locate local branch '{branchName}'!");
    }

    internal bool BranchTryLookup(string branchName, [NotNullWhen(true)] out GitLocalBranch? branch)
    {
        branch = this.TryGetBranchReference(branchName, Constants.RefsHeadsDir) as GitLocalBranch;
        return branch != null;
    }

    internal GitRemoteBranch BranchLookupRemote(string branchName)
    {
        return this.BranchTryLookupRemote(branchName, out var branch)
            ? branch
            : throw new GitBranchNotFoundException($"Cannot locate remote-tracking branch '{branchName}'!");
    }

    internal bool BranchTryLookupRemote(string branchName, [NotNullWhen(true)] out GitRemoteBranch? branch)
    {
        branch = this.TryGetBranchReference(branchName, Constants.RefsRemotesDir) as GitRemoteBranch;
        return branch != null;
    }

    // Looks up a branch's reference from its name under the prefix
    private GitReference? TryGetBranchReference(string branchName, string prefix)
    {
        ArgumentNullException.ThrowIfNull(branchName);

        // An invalid name is an error, not a missing branch
        string referenceName = GitReference.ReferenceNormalizeForRepo(this, GitPath.PosixJoin(prefix, branchName), true);

        return this.References.TryLookup(referenceName, out var reference) ? reference : null;
    }

    internal string? BranchUpstreamName(string referenceName)
    {
        if (!GitReference.ReferenceNameIsBranch(referenceName))
        {
            GitReference.ThrowNotLocalBranch(referenceName);
        }

        using var configSnap = this.Config.CreateSnapshot();
        var branchName = GitReference.GetBranchName(referenceName);

        string? remoteName = configSnap.GetString($"branch.{branchName}.remote");
        string? mergeName = configSnap.GetString($"branch.{branchName}.merge");

        if (string.IsNullOrEmpty(remoteName) || string.IsNullOrEmpty(mergeName))
        {
            return null; // Not Found
        }

        if (remoteName != ".")
        {
            // A missing remote means there is no upstream
            if (!this.RemoteTryLookup(remoteName, out var remote))
            {
                return null;
            }

            using (remote)
            {
                return remote.MatchingRefSpec(mergeName)?.TryTransform(mergeName, out string? name) == true ? name : null;
            }
        }
        else
        {
            return mergeName;
        }
    }

    internal string? BranchRemoteName(string referenceName)
    {
        if (!GitReference.ReferenceNameIsRemote(referenceName))
        {
            throw new ArgumentException($"Reference '{referenceName}' is not a remote branch!");
        }

        string? remoteName = null;

        foreach (var remote in this.RemoteEnumerate())
        {
            using (remote)
            {
                if (remote.MatchingDestinationRefSpec(referenceName) == null)
                {
                    continue;
                }

                if (remoteName != null)
                {
                    // More than one remote matches, so the reference is ambiguous
                    throw new GitReferenceException($"reference '{referenceName}' is ambiguous");
                }

                remoteName = remote.Name;
            }
        }

        return remoteName;
    }

    internal string? BranchUpstreamRemote(string referenceName)
    {
        if (!GitReference.ReferenceNameIsBranch(referenceName))
        {
            GitReference.ThrowNotLocalBranch(referenceName);
        }

        var nameSpan = GitReference.GetBranchName(referenceName);

        // An empty value means there is no upstream
        return this.Config.GetString($"branch.{nameSpan}.remote") is { Length: > 0 } remote ? remote : null;
    }

    internal string? BranchUpstreamMerge(string referenceName)
    {
        if (!GitReference.ReferenceNameIsBranch(referenceName))
        {
            GitReference.ThrowNotLocalBranch(referenceName);
        }

        var nameSpan = GitReference.GetBranchName(referenceName);

        // An empty value means there is no upstream
        return this.Config.GetString($"branch.{nameSpan}.merge") is { Length: > 0 } merge ? merge : null;
    }


    // Creates the branch, after checking its name and that the commit belongs to this repository
    private GitLocalBranch CreateBranch(string branchName, GitCommit commit, ReadOnlySpan<char> from, bool force)
    {
        ArgumentNullException.ThrowIfNull(branchName);
        ArgumentNullException.ThrowIfNull(commit);

        if (commit.Repository != this)
        {
            throw new ArgumentException("The commit given does not belong to this repository!", nameof(commit));
        }

        if (!IsBranchNameValid(branchName))
        {
            throw new GitReferenceException($"The branch name '{branchName}' is not valid!");
        }

        if (force && !this.IsBare && this.BranchTryLookup(branchName, out var existing) && existing.IsHead)
        {
            throw new GitReferenceException(
                $"Cannot force update branch '{branchName}' as it is the current HEAD of the repository!");
        }

        string canonicalBranchName = GitPath.PosixJoin(Constants.RefsHeadsDir, branchName);

        GitReference reference;
        try
        {
            reference = this.References.Create(canonicalBranchName, in commit.ObjectID, force, $"branch: Created from {from}");
        }
        catch (GitExistsException e)
        {
            throw new GitBranchExistsException($"A branch named '{branchName}' already exists!", e);
        }

        return (GitLocalBranch)reference;
    }

    // A branch name can't start with '-' or be HEAD
    private static bool IsBranchNameValid(string branchName)
    {
        return !branchName.StartsWith('-') && branchName != Constants.GitHeadFile;
    }
}
