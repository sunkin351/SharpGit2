namespace SharpGit2.Managed;

public class Git2Exception : Exception
{
    public Git2Exception(string message) : base(message)
    {
    }

    public Git2Exception(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

internal class GitInternalException(string message, Exception? innerException = null)
    : Git2Exception($"An internal error has occured within SharpGit2: {message}", innerException)
{
}

public class GitOSException : Git2Exception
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

public class GitFileSystemException : Git2Exception
{
    public GitFileSystemException(string message) : base(message)
    {
    }

    public GitFileSystemException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

public class GitConfigException : Git2Exception
{
    public GitConfigException(string message) : base(message)
    {
    }

    public GitConfigException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

public class GitReferenceException : Git2Exception
{
    public GitReferenceException(string message) : base(message)
    {
    }

    public GitReferenceException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

public class GitReferenceExistsException : GitReferenceException
{
    public GitReferenceExistsException(string message) : base(message)
    {
    }

    public GitReferenceExistsException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

public class GitObjectDatabaseException : Git2Exception
{
    public GitObjectDatabaseException(string message) : base(message)
    {
    }

    public GitObjectDatabaseException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

public class GitWorktreeException : Git2Exception
{
    public GitWorktreeException(string message) : base(message)
    {
    }

    public GitWorktreeException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

public class GitIndexException : Git2Exception
{
    public GitIndexException(string message) : base(message)
    {
    }

    public GitIndexException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

public class GitInvalidObjectException : Git2Exception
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
public class GitHashCollisionException : Git2Exception
{
    public GitHashCollisionException()
        : base("A hash collision was detected while writing an object to the Object Database!")
    {
    }
}

public class GitIndexerException : Git2Exception
{
    public GitIndexerException(string message) : base(message)
    {
    }

    public GitIndexerException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

public class GitNetException
    : Git2Exception
{
    public GitNetException(string message) : base(message)
    {
    }

    public GitNetException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}