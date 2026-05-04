using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using JetBrains.Annotations;
using SharpGit2.Managed.Config;
using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed;

[Flags]
public enum GitBranchType
{
    Local = 1,
    Remote = 2,
    All = Local | Remote
}

[PublicAPI]
public readonly struct GitBranch
{
    private readonly GitReference? _reference;
    
    internal GitBranch(GitReference? reference)
    {
        _reference = reference;
    }
    
    [MemberNotNullWhen(false, nameof(_reference))]
    public bool IsDefault => _reference == null;
    
    // The following methods and properties forward to internal methods to allow
    // inlining of these public methods and properties to allow for complete elimination
    // of the parent struct type in Tier 1 JIT optimized user code via "struct field promotion".

    public string Name
    {
        get
        {
            this.ThrowIfDefault();
            
            return _reference.BranchGetName();
        }
    }

    public ReadOnlySpan<char> NameSpan
    {
        get
        {
            this.ThrowIfDefault();

            return _reference.BranchGetNameSpan();
        }
    }

    public bool IsHead
    {
        get
        {
            this.ThrowIfDefault();

            return _reference.BranchIsHead();
        }
    }

    public bool IsCheckedOut
    {
        get
        {
            this.ThrowIfDefault();

            return _reference.BranchIsCheckedOut();
        }
    }
    
    public bool TryGetUpstream(out GitBranch upstreamBranch)
    {
        this.ThrowIfDefault();

        if (_reference.BranchTryGetUpstream(out GitReference? upstream))
        {
            upstreamBranch = new GitBranch(upstream);
            return true;
        }
        
        upstreamBranch = default;
        return false;
    }

    public void SetUpstream(string? branchName)
    {
        this.ThrowIfDefault();
        
        _reference.BranchSetUpstream(branchName);
    }

    public GitBranch Move(string newName, bool force)
    {
        this.ThrowIfDefault();

        return new GitBranch(_reference.BranchMove(newName, force));
    }

    public void Delete()
    {
        this.ThrowIfDefault();

        _reference.BranchDelete();
    }
    
    public static implicit operator GitReference?(GitBranch branch)
    {
        return branch._reference;
    }

    public static explicit operator GitBranch(GitReference? reference)
    {
        if (reference != null && !(reference.IsBranch || reference.IsRemote))
        {
            ThrowInvalidCast();
        }

        return new GitBranch(reference);

        static void ThrowInvalidCast()
        {
            throw new InvalidCastException("Given git reference is not a local or remote branch!");
        }
    }
    
    public static bool IsValidBranchName(string branchName) => GitReference.BranchNameIsValid(branchName);

    [MemberNotNull(nameof(_reference))]
    private void ThrowIfDefault()
    {
        if (this.IsDefault)
        {
            ThrowDefault();
        }
    }

    private static void ThrowDefault() =>
        throw new InvalidOperationException("Tried to operate on a default GitBranch object.");
}