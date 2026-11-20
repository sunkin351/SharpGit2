namespace SharpGit2.Managed;

/// <summary>
/// The base exception for all git exceptions
/// </summary>
public class GitException : Exception
{
    public GitException(string message) : base(message)
    {
    }

    public GitException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// An internal error was detected and was unrecoverable.
/// </summary>
/// <param name="message"></param>
/// <param name="innerException"></param>
internal class GitInternalException(string message, Exception? innerException = null)
    : GitException($"An internal error has occured within SharpGit2: {message}", innerException)
{
}

/// <summary>
/// An error related to interoperating with the host operating system was detected
/// </summary>
public class GitOSException : GitException
{
    public GitOSException(string message) : base(message)
    {
    }

    public GitOSException(string message, Exception? innerException) : base(message, innerException)
    {
    }

    public GitOSException(string message, uint errorCode) : base(message)
    {
        this.HResult = (int)errorCode;
    }
}

/// <summary>
/// An error related to operating on the file system was detected
/// </summary>
public class GitFileSystemException : GitException
{
    public GitFileSystemException(string message) : base(message)
    {
    }

    public GitFileSystemException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// An error related to git configuration files was detected
/// </summary>
public class GitConfigException : GitException
{
    public GitConfigException(string message) : base(message)
    {
    }

    public GitConfigException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A configuration file exists but can't be used (it isn't readable, or it's a directory). Repository config
/// loading skips such files.
/// </summary>
public class GitConfigNotFoundException : GitConfigException
{
    public GitConfigNotFoundException(string message) : base(message)
    {
    }

    public GitConfigNotFoundException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// An error related to git references was detected
/// </summary>
public class GitReferenceException : GitException
{
    public GitReferenceException(string message) : base(message)
    {
    }

    public GitReferenceException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A reference (or the packed-refs file, a reflog or the reftable stack) is locked by another writer.
/// </summary>
public class GitReferenceLockedException : GitReferenceException
{
    public GitReferenceLockedException(string message) : base(message)
    {
    }

    public GitReferenceLockedException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A reference doesn't have the value an update expected (it changed underneath), or the reftable stack changed
/// while compacting it.
/// </summary>
public class GitReferenceModifiedException : GitReferenceException
{
    public GitReferenceModifiedException(string message) : base(message)
    {
    }

    public GitReferenceModifiedException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// Thrown when an object being created already exists. See <see cref="GitRepository.RemoteCollection.Create(string, string, string?, Remote.GitRemoteCreateFlags)"/>
/// </summary>
public class GitExistsException : GitReferenceException
{
    public GitExistsException(string message) : base(message)
    {
    }

    public GitExistsException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A push would rewrite history on the remote: the reference there is not an ancestor of what is pushed, or holds
/// commits that are not present locally. Push with a forced refspec ("+src:dst") to overwrite it.
/// </summary>
public class GitNonFastForwardException : GitReferenceException
{
    public GitNonFastForwardException(string message) : base(message)
    {
    }

    public GitNonFastForwardException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// The operation needs a bare repository, or one with a working directory.
/// </summary>
public class GitBareRepositoryException : GitException
{
    public GitBareRepositoryException(string message) : base(message)
    {
    }

    public GitBareRepositoryException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// An error related to the object database was detected
/// </summary>
public class GitObjectDatabaseException : GitException
{
    public GitObjectDatabaseException(string message) : base(message)
    {
    }

    public GitObjectDatabaseException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// An error related to worktrees was detected
/// </summary>
public class GitWorktreeException : GitException
{
    public GitWorktreeException(string message) : base(message)
    {
    }

    public GitWorktreeException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// An error related to the worktree index was detected
/// </summary>
public class GitIndexException : GitException
{
    public GitIndexException(string message) : base(message)
    {
    }

    public GitIndexException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// The index file is locked by another writer.
/// </summary>
public class GitIndexLockedException : GitIndexException
{
    public GitIndexLockedException(string message) : base(message)
    {
    }

    public GitIndexLockedException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// The index has unsaved changes that an operation would overwrite, and
/// <see cref="GitOptions.UnsavedIndexSafety"/> is enabled.
/// </summary>
public class GitIndexDirtyException : GitIndexException
{
    public GitIndexDirtyException(string message) : base(message)
    {
    }

    public GitIndexDirtyException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A path is a directory where a file was expected.
/// </summary>
public class GitDirectoryException : GitException
{
    public GitDirectoryException(string message) : base(message)
    {
    }

    public GitDirectoryException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// An object of the object database was found to have invalid data
/// </summary>
public class GitInvalidObjectException : GitException
{
    public GitInvalidObjectException() : base("Git object data was found invalid while parsing.")
    {
    }

    public GitInvalidObjectException(string message) : base(message)
    {
    }

    public GitInvalidObjectException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// An exception thrown when a hash collision is detected while writing an object to the Object Database.
/// Useful for knowing when you'll need to upgrade your repository to use SHA256.
/// </summary>
public class GitHashCollisionException : GitException
{
    public GitHashCollisionException()
        : base("A hash collision was detected while writing an object to the Object Database!")
    {
    }
}

/// <summary>
/// An error related to the indexing of a pack file was detected
/// </summary>
public class GitIndexerException : GitException
{
    public GitIndexerException(string message) : base(message)
    {
    }

