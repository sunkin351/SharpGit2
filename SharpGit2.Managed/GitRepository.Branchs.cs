using System.Diagnostics;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    // These methods
    internal GitReference BranchCreate(string branchName, GitCommit commit, bool force)
    {
        Span<char> commidId = stackalloc char[GitObjectID.MaxHexSize];

        bool success = commit.ObjectID.TryFormat(commidId, out int written);
        Debug.Assert(success);

        // Only the written characters: a SHA-1 id doesn't fill the buffer
        return this.CreateBranch(branchName, commit, commidId[..written], force);
    }

    internal GitReference BranchCreate(string branchName, GitAnnotatedCommit commit, bool force)
    {
        return this.CreateBranch(branchName, commit.Commit, commit.Description, force);
    }

    internal IEnumerable<(GitBranch, GitBranchType)> BranchEnumerate(GitBranchType type)
    {
        switch (type)
        {
            case GitBranchType.Local:
                return EnumerateLocal(this);
            case GitBranchType.Remote:
                return EnumerateRemote(this);
            case GitBranchType.All:
                return EnumerateAll(this);
            default:
                throw new ArgumentOutOfRangeException(nameof(type), type, null);
        }

        static IEnumerable<(GitBranch, GitBranchType)> EnumerateLocal(GitRepository repo)
        {
            var references = repo.References;
            foreach (string referenceName in references.EnumerateReferenceNames())
            {
                if (GitReference.ReferenceNameIsRemote(referenceName))
                {
                    var reference = references.Lookup(referenceName);

                    if (reference != null)
                    {
                        yield return (new GitBranch(reference), GitBranchType.Local);
                    }
                }
            }
        }

        static IEnumerable<(GitBranch, GitBranchType)> EnumerateRemote(GitRepository repo)
        {
            var references = repo.References;
            foreach (string referenceName in references.EnumerateReferenceNames())
            {
                if (GitReference.ReferenceNameIsBranch(referenceName))
                {
                    var reference = references.Lookup(referenceName);

                    if (reference != null)
                    {
                        yield return (new GitBranch(reference), GitBranchType.Local);
                    }
                }
            }
        }

        static IEnumerable<(GitBranch, GitBranchType)> EnumerateAll(GitRepository repo)
        {
            var references = repo.References;
            foreach (string referenceName in references.EnumerateReferenceNames())
            {
                GitBranchType branchType;

                if (GitReference.ReferenceNameIsBranch(referenceName))
                {
                    branchType = GitBranchType.Local;
                }
                else if (GitReference.ReferenceNameIsRemote(referenceName))
                {
                    branchType = GitBranchType.Remote;
                }
                else
                {
                    continue;
                }

                var reference = references.Lookup(referenceName);

                if (reference != null) // Just in case this got deleted between when it was enumerated and when it was looked up.
                {
                    yield return (new GitBranch(reference), branchType);
                }
            }
        }
    }

    internal GitReference? BranchLookup(string branchName, GitBranchType branchType)
    {
        switch (branchType)
        {
            case GitBranchType.Local:
            case GitBranchType.Remote:
                return this.GetBranchReference(branchName, branchType == GitBranchType.Remote);
            case GitBranchType.All:
                return this.GetBranchReference(branchName, false) ?? this.GetBranchReference(branchName, true);
            default:
                throw new ArgumentOutOfRangeException(nameof(branchType), branchType, null);
        }
    }

    internal string? BranchUpstreamName(string referenceName)
    {
        if (!GitReference.ReferenceNameIsBranch(referenceName))
        {
            GitReference.ThrowNotLocalBranch(referenceName);
        }

        var configSnap = this.Config.CreateSnapshot();
        var branchName = GitReference.GetBranchName(referenceName);

        string? remoteName = configSnap.GetString($"branch.{branchName}.remote");
        string? mergeName = configSnap.GetString($"branch.{branchName}.merge");

        if (string.IsNullOrEmpty(remoteName) || string.IsNullOrEmpty(mergeName))
        {
            return null; // Not Found
        }

        if (remoteName != ".")
        {
            var remote = this.RemoteLookup(remoteName);

            return remote?.MatchingRefSpec(mergeName)?.TryTransform(mergeName, out string? name) == true ? name : null;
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
            var fetchSpec = remote.MatchingDestinationRefSpec(referenceName);

            if (fetchSpec != null)
            {
                if (remoteName == null)
                {
                    remoteName = remote.Name;
                }
                else
                {
                    throw new GitReferenceException($"Reference '{referenceName}' is ambiguous!");
                }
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

        return this.Config.GetString($"branch.{nameSpan}.remote");
    }

    internal string? BranchUpstreamMerge(string referenceName)
    {
        if (!GitReference.ReferenceNameIsBranch(referenceName))
        {
            GitReference.ThrowNotLocalBranch(referenceName);
        }

        var nameSpan = GitReference.GetBranchName(referenceName);

        return this.Config.GetString($"branch.{nameSpan}.merge");
    }


    private GitReference? GetBranchReference(string branchName, bool isRemote)
    {
        string prefix = isRemote ? Constants.RefsRemotesDir : Constants.RefsHeadsDir;

        string referenceName = GitPath.PosixJoin(prefix, branchName);

        return this.References.Lookup(referenceName);
    }

    private GitReference CreateBranch(string branchName, GitCommit commit, ReadOnlySpan<char> from, bool force)
    {
        bool isUnmovableHead = false, isBare = this.IsBare;
        GitReference branchReference;

        if (!IsBranchNameValid(branchName))
        {
            throw new GitReferenceException($"The branch name '{branchName}' is not valid!");
        }

        if (force && !isBare && (branchReference = this.BranchLookup(branchName, GitBranchType.Local)) != null)
        {
            isUnmovableHead = new GitBranch(branchReference).IsHead;
        }

        if (isUnmovableHead && force)
        {
            throw new GitReferenceException(
                $"Cannot force update branch '{branchName}' as it is the current HEAD of the repository!");
        }

        string cannonicalBranchName = GitPath.PosixJoin(Constants.RefsHeadsDir, branchName);

        return this.References.Create(cannonicalBranchName, in commit.ObjectID, force, $"branch: Created from {from}");
    }

    private static bool IsBranchNameValid(string branchName)
    {
        return !branchName.StartsWith('-') && branchName != Constants.GitHeadFile;
    }

    internal bool BranchIsCheckedOut(GitReference reference)
    {
        Debug.Assert(reference.IsBranch);

        if (this.IsBare)
        {
            return false;
        }

        var head = this.References.Lookup(Constants.GitHeadFile);

        if (head == null) // Not found
        {
            return false;
        }

        if (head.ReferenceType != GitReferenceType.Symbolic)
        {
            return false;
        }

        return head.SymbolicTarget == reference.ReferenceName;
    }
}