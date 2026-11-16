using SharpGit2.Managed.Config;
using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed;

// Default signatures, from the configuration and the environment.
public partial class GitRepository
{
    private const string AuthorNameVariable = "GIT_AUTHOR_NAME";
    private const string AuthorEmailVariable = "GIT_AUTHOR_EMAIL";
    private const string AuthorDateVariable = "GIT_AUTHOR_DATE";
    private const string CommitterNameVariable = "GIT_COMMITTER_NAME";
    private const string CommitterEmailVariable = "GIT_COMMITTER_EMAIL";
    private const string CommitterDateVariable = "GIT_COMMITTER_DATE";

    /// <summary>
    /// Creates a signature from <c>user.name</c> and <c>user.email</c> with the current time.
    /// </summary>
    /// <remarks>
    /// This only reads the configuration; use <see cref="GetDefaultSignaturesFromEnvironment"/> to also
    /// honor the <c>GIT_AUTHOR_*</c>/<c>GIT_COMMITTER_*</c> environment variables.
    /// </remarks>
    /// <exception cref="GitConfigNotFoundException"><c>user.name</c> or <c>user.email</c> is not set.</exception>
    /// <exception cref="GitConfigException"><c>user.name</c> or <c>user.email</c> is not a valid signature part.</exception>
    public GitSignature GetDefaultSignature()
    {
        if (!this.TryGetDefaultSignature(out var signature))
        {
            throw new GitConfigNotFoundException("Cannot create a default signature: 'user.name' and 'user.email' must both be set.");
        }

        return signature;
    }

    /// <summary>
    /// Like <see cref="GetDefaultSignature"/>, but returns <see langword="false"/> instead of throwing when
    /// <c>user.name</c> or <c>user.email</c> is not set.
    /// </summary>
    /// <exception cref="GitConfigException"><c>user.name</c> or <c>user.email</c> is not a valid signature part.</exception>
    public bool TryGetDefaultSignature(out GitSignature signature)
    {
        using var config = this.GetConfigSnapshot();

        if (config?.GetString("user.name") is not { } name || config.GetString("user.email") is not { } email)
        {
            signature = default;
            return false;
        }

        signature = CreateDefaultSignature(name, "user.name", email, "user.email", GitSignature.CurrentTime());
        return true;
    }

    /// <summary>
    /// Creates the default author signature, as <see cref="GetDefaultSignaturesFromEnvironment"/> does for the author.
    /// </summary>
    /// <remarks>
    /// The name is <c>GIT_AUTHOR_NAME</c>, else <c>user.name</c>. The email is <c>GIT_AUTHOR_EMAIL</c>, else
    /// <c>user.email</c>, else <c>EMAIL</c>. The time is <c>GIT_AUTHOR_DATE</c>, else the current time.
    /// </remarks>
    /// <inheritdoc cref="GetDefaultSignaturesFromEnvironment" path="/exception"/>
    public GitSignature GetDefaultAuthorFromEnvironment()
    {
        using var config = this.GetConfigSnapshot();

        return SignatureFromEnvironment(config, AuthorNameVariable, AuthorEmailVariable, AuthorDateVariable, GitSignature.CurrentTime());
    }

    /// <summary>
    /// Creates the default committer signature, as <see cref="GetDefaultSignaturesFromEnvironment"/> does for the committer.
    /// </summary>
    /// <remarks>
    /// The name is <c>GIT_COMMITTER_NAME</c>, else <c>user.name</c>. The email is <c>GIT_COMMITTER_EMAIL</c>, else
    /// <c>user.email</c>, else <c>EMAIL</c>. The time is <c>GIT_COMMITTER_DATE</c>, else the current time.
    /// </remarks>
    /// <inheritdoc cref="GetDefaultSignaturesFromEnvironment" path="/exception"/>
    public GitSignature GetDefaultCommitterFromEnvironment()
    {
        using var config = this.GetConfigSnapshot();

        return SignatureFromEnvironment(config, CommitterNameVariable, CommitterEmailVariable, CommitterDateVariable, GitSignature.CurrentTime());
    }

    /// <summary>
    /// Creates the default author and committer signatures from the environment and configuration; see
    /// <see cref="GetDefaultAuthorFromEnvironment"/> and <see cref="GetDefaultCommitterFromEnvironment"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// When neither <c>GIT_AUTHOR_DATE</c> nor <c>GIT_COMMITTER_DATE</c> is set, both signatures have the same time.
    /// </para>
    /// <para>
    /// The date variables must hold an absolute date.
    /// </para>
    /// </remarks>
    /// <exception cref="GitConfigNotFoundException">
    /// A name or email is neither in the environment nor in the configuration.
    /// </exception>
    /// <exception cref="GitConfigException">A configured name or email is not a valid signature part.</exception>
    /// <exception cref="GitException">
    /// A name or email environment variable is not a valid signature part, or a date environment variable can not be
    /// parsed or is before the Unix epoch.
    /// </exception>
    public (GitSignature Author, GitSignature Committer) GetDefaultSignaturesFromEnvironment()
    {
        using var config = this.GetConfigSnapshot();

        var now = GitSignature.CurrentTime();

        return (
            SignatureFromEnvironment(config, AuthorNameVariable, AuthorEmailVariable, AuthorDateVariable, now),
            SignatureFromEnvironment(config, CommitterNameVariable, CommitterEmailVariable, CommitterDateVariable, now));
    }

    /// <summary>
    /// Creates a signature from the environment variables of the given names, falling back to the configuration and
    /// to the default time.
    /// </summary>
    private static GitSignature SignatureFromEnvironment(
        GitConfig? config,
        string nameVariable,
        string emailVariable,
        string dateVariable,
        DateTimeOffset defaultTime)
    {
        // An empty variable counts as set on Unix, but as unset on Windows (Environment.GetEnvironmentVariable).
        string nameSource = nameVariable;
        string? name = Environment.GetEnvironmentVariable(nameVariable);

        if (name == null)
        {
            nameSource = "user.name";
            name = config?.GetString("user.name")
                ?? throw new GitConfigNotFoundException(
                    $"Cannot create a default signature: neither '{nameVariable}' nor 'user.name' is set.");
        }

        string emailSource = emailVariable;
        string? email = Environment.GetEnvironmentVariable(emailVariable);

        if (email == null)
        {
            emailSource = "user.email";
            email = config?.GetString("user.email");

            if (email == null)
            {
                emailSource = "EMAIL";
                email = Environment.GetEnvironmentVariable("EMAIL")
                    ?? throw new GitConfigNotFoundException(
                        $"Cannot create a default signature: none of '{emailVariable}', 'user.email' and 'EMAIL' is set.");
            }
        }

        var when = defaultTime;

        if (Environment.GetEnvironmentVariable(dateVariable) is { } date)
        {
            when = ParseSignatureDate(date, dateVariable);
        }

        return CreateDefaultSignature(name, nameSource, email, emailSource, when);
    }

    private static DateTimeOffset ParseSignatureDate(string date, string variable)
    {
        if (!GitDate.TryParseAbsolute(date, out long timestamp, out int offset))
        {
            throw new GitException($"Invalid date format in '{variable}': '{date}'.");
        }

        if (timestamp < 0)
        {
            throw new GitException($"The date in '{variable}' is before the Unix epoch: '{date}'.");
        }

        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(timestamp).ToOffset(TimeSpan.FromMinutes(offset));
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new GitException($"The date in '{variable}' is out of range: '{date}'.", ex);
        }
    }

    /// <summary>
    /// Creates a signature from configuration/environment values, reporting which source held an invalid value.
    /// </summary>
    private static GitSignature CreateDefaultSignature(string name, string nameSource, string email, string emailSource, DateTimeOffset when)
    {
        if (!GitSignature.IsValidPart(name))
        {
            throw InvalidPart(nameSource, name);
        }

        if (!GitSignature.IsValidPart(email))
        {
            throw InvalidPart(emailSource, email);
        }

        return new GitSignature(name, email, when);

        static GitException InvalidPart(string source, string value)
        {
            string message = $"Cannot create a default signature: '{source}' ('{value}') is empty or contains '<', '>', newlines or NUL characters.";

            return source.Contains('.') ? new GitConfigException(message) : new GitException(message);
        }
    }

    /// <summary>
    /// The signature for reflog entries: the identity from <see cref="SetIdentity"/>, else the default signature, else
    /// <c>unknown &lt;unknown&gt;</c>. Any failure of a source (not only a missing value) falls through to the next one.
    /// </summary>
    internal GitSignature GetLogSignature()
    {
        if (this is { IdentityName: { } name, IdentityEmail: { } email }
            && GitSignature.IsValidPart(name) && GitSignature.IsValidPart(email))
        {
            return GitSignature.Now(name, email);
        }

        try
        {
            if (this.TryGetDefaultSignature(out var signature))
            {
                return signature;
            }
        }
        catch (GitConfigException)
        {
        }

        return GitSignature.Now("unknown", "unknown");
    }
}