    public GitIndexerException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// An error related to git network operations was detected
/// </summary>
public class GitNetException
    : GitException
{
    public GitNetException(string message) : base(message)
    {
    }

    public GitNetException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A custom transport is already registered for the URL scheme.
/// </summary>
public class GitTransportExistsException : GitNetException
{
    public GitTransportExistsException(string message) : base(message)
    {
    }

    public GitTransportExistsException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

public class GitNetAuthException : GitNetException
{
    public GitNetAuthException(string message) : base(message)
    {
    }

    public GitNetAuthException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// The server's TLS certificate was not accepted, either because it is invalid or because the certificate check
/// callback rejected it.
/// </summary>
public class GitNetCertificateException : GitNetException
{
    public GitNetCertificateException(string message) : base(message)
    {
    }

    public GitNetCertificateException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A remote of the given name was not found in this repository's configuration
/// </summary>
public class GitRemoteNotFoundException : GitException
{
    public GitRemoteNotFoundException(string message) : base(message)
    {
    }

    public GitRemoteNotFoundException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// The repository already has a remote of the given name.
/// </summary>
public class GitRemoteExistsException : GitException
{
    public GitRemoteExistsException(string message) : base(message)
    {
    }

    public GitRemoteExistsException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A reference of the given name was not found in this repository's reference database
/// </summary>
public class GitReferenceNotFoundException
    : GitException
{
    public GitReferenceNotFoundException(string message) : base(message)
    {
    }

    public GitReferenceNotFoundException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

public class GitTreeException : GitException
{
    public GitTreeException(string message) : base(message)
    {
    }

    public GitTreeException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

public class GitInvalidReferenceNameException : GitException
{
    public GitInvalidReferenceNameException(string message) : base(message)
    {
    }

    public GitInvalidReferenceNameException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

public class GitObjectNotFoundException : GitException
{
    public GitObjectNotFoundException(string message) : base(message)
    {
    }

    public GitObjectNotFoundException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A pathspec can't be used as given, for example because it names an ignored file.
/// </summary>
public class GitInvalidPathspecException : GitException
{
    public GitInvalidPathspecException(string message) : base(message)
    {
    }

    public GitInvalidPathspecException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

public class GitInvalidRevSpecException : GitException
{
    public GitInvalidRevSpecException() : this("An invalid revspec was provided!")
    {
    }

    public GitInvalidRevSpecException(string message) : base(message)
    {
    }

    public GitInvalidRevSpecException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}
/// <summary>
/// The FETCH_HEAD file could not be parsed.
/// </summary>
public class GitFetchHeadException : GitException
{
    public GitFetchHeadException(string message) : base(message)
    {
    }

    public GitFetchHeadException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A patch couldn't be parsed or printed.
/// </summary>
public class GitPatchException : GitException
{
    public GitPatchException(string message) : base(message)
    {
    }

    public GitPatchException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// The text has no patch in it.
/// </summary>
public class GitPatchNotFoundException : GitPatchException
{
    public GitPatchNotFoundException() : base("no patch found")
    {
    }

    public GitPatchNotFoundException(string message) : base(message)
    {
    }

    public GitPatchNotFoundException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A patch doesn't apply to its preimage.
/// </summary>
public class GitApplyFailedException : GitPatchException
{
    public GitApplyFailedException(string message) : base(message)
    {
    }

    public GitApplyFailedException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// Conflicts stopped a checkout (or an operation that checks out).
/// </summary>
public class GitCheckoutConflictException : GitException
{
    public GitCheckoutConflictException(string message) : base(message)
    {
    }

    public GitCheckoutConflictException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// HEAD points to a branch that has no commits yet.
/// </summary>
public class GitUnbornBranchException : GitReferenceException
{
    public GitUnbornBranchException(string message) : base(message)
    {
    }

    public GitUnbornBranchException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// The operation can't be done in the middle of a merge (or with conflicts in the index).
/// </summary>
public class GitUnmergedException : GitException
{
    public GitUnmergedException(string message) : base(message)
    {
    }

    public GitUnmergedException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// The change has already been applied, so applying it again would change nothing (like a rebased commit whose
/// changes are already upstream).
/// </summary>
public class GitAppliedException : GitException
{
    public GitAppliedException(string message) : base(message)
    {
    }

    public GitAppliedException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// No repository was found at (or above) a path.
/// </summary>
public class GitRepositoryNotFoundException : GitException
{
    public GitRepositoryNotFoundException(string message) : base(message)
    {
    }

    public GitRepositoryNotFoundException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A merge failed, or the merge state of the repository (MERGE_HEAD, ...) is invalid.
/// </summary>
public class GitMergeException : GitException
{
    public GitMergeException(string message) : base(message)
    {
    }

    public GitMergeException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A merge has conflicts, and the operation asked to stop on them
/// (like <see cref="Merge.GitMergeFlags.FailOnConflict"/>).
/// </summary>
public class GitMergeConflictException : GitMergeException
{
    public GitMergeConflictException(string message) : base(message)
    {
    }

    public GitMergeConflictException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A cherry-pick can't be done as asked, like a mainline given for a commit that isn't a merge (or none given for a
/// merge commit).
/// </summary>
public class GitCherryPickException : GitException
{
    public GitCherryPickException(string message) : base(message)
    {
    }

    public GitCherryPickException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A revert can't be done as asked, like a mainline given for a commit that isn't a merge (or none given for a merge
/// commit).
/// </summary>
public class GitRevertException : GitException
{
    public GitRevertException(string message) : base(message)
    {
    }

    public GitRevertException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// There is nothing to do: nothing to commit (the new commit would have the same tree as HEAD)
/// or nothing to stash.
/// </summary>
public class GitUnchangedException : GitException
{
    public GitUnchangedException(string message) : base(message)
    {
    }

    public GitUnchangedException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// There are uncommitted changes (in the index) that an operation needs to be absent, like applying a stash.
/// </summary>
public class GitUncommittedException : GitException
{
    public GitUncommittedException(string message) : base(message)
    {
    }

    public GitUncommittedException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A submodule operation failed.
/// </summary>
public class GitSubmoduleException : GitException
{
    public GitSubmoduleException(string message) : base(message)
    {
    }

    public GitSubmoduleException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// There is no such submodule.
/// </summary>
public class GitSubmoduleNotFoundException : GitSubmoduleException
{
    public GitSubmoduleNotFoundException(string message) : base(message)
    {
    }

    public GitSubmoduleNotFoundException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// The submodule (or something in its place) already exists, like a repository in the working directory that wasn't
/// added as a submodule.
/// </summary>
public class GitSubmoduleExistsException : GitSubmoduleException
{
    public GitSubmoduleExistsException(string message) : base(message)
    {
    }

    public GitSubmoduleExistsException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A submodule name isn't valid (it would escape the repository's <c>modules</c> directory, for example).
/// </summary>
public class GitSubmoduleInvalidNameException : GitSubmoduleException
{
    public GitSubmoduleInvalidNameException(string message) : base(message)
    {
    }

    public GitSubmoduleInvalidNameException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// The configuration of a submodule (in <c>.gitmodules</c>) has an invalid value, like a path outside of the working
/// directory.
/// </summary>
public class GitSubmoduleInvalidConfigException : GitSubmoduleException
{
    public GitSubmoduleInvalidConfigException(string message) : base(message)
    {
    }

    public GitSubmoduleInvalidConfigException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A notes operation failed.
/// </summary>
public class GitNoteException : GitException
{
    public GitNoteException(string message) : base(message)
    {
    }

    public GitNoteException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// There is no such note: the object has no note, or the notes reference doesn't exist.
/// </summary>
public class GitNoteNotFoundException : GitNoteException
{
    public GitNoteNotFoundException(string message) : base(message)
    {
    }

    public GitNoteNotFoundException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// The object already has a note, and overwriting it wasn't allowed.
/// </summary>
public class GitNoteExistsException : GitNoteException
{
    public GitNoteExistsException(string message) : base(message)
    {
    }

    public GitNoteExistsException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A rebase operation failed.
/// </summary>
public class GitRebaseException : GitException
{
    public GitRebaseException(string message) : base(message)
    {
    }

    public GitRebaseException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// There is no rebase in progress.
/// </summary>
public class GitRebaseNotFoundException : GitRebaseException
{
    public GitRebaseNotFoundException(string message) : base(message)
    {
    }

    public GitRebaseNotFoundException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A branch of the given name already exists, and overwriting it wasn't allowed. It derives from
/// <see cref="GitExistsException"/>, which the reference database throws underneath (kept as the inner exception).
/// </summary>
public class GitBranchExistsException : GitExistsException
{
    public GitBranchExistsException(string message) : base(message)
    {
    }

    public GitBranchExistsException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// There is no branch of the given name.
/// </summary>
public class GitBranchNotFoundException : GitReferenceNotFoundException
{
    public GitBranchNotFoundException(string message) : base(message)
    {
    }

    public GitBranchNotFoundException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A reference with the tag's name already exists, and overwriting it wasn't allowed.
/// </summary>
public class GitTagExistsException : GitExistsException
{
    public GitTagExistsException(string message) : base(message)
    {
    }

    public GitTagExistsException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// There is no tag of the given name.
/// </summary>
public class GitTagNotFoundException : GitReferenceNotFoundException
{
    public GitTagNotFoundException(string message) : base(message)
    {
    }

    public GitTagNotFoundException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A filter operation failed.
/// </summary>
public class GitFilterException : GitException
{
    public GitFilterException(string message) : base(message)
    {
    }

    public GitFilterException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A filter of that name is already registered.
/// </summary>
public class GitFilterExistsException : GitFilterException
{
    public GitFilterExistsException(string message) : base(message)
    {
    }

    public GitFilterExistsException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// No filter of that name is registered.
/// </summary>
public class GitFilterNotFoundException : GitFilterException
{
    public GitFilterNotFoundException(string message) : base(message)
    {
    }

    public GitFilterNotFoundException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A describe failed.
/// </summary>
public class GitDescribeException : GitException
{
    public GitDescribeException(string message) : base(message)
    {
    }

    public GitDescribeException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// No tag or reference can describe the commit.
/// </summary>
public class GitDescribeNotFoundException : GitDescribeException
{
    public GitDescribeNotFoundException(string message) : base(message)
    {
    }

    public GitDescribeNotFoundException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A bundle file is malformed, or the repository lacks a commit it requires.
/// </summary>
public class GitBundleException : GitException
{
    public GitBundleException(string message) : base(message)
    {
    }

    public GitBundleException(string message, Exception inner) : base(message, inner)
    {
    }
}
