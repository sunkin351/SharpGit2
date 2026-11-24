namespace SharpGit2.Managed;

/// <summary>
/// The base exception for all git exceptions
/// </summary>
public class GitException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="GitException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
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
    /// <summary>Initializes a new instance of the <see cref="GitOSException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitOSException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitOSException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitOSException(string message, Exception? innerException) : base(message, innerException)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitOSException"/> class with a specified error message and operating system error code.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="errorCode">The operating system error code, stored in <see cref="Exception.HResult"/>.</param>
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
    /// <summary>Initializes a new instance of the <see cref="GitFileSystemException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitFileSystemException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitFileSystemException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitFileSystemException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// An error related to git configuration files was detected
/// </summary>
public class GitConfigException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitConfigException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitConfigException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitConfigException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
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
    /// <summary>Initializes a new instance of the <see cref="GitConfigNotFoundException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitConfigNotFoundException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitConfigNotFoundException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public GitConfigNotFoundException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// An error related to git references was detected
/// </summary>
public class GitReferenceException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitReferenceException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitReferenceException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitReferenceException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public GitReferenceException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A reference (or the packed-refs file, a reflog or the reftable stack) is locked by another writer.
/// </summary>
public class GitReferenceLockedException : GitReferenceException
{
    /// <summary>Initializes a new instance of the <see cref="GitReferenceLockedException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitReferenceLockedException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitReferenceLockedException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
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
    /// <summary>Initializes a new instance of the <see cref="GitReferenceModifiedException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitReferenceModifiedException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitReferenceModifiedException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public GitReferenceModifiedException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// Thrown when an object being created already exists. See <see cref="GitRepository.RemoteCollection.Create(string, string, string?, Remote.GitRemoteCreateFlags)"/>
/// </summary>
public class GitExistsException : GitReferenceException
{
    /// <summary>Initializes a new instance of the <see cref="GitExistsException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitExistsException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitExistsException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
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
    /// <summary>Initializes a new instance of the <see cref="GitNonFastForwardException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitNonFastForwardException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitNonFastForwardException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public GitNonFastForwardException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// The operation needs a bare repository, or one with a working directory.
/// </summary>
public class GitBareRepositoryException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitBareRepositoryException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitBareRepositoryException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitBareRepositoryException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public GitBareRepositoryException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// An error related to the object database was detected
/// </summary>
public class GitObjectDatabaseException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitObjectDatabaseException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitObjectDatabaseException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitObjectDatabaseException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public GitObjectDatabaseException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// An error related to worktrees was detected
/// </summary>
public class GitWorktreeException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitWorktreeException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitWorktreeException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitWorktreeException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public GitWorktreeException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// An error related to the worktree index was detected
/// </summary>
public class GitIndexException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitIndexException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitIndexException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitIndexException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitIndexException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// The index file is locked by another writer.
/// </summary>
public class GitIndexLockedException : GitIndexException
{
    /// <summary>Initializes a new instance of the <see cref="GitIndexLockedException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitIndexLockedException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitIndexLockedException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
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
    /// <summary>Initializes a new instance of the <see cref="GitIndexDirtyException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitIndexDirtyException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitIndexDirtyException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitIndexDirtyException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A path is a directory where a file was expected.
/// </summary>
public class GitDirectoryException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitDirectoryException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitDirectoryException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitDirectoryException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitDirectoryException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// An object of the object database was found to have invalid data
/// </summary>
public class GitInvalidObjectException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitInvalidObjectException"/> class with a default message.</summary>
    public GitInvalidObjectException() : base("Git object data was found invalid while parsing.")
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitInvalidObjectException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitInvalidObjectException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitInvalidObjectException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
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
    /// <summary>Initializes a new instance of the <see cref="GitHashCollisionException"/> class with a default message.</summary>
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
    /// <summary>Initializes a new instance of the <see cref="GitIndexerException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitIndexerException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitIndexerException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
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
    /// <summary>Initializes a new instance of the <see cref="GitNetException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitNetException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitNetException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitNetException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A custom transport is already registered for the URL scheme.
/// </summary>
public class GitTransportExistsException : GitNetException
{
    /// <summary>Initializes a new instance of the <see cref="GitTransportExistsException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitTransportExistsException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitTransportExistsException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitTransportExistsException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// Authentication with a remote failed: the credentials were rejected, or no usable credentials were supplied.
/// </summary>
public class GitNetAuthException : GitNetException
{
    /// <summary>Initializes a new instance of the <see cref="GitNetAuthException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitNetAuthException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitNetAuthException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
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
    /// <summary>Initializes a new instance of the <see cref="GitNetCertificateException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitNetCertificateException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitNetCertificateException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitNetCertificateException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A remote of the given name was not found in this repository's configuration
/// </summary>
public class GitRemoteNotFoundException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitRemoteNotFoundException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitRemoteNotFoundException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitRemoteNotFoundException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitRemoteNotFoundException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// The repository already has a remote of the given name.
/// </summary>
public class GitRemoteExistsException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitRemoteExistsException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitRemoteExistsException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitRemoteExistsException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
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
    /// <summary>Initializes a new instance of the <see cref="GitReferenceNotFoundException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitReferenceNotFoundException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitReferenceNotFoundException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitReferenceNotFoundException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A tree could not be read, built or updated, for example because an entry is not a tree or a tree update has conflicting entries.
/// </summary>
public class GitTreeException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitTreeException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitTreeException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitTreeException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitTreeException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A reference name, or a name used to build one, is not a valid git reference name.
/// </summary>
public class GitInvalidReferenceNameException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitInvalidReferenceNameException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitInvalidReferenceNameException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitInvalidReferenceNameException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitInvalidReferenceNameException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A requested object does not exist in the object database.
/// </summary>
public class GitObjectNotFoundException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitObjectNotFoundException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitObjectNotFoundException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitObjectNotFoundException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitObjectNotFoundException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A pathspec can't be used as given, for example because it names an ignored file.
/// </summary>
public class GitInvalidPathspecException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitInvalidPathspecException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitInvalidPathspecException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitInvalidPathspecException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitInvalidPathspecException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A revision specification could not be parsed or could not be resolved to the requested kind of object.
/// </summary>
public class GitInvalidRevSpecException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitInvalidRevSpecException"/> class with a default message.</summary>
    public GitInvalidRevSpecException() : this("An invalid revspec was provided!")
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitInvalidRevSpecException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitInvalidRevSpecException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitInvalidRevSpecException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitInvalidRevSpecException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// The FETCH_HEAD file could not be parsed.
/// </summary>
public class GitFetchHeadException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitFetchHeadException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitFetchHeadException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitFetchHeadException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitFetchHeadException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A patch couldn't be parsed or printed.
/// </summary>
public class GitPatchException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitPatchException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitPatchException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitPatchException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitPatchException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// The text has no patch in it.
/// </summary>
public class GitPatchNotFoundException : GitPatchException
{
    /// <summary>Initializes a new instance of the <see cref="GitPatchNotFoundException"/> class with a default message.</summary>
    public GitPatchNotFoundException() : base("no patch found")
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitPatchNotFoundException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitPatchNotFoundException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitPatchNotFoundException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitPatchNotFoundException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A patch doesn't apply to its preimage.
/// </summary>
public class GitApplyFailedException : GitPatchException
{
    /// <summary>Initializes a new instance of the <see cref="GitApplyFailedException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitApplyFailedException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitApplyFailedException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitApplyFailedException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// Conflicts stopped a checkout (or an operation that checks out).
/// </summary>
public class GitCheckoutConflictException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitCheckoutConflictException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitCheckoutConflictException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitCheckoutConflictException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public GitCheckoutConflictException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// HEAD points to a branch that has no commits yet.
/// </summary>
public class GitUnbornBranchException : GitReferenceException
{
    /// <summary>Initializes a new instance of the <see cref="GitUnbornBranchException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitUnbornBranchException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitUnbornBranchException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public GitUnbornBranchException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// The operation can't be done in the middle of a merge (or with conflicts in the index).
/// </summary>
public class GitUnmergedException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitUnmergedException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitUnmergedException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitUnmergedException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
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
    /// <summary>Initializes a new instance of the <see cref="GitAppliedException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitAppliedException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitAppliedException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
    public GitAppliedException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// No repository was found at (or above) a path.
/// </summary>
public class GitRepositoryNotFoundException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitRepositoryNotFoundException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitRepositoryNotFoundException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitRepositoryNotFoundException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
    public GitRepositoryNotFoundException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A merge failed, or the merge state of the repository (MERGE_HEAD, ...) is invalid.
/// </summary>
public class GitMergeException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitMergeException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitMergeException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitMergeException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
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
    /// <summary>Initializes a new instance of the <see cref="GitMergeConflictException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitMergeConflictException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitMergeConflictException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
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
    /// <summary>Initializes a new instance of the <see cref="GitCherryPickException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitCherryPickException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitCherryPickException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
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
    /// <summary>Initializes a new instance of the <see cref="GitRevertException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitRevertException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitRevertException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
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
    /// <summary>Initializes a new instance of the <see cref="GitUnchangedException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitUnchangedException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitUnchangedException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
    public GitUnchangedException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// There are uncommitted changes (in the index) that an operation needs to be absent, like applying a stash.
/// </summary>
public class GitUncommittedException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitUncommittedException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitUncommittedException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitUncommittedException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
    public GitUncommittedException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A submodule operation failed.
/// </summary>
public class GitSubmoduleException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitSubmoduleException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitSubmoduleException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitSubmoduleException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
    public GitSubmoduleException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// There is no such submodule.
/// </summary>
public class GitSubmoduleNotFoundException : GitSubmoduleException
{
    /// <summary>Initializes a new instance of the <see cref="GitSubmoduleNotFoundException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitSubmoduleNotFoundException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitSubmoduleNotFoundException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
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
    /// <summary>Initializes a new instance of the <see cref="GitSubmoduleExistsException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitSubmoduleExistsException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitSubmoduleExistsException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
    public GitSubmoduleExistsException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A submodule name isn't valid (it would escape the repository's <c>modules</c> directory, for example).
/// </summary>
public class GitSubmoduleInvalidNameException : GitSubmoduleException
{
    /// <summary>Initializes a new instance of the <see cref="GitSubmoduleInvalidNameException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitSubmoduleInvalidNameException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitSubmoduleInvalidNameException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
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
    /// <summary>Initializes a new instance of the <see cref="GitSubmoduleInvalidConfigException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitSubmoduleInvalidConfigException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitSubmoduleInvalidConfigException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
    public GitSubmoduleInvalidConfigException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A notes operation failed.
/// </summary>
public class GitNoteException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitNoteException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitNoteException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitNoteException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
    public GitNoteException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// There is no such note: the object has no note, or the notes reference doesn't exist.
/// </summary>
public class GitNoteNotFoundException : GitNoteException
{
    /// <summary>Initializes a new instance of the <see cref="GitNoteNotFoundException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitNoteNotFoundException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitNoteNotFoundException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
    public GitNoteNotFoundException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// The object already has a note, and overwriting it wasn't allowed.
/// </summary>
public class GitNoteExistsException : GitNoteException
{
    /// <summary>Initializes a new instance of the <see cref="GitNoteExistsException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitNoteExistsException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitNoteExistsException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
    public GitNoteExistsException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A rebase operation failed.
/// </summary>
public class GitRebaseException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitRebaseException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitRebaseException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitRebaseException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
    public GitRebaseException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// There is no rebase in progress.
/// </summary>
public class GitRebaseNotFoundException : GitRebaseException
{
    /// <summary>Initializes a new instance of the <see cref="GitRebaseNotFoundException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitRebaseNotFoundException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitRebaseNotFoundException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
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
    /// <summary>Initializes a new instance of the <see cref="GitBranchExistsException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitBranchExistsException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitBranchExistsException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public GitBranchExistsException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// There is no branch of the given name.
/// </summary>
public class GitBranchNotFoundException : GitReferenceNotFoundException
{
    /// <summary>Initializes a new instance of the <see cref="GitBranchNotFoundException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitBranchNotFoundException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitBranchNotFoundException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitBranchNotFoundException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A reference with the tag's name already exists, and overwriting it wasn't allowed.
/// </summary>
public class GitTagExistsException : GitExistsException
{
    /// <summary>Initializes a new instance of the <see cref="GitTagExistsException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitTagExistsException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitTagExistsException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public GitTagExistsException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// There is no tag of the given name.
/// </summary>
public class GitTagNotFoundException : GitReferenceNotFoundException
{
    /// <summary>Initializes a new instance of the <see cref="GitTagNotFoundException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitTagNotFoundException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitTagNotFoundException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception, or <see langword="null"/> if none.</param>
    public GitTagNotFoundException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// A filter operation failed.
/// </summary>
public class GitFilterException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitFilterException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitFilterException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitFilterException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
    public GitFilterException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A filter of that name is already registered.
/// </summary>
public class GitFilterExistsException : GitFilterException
{
    /// <summary>Initializes a new instance of the <see cref="GitFilterExistsException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitFilterExistsException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitFilterExistsException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
    public GitFilterExistsException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// No filter of that name is registered.
/// </summary>
public class GitFilterNotFoundException : GitFilterException
{
    /// <summary>Initializes a new instance of the <see cref="GitFilterNotFoundException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitFilterNotFoundException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitFilterNotFoundException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
    public GitFilterNotFoundException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A describe failed.
/// </summary>
public class GitDescribeException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitDescribeException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitDescribeException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitDescribeException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
    public GitDescribeException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// No tag or reference can describe the commit.
/// </summary>
public class GitDescribeNotFoundException : GitDescribeException
{
    /// <summary>Initializes a new instance of the <see cref="GitDescribeNotFoundException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitDescribeNotFoundException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitDescribeNotFoundException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
    public GitDescribeNotFoundException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// A bundle file is malformed, or the repository lacks a commit it requires.
/// </summary>
public class GitBundleException : GitException
{
    /// <summary>Initializes a new instance of the <see cref="GitBundleException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitBundleException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitBundleException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="inner">The exception that is the cause of the current exception.</param>
    public GitBundleException(string message, Exception inner) : base(message, inner)
    {
    }
}
