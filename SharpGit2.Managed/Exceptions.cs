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
