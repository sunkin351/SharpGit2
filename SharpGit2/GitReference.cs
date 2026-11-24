using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using JetBrains.Annotations;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ReferenceDB;

namespace SharpGit2.Managed;

/// <summary>The kind of a reference.</summary>
public enum GitReferenceType
{
    /// <summary>Not a valid reference.</summary>
    Invalid,
    /// <summary>A reference that points to an object id.</summary>
    Direct,
    /// <summary>A reference that points to another reference by name, like HEAD pointing to a branch.</summary>
    Symbolic
}

/// <summary>Options for <see cref="GitReference.NormalizeReferenceName(string, GitReferenceFormat)"/>.</summary>
[Flags, PublicAPI]
public enum GitReferenceFormat
{
    /// <summary>A full reference name with at least two components, such as <c>refs/heads/main</c>.</summary>
    Normal = 0,
    /// <summary>Also accept names with a single component in capitals and underscores, such as <c>HEAD</c> or <c>MERGE_HEAD</c>.</summary>
    AllowOneLevel = 1,
    /// <summary>Accept a single <c>*</c> as a full component, or within a component, as in refspec patterns (<c>refs/heads/*</c>).</summary>
    RefSpecPattern = 1 << 1,
    /// <summary>
    /// Accept the shorthand names of refspecs: with <see cref="AllowOneLevel"/>, a single component doesn't have to be
    /// in capitals (so <c>main</c> is valid), and the first of several components may be.
    /// </summary>
    RefSpecShorthand = 1 << 2
}

/// <summary>
/// A reference: a name pointing to an object (direct) or to another reference (symbolic).
/// </summary>
/// <remarks>
/// A reference object is a snapshot of the reference when it was read; changing the reference returns a new object.
/// References under <c>refs/heads/</c> are <see cref="GitLocalBranch"/> objects and references under
/// <c>refs/remotes/</c> are <see cref="GitRemoteBranch"/> objects.
/// </remarks>
[PublicAPI]
public partial class GitReference : IComparable<GitReference>
{
    internal const GitReferenceFormat PrecomposeUnicodeFlag = (GitReferenceFormat)(1 << 16);
    internal const GitReferenceFormat ValidationDisableFlag = (GitReferenceFormat)(1 << 15);

    /// <summary>The repository the reference belongs to.</summary>
    /// <exception cref="InvalidOperationException">The reference is a snapshot not associated with a repository.</exception>
    public GitRepository Repository => this.ThrowIfDatabaseIsNull().Repository;

    internal GitReferenceDatabase? Database { get; set; }
    /// <summary>The full name of the reference, such as <c>refs/heads/main</c>.</summary>
    public string ReferenceName { get; }

    /// <summary>Whether the reference is direct or symbolic.</summary>
    public GitReferenceType ReferenceType { get; }

    /// <summary>The name of the reference a symbolic reference points to; <see langword="null"/> for a direct reference.</summary>
    public string? SymbolicTarget { get; }

    private readonly GitObjectID directTarget;
    internal readonly GitObjectID peel;

    /// <summary>The id a direct reference points to; zeros for a symbolic reference.</summary>
    public ref readonly GitObjectID DirectTarget => ref this.directTarget;

    /// <summary>Whether the reference is a local branch (under <c>refs/heads/</c>).</summary>
    public bool IsBranch => ReferenceNameIsBranch(this.ReferenceName);

    /// <summary>Whether the reference is a remote-tracking branch (under <c>refs/remotes/</c>).</summary>
    public bool IsRemote => ReferenceNameIsRemote(this.ReferenceName);

    /// <summary>Whether the reference is a tag (under <c>refs/tags/</c>).</summary>
    public bool IsTag => ReferenceNameIsTag(this.ReferenceName);

    /// <summary>Whether the reference is a notes reference (under <c>refs/notes/</c>).</summary>
    public bool IsNote => ReferenceNameIsNote(this.ReferenceName);

    /// <summary>Whether the reference is HEAD pointing to a branch that doesn't exist yet.</summary>
    public bool IsUnbornHead => this.ReferenceType != GitReferenceType.Direct
                                && this.ReferenceName == Constants.GitHeadFile
                                && this.Repository.References.LookupResolved(this.SymbolicTarget!) == null;

    private protected GitReference(
        string referenceName,
        GitObjectID target,
        GitObjectID? peel,
        GitReferenceDatabase? database = null)
    {
        Debug.Assert(!string.IsNullOrWhiteSpace(referenceName));

        this.ReferenceName = referenceName;
        this.ReferenceType = GitReferenceType.Direct;
        this.directTarget = target;
        this.peel = peel.GetValueOrDefault();
        this.Database = database;
    }

    private protected GitReference(string referenceName, string symbolicTarget, GitReferenceDatabase? database = null)
    {
        Debug.Assert(!string.IsNullOrWhiteSpace(referenceName));
        Debug.Assert(!string.IsNullOrWhiteSpace(symbolicTarget));

        this.ReferenceName = referenceName;
        this.ReferenceType = GitReferenceType.Symbolic;
        this.SymbolicTarget = symbolicTarget;
        this.Database = database;
    }

    /// <summary>
    /// Creates a direct reference object of the right kind for its name: a <see cref="GitLocalBranch"/> under
    /// <c>refs/heads/</c>, a <see cref="GitRemoteBranch"/> under <c>refs/remotes/</c>, a plain reference otherwise.
    /// Every reference object must be created through here so that its type always matches its name.
    /// </summary>
    internal static GitReference Create(
        string referenceName,
        GitObjectID target,
        GitObjectID? peel,
        GitReferenceDatabase? database = null)
    {
        if (ReferenceNameIsBranch(referenceName))
        {
            return new GitLocalBranch(referenceName, target, peel, database);
        }

        if (ReferenceNameIsRemote(referenceName))
        {
            return new GitRemoteBranch(referenceName, target, peel, database);
        }

        return new GitReference(referenceName, target, peel, database);
    }

    /// <summary>
    /// Creates a symbolic reference object of the right kind for its name. See
    /// <see cref="Create(string, GitObjectID, GitObjectID?, GitReferenceDatabase?)"/>.
    /// </summary>
    internal static GitReference Create(string referenceName, string symbolicTarget, GitReferenceDatabase? database = null)
    {
        if (ReferenceNameIsBranch(referenceName))
        {
            return new GitLocalBranch(referenceName, symbolicTarget, database);
        }

        if (ReferenceNameIsRemote(referenceName))
        {
            return new GitRemoteBranch(referenceName, symbolicTarget, database);
        }

        return new GitReference(referenceName, symbolicTarget, database);
    }

    /// <summary>
    /// Compares references by name, then symbolic before direct, then by target.
    /// </summary>
    /// <param name="other">The reference to compare with.</param>
    /// <returns>A negative number, zero or a positive number as this reference sorts before, with or after <paramref name="other"/>.</returns>
    public int CompareTo(GitReference? other)
    {
        ArgumentNullException.ThrowIfNull(other);

        int cmp = this.ReferenceName.CompareTo(other.ReferenceName, StringComparison.InvariantCulture);

        if (cmp != 0)
        {
            return cmp;
        }

        var type1 = this.ReferenceType;
        var type2 = other.ReferenceType;

        Debug.Assert(
            type1 is GitReferenceType.Symbolic or GitReferenceType.Direct
            && type2 is GitReferenceType.Symbolic or GitReferenceType.Direct);

        if (type1 != type2)
        {
            return type1 == GitReferenceType.Symbolic ? -1 : 1;
        }

        return type1 == GitReferenceType.Symbolic
            ? this.SymbolicTarget.CompareTo(other.SymbolicTarget, StringComparison.InvariantCulture)
            : GitObjectID.CompareTo(in this.DirectTarget, in other.DirectTarget);
    }

    internal GitReference WithReferenceName(string referenceName)
    {
        return this.ReferenceType switch
        {
            GitReferenceType.Direct => Create(referenceName, this.directTarget, this.peel, this.Database),
            GitReferenceType.Symbolic => Create(referenceName, this.SymbolicTarget!, this.Database),
            _ => throw new InvalidOperationException("Invalid reference type!")
        };
    }

    /// <summary>
    /// Deletes the reference, provided it still points where this object says.
    /// </summary>
    /// <exception cref="InvalidOperationException">The reference is HEAD.</exception>
    /// <exception cref="GitReferenceModifiedException">The reference was changed since this object was read.</exception>
    public void Delete()
    {
        if (this.ReferenceName == "HEAD")
        {
            throw new InvalidOperationException("Cannot delete HEAD!");
        }

        var database = this.Database
            ?? throw new InvalidOperationException("Reference was not initialized properly! (Not associated with a reference database)");

        if (this.ReferenceType == GitReferenceType.Direct)
        {
            database.Delete(this.ReferenceName, in this.DirectTarget);
        }
        else
        {
            Debug.Assert(this.ReferenceType == GitReferenceType.Symbolic);
            database.Delete(this.ReferenceName, this.SymbolicTarget!);
        }
    }

    /// <summary>
    /// Points this direct reference to another object, provided the reference still points where this object says.
    /// </summary>
    /// <param name="target">The new target.</param>
    /// <param name="logMessage">The reflog message, or <see langword="null"/> for none.</param>
    /// <returns>The updated reference.</returns>
    /// <exception cref="InvalidOperationException">The reference is symbolic.</exception>
    /// <exception cref="GitReferenceModifiedException">The reference was changed since this object was read.</exception>
    public GitReference SetTarget(in GitObjectID target, string? logMessage = null)
    {
        if (this.ReferenceType != GitReferenceType.Direct)
        {
            throw new InvalidOperationException("Cannot set OID on a symbolic reference!");
        }

        var database = this.Database ??
                       throw new InvalidOperationException(
                           "Reference was not initialized properly! (Not associated with a reference database)");

        return database.Repository.References.CreateMatching(
            this.ReferenceName,
            in target,
            true,
            in this.directTarget,
            logMessage);
    }

    /// <summary>
    /// Points this symbolic reference to another reference, provided it still points where this object says.
    /// </summary>
    /// <param name="symbolicTarget">The full name of the new target reference.</param>
    /// <param name="logMessage">The reflog message, or <see langword="null"/> for none.</param>
    /// <returns>The updated reference.</returns>
    /// <exception cref="InvalidOperationException">The reference is direct.</exception>
    /// <exception cref="GitReferenceModifiedException">The reference was changed since this object was read.</exception>
    public GitReference SetTarget(string symbolicTarget, string? logMessage = null)
    {
        if (this.ReferenceType != GitReferenceType.Symbolic)
        {
            throw new InvalidOperationException("Cannot set symbolic target on a direct reference!");
        }

        var database = this.Database ??
                       throw new InvalidOperationException(
                           "Reference was not initialized properly! (Not associated with a reference database)");

        return database.Repository.References.CreateMatching(
            this.ReferenceName,
            symbolicTarget,
            true,
            this.SymbolicTarget!,
            logMessage);
    }

    /// <summary>
    /// Renames the reference, with its reflog. The HEAD of every worktree pointing to it is updated.
    /// </summary>
    /// <param name="newName">The new full name.</param>
    /// <param name="force">Whether to overwrite an existing reference named <paramref name="newName"/>.</param>
    /// <param name="logMessage">The reflog message, or <see langword="null"/> for none.</param>
    /// <returns>The renamed reference.</returns>
    /// <exception cref="GitInvalidReferenceNameException"><paramref name="newName"/> is not a valid name.</exception>
    /// <exception cref="GitExistsException">
    /// A reference named <paramref name="newName"/> exists and <paramref name="force"/> is <see langword="false"/>.
    /// </exception>
    public GitReference Rename(string newName, bool force, string? logMessage = null)
    {
        var database = this.ThrowIfDatabaseIsNull();

        var repo = database.Repository;

        var signature = repo.GetLogSignature();

        newName = ReferenceNormalizeForRepo(repo, newName, true);

        string oldName = this.ReferenceName;
        var newRef = database.Rename(oldName, newName, force, signature, logMessage);

        foreach (var worktree in repo.EnumerateWorktreesInternal())
        {
            var head = worktree.References.Lookup(Constants.GitHeadFile);

            if (head?.ReferenceType != GitReferenceType.Symbolic || head.SymbolicTarget != oldName)
            {
                continue;
            }

            head.SetTarget(newName, null);
        }

        return newRef;
    }

    /// <summary>
    /// Follows symbolic references to the direct reference at the end of the chain.
    /// </summary>
    /// <returns>The direct reference; this one if it is direct.</returns>
    /// <exception cref="GitReferenceException">The chain ends at a reference that doesn't exist, or is too deep.</exception>
    public GitReference Resolve()
    {
        if (this.TryResolve(out var result))
        {
            return result;
        }

        throw new GitReferenceException("This reference could not be resolved to a direct reference!");
    }

    /// <summary>
    /// Follows symbolic references to the direct reference at the end of the chain.
    /// </summary>
    /// <param name="result">The direct reference; this one if it is direct.</param>
    /// <returns><see langword="false"/> if the chain ends at a reference that doesn't exist.</returns>
    public bool TryResolve([NotNullWhen(true)] out GitReference? result)
    {
        GitReference? tmp;

        try
        {
            tmp = this.ReferenceType switch
            {
                // Git Reference objects in memory should be immutable, and as such, returning this instance should not be a problem
                GitReferenceType.Direct => this,
                GitReferenceType.Symbolic => this.Repository.References.LookupResolved(this.SymbolicTarget!),
                _ => throw new InvalidOperationException("Invalid Reference!")
            };
        }
        catch (GitInvalidReferenceNameException)
        {
            // A symbolic reference to an invalid name (e.g. "refs/heads/") can't resolve, and is reported as not found
            tmp = null;
        }

        result = tmp;
        return tmp != null;
    }

    /// <summary>
    /// Resolves the reference and peels its target until reaching an object of <paramref name="targetType"/>.
    /// </summary>
    /// <param name="targetType">
    /// The type of object wanted; <see cref="GitObjectType.Any"/> peels tags until reaching a non-tag object.
    /// </param>
    /// <returns>The object.</returns>
    /// <exception cref="GitException">The target can't be read, or can't be peeled to <paramref name="targetType"/>.</exception>
    public GitObject Peel(GitObjectType targetType = GitObjectType.Any)
    {
        var resolved = this.ReferenceType == GitReferenceType.Direct ? this : this.Resolve();

        GitObject? target;
        // Peeling to a tag can't use the fully peeled object, since that always resolves to a commit.
        // So the peeled value is only used when it isn't zero and the target isn't a tag.
        try
        {
            if (targetType != GitObjectType.Tag && !resolved.peel.IsZero)
            {
                target = this.Repository.Objects.Lookup(in resolved.peel);
            }
            else
            {
                target = this.Repository.Objects.Lookup(in resolved.directTarget);
            }
        }
        catch (Exception e)
        {
            throw new GitException("Cannot retrieve reference target!", e);
        }

        if (targetType == GitObjectType.Any && target is not GitTag)
        {
            return target;
        }
        else
        {
            return target.Peel(targetType);
        }

        static void ThrowPeelError(GitReference reference, string message)
        {
            throw new InvalidOperationException(
                $"The reference '{reference.ReferenceName}' cannot be peeled - {message}");
        }
    }

    private GitReferenceDatabase ThrowIfDatabaseIsNull()
    {
        return this.Database ?? throw new InvalidOperationException(
            "Reference was not initialized properly! (Not associated with a reference database, this is a bug inside SharpGit2)");
    }

    /// <summary>
    /// Checks whether a name is a valid reference name, following the rules of <c>git check-ref-format --allow-onelevel</c>.
    /// </summary>
    /// <param name="referenceName">The name to check.</param>
    /// <returns><see langword="true"/> if the name is valid.</returns>
    public static bool IsReferenceNameValid(string referenceName)
    {
        return IsReferenceNameValid((ReadOnlySpan<char>)referenceName, GitReferenceFormat.AllowOneLevel);
    }

    /// <summary>
    /// Checks whether a name is a valid reference name, following the rules of <c>git check-ref-format --allow-onelevel</c>.
    /// </summary>
    /// <param name="referenceName">The name to check.</param>
    /// <returns><see langword="true"/> if the name is valid.</returns>
    public static bool IsReferenceNameValid(ReadOnlySpan<char> referenceName)
    {
        return IsReferenceNameValid(referenceName, GitReferenceFormat.AllowOneLevel);
    }

    internal static bool IsReferenceNameValid(ReadOnlySpan<char> referenceName, GitReferenceFormat flags)
    {
        return NormalizeReferenceName(null, referenceName, flags, false);
    }

    /// <summary>
    /// <see cref="IsReferenceNameValid(ReadOnlySpan{char})"/> of <paramref name="prefix"/> followed by
    /// <paramref name="name"/> (like "refs/tags/" and a tag name), without allocating the joined name.
    /// </summary>
    [SkipLocalsInit]
    internal static bool IsReferenceNameValid(ReadOnlySpan<char> prefix, ReadOnlySpan<char> name)
    {
        using var fullName = new ConcatenatedChars(stackalloc char[ConcatenatedChars.StackLimit], prefix, name);

        return IsReferenceNameValid(fullName.Span, GitReferenceFormat.AllowOneLevel);
    }

    /// <summary>
    /// Validates a reference name and normalizes it: repeated slashes are collapsed and leading slashes removed.
    /// </summary>
    /// <param name="referenceName">The name to normalize.</param>
    /// <param name="format">Which names are accepted.</param>
    /// <returns>The normalized name.</returns>
    /// <exception cref="GitInvalidReferenceNameException">The name is not valid.</exception>
    public static string NormalizeReferenceName(string referenceName, GitReferenceFormat format)
    {
        ArgumentNullException.ThrowIfNull(referenceName);

        using var builder = new ArrayPoolBufferWriter<char>(Math.Max(256, referenceName.Length));

        bool success = NormalizeReferenceName(builder, referenceName, format, true);
        Debug.Assert(success);

        var written = builder.WrittenSpan;

        return written.SequenceEqual(referenceName) ? referenceName : Utilities.GetPooledString(written);
    }

    private static readonly SearchValues<char> _invalidChars = SearchValues.Create(
        "\0\u0001\u0002\u0003\u0004\u0005\u0006\a\b\t\n\v\f\r\u000e\u000f\u0010\u0011\u0012\u0013\u0014\u0015\u0016\u0017\u0018\u0019\u001a\e\u001c\u001d\u001e\u001f ~^:\\?[\u007f");

    private static readonly SearchValues<string> _invalidSequences = SearchValues.Create(["..", "@{"], StringComparison.Ordinal);
    private static readonly SearchValues<string> _invalidSequences_NoEmptySegments = SearchValues.Create(["..", "@{", "//"], StringComparison.Ordinal);

    internal static bool NormalizeReferenceName(
        IBufferWriter<char>? buffer,
        ReadOnlySpan<char> referenceName,
        GitReferenceFormat format,
        bool throwIfInvalid)
    {
        const string GenericErrorMessage = "Provided reference name is invalid!";

        if (referenceName.IsEmpty)
        {
            if (throwIfInvalid)
            {
                ThrowInvalidSpec(GenericErrorMessage);
            }

            return false;
        }

        char[]? poolArray = null;
        try
        {
            // Precomposition only applies on Apple platforms, like in git
            if ((format & PrecomposeUnicodeFlag) != 0 && GitPath.PrecomposeUnicodeSupported && !Ascii.IsValid(referenceName))
            {
                poolArray = ArrayPool<char>.Shared.Rent(Math.Max(64, referenceName.Length));
                int written;

                // Loop until the buffer is big enough (only expect 0, 1, or maybe 2 iterations at most)
                while (!referenceName.TryNormalize(poolArray, out written, NormalizationForm.FormC))
                {
                    char[] tmp = ArrayPool<char>.Shared.Rent(poolArray.Length + 1);
                    ArrayPool<char>.Shared.Return(poolArray);
                    poolArray = tmp;
                }

                referenceName = poolArray.AsSpan(0, written);
            }

            if ((format & ValidationDisableFlag) != 0)
            {
                buffer?.Write(referenceName);
                return true;
            }

            switch (referenceName)
            {
                case ['/', ..]:
                {
                    if (throwIfInvalid)
                    {
                        ThrowInvalidSpec("Reference name cannot start with '/'");
                    }

                    return false;
                }
                case [.., '/']:
                {
                    if (throwIfInvalid)
                    {
                        ThrowInvalidSpec("Reference name cannot end with '/'");
                    }

                    return false;
                }
                case [.., '.']:
                {
                    if (throwIfInvalid)
                    {
                        ThrowInvalidSpec("Reference name cannot end with '.'");
                    }

                    return false;
                }
            }

            // allow caret prefix to signify a negative refspec.
            if ((referenceName.StartsWith('^') ? referenceName[1..] : referenceName).ContainsAny(_invalidChars))
            {
                if (throwIfInvalid)
                {
                    ThrowInvalidSpec("Reference name has invalid characters!");
                }

                return false;
            }

            if (referenceName.ContainsAny(buffer == null ? _invalidSequences_NoEmptySegments : _invalidSequences))
            {
                if (throwIfInvalid)
                {
                    ThrowInvalidSpec(
                        buffer == null
                            ? "Reference name cannot contain the sequences \"..\" or \"@{\", or have empty path segments"
                            : "Reference name cannot contain the sequences \"..\" or \"@{\"");
                }

                return false;
            }

            int globCount = referenceName.Count('*');

            if ((format & GitReferenceFormat.RefSpecPattern) != 0)
            {
                if (globCount > 1)
                {
                    if (throwIfInvalid)
                    {
                        ThrowInvalidSpec("Reference name contains more than 1 glob! (A glob being '*')");
                    }

                    return false;
                }
            }
            else
            {
                if (globCount > 0)
                {
                    if (throwIfInvalid)
                    {
                        ThrowInvalidSpec(
                            "Reference name is not allowed to be a glob pattern! (Not allowed to contain '*')");
                    }

                    return false;
                }
            }

            int segmentCount = referenceName.Count('/') + 1;

            Span<Range> segments = segmentCount > 8 ? new Range[segmentCount] : stackalloc Range[8];

            segmentCount = referenceName.Split(segments, '/', buffer == null ? StringSplitOptions.None : StringSplitOptions.RemoveEmptyEntries);

            if (segmentCount == 1)
            {
                if ((format & GitReferenceFormat.AllowOneLevel) == 0)
                {
                    if (throwIfInvalid)
                    {
                        ThrowInvalidSpec("'One level' reference names are not allowed!");
                    }

                    return false;
                }

                if ((format & GitReferenceFormat.RefSpecShorthand) == 0
                    && !(IsValidNormalizedName(referenceName)
                         || ((format & GitReferenceFormat.RefSpecPattern) != 0
                             && referenceName is "*")))
                {
                    if (throwIfInvalid)
                    {
                        // TODO: Figure out what to say here
                        ThrowInvalidSpec(GenericErrorMessage);
                    }

                    return false;
                }
            }
            else // More than one segment
            {
                Debug.Assert(segmentCount > 1);

                // The first segment is checked
                if ((format & GitReferenceFormat.RefSpecShorthand) == 0
                    && IsValidNormalizedName(referenceName[segments[0]]))
                {
                    if (throwIfInvalid)
                    {
                        // TODO: Figure out what to say here
                        ThrowInvalidSpec(GenericErrorMessage);
                    }

                    return false;
                }
            }

            segments = segments[..segmentCount];
            bool writtenToBuilder = false;

            foreach (var range in segments)
            {
                var segment = referenceName[range];

                if (segment.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
                {
                    if (throwIfInvalid)
                    {
                        ThrowInvalidSpec("Reference name segment cannot end with \".lock\"");
                    }

                    return false;
                }

                if (segment.StartsWith('.'))
                {
                    if (throwIfInvalid)
                    {
                        ThrowInvalidSpec("Reference name segment cannot start with '.'");
                    }

                    return false;
                }

                if (buffer is not null)
                {
                    Span<char> span;

                    // A lone `@` is an alias for `HEAD`
                    if (!writtenToBuilder && segmentCount == 1 && segment is "@")
                    {
                        buffer.Write(Constants.GitHeadFile);
                        writtenToBuilder = true;
                    }
                    else if (writtenToBuilder)
                    {
                        span = buffer.GetSpan(1 + segment.Length);

                        span[0] = '/';
                        segment.CopyTo(span[1..]);

                        buffer.Advance(1 + segment.Length);
                    }
                    else
                    {
                        span = buffer.GetSpan(segment.Length);

                        segment.CopyTo(span);

                        buffer.Advance(segment.Length);

                        writtenToBuilder = true;
                    }
                }
            }
        }
        finally
        {
            if (poolArray != null)
            {
                ArrayPool<char>.Shared.Return(poolArray);
            }
        }

        return true;

        // Checks a name that has already been normalized
        static bool IsValidNormalizedName(ReadOnlySpan<char> name)
        {
            Debug.Assert(name.Length > 0);

            // Abbreviation for HEAD
            if (name is "@")
            {
                return true;
            }

            // A leading '^' is allowed, marking a negative refspec
            if (name[0] == '^')
            {
                foreach (char c in name[1..])
                {
                    if (!char.IsAsciiLetterUpper(c) && c != '_')
                    {
                        return false;
                    }
                }

                return name[^1] != '_';
            }

            return IsAllCapsAndUnderscore(name);
        }

        static bool IsAllCapsAndUnderscore(ReadOnlySpan<char> span)
        {
            Debug.Assert(span.Length > 0);

            if (span[0] == '_' || span[^1] == '_')
            {
                return false;
            }

            // Vectorized code
            if (Vector128.IsHardwareAccelerated && span.Length >= Vector128<ushort>.Count)
            {
                ref readonly ushort data = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(span));
                int lenMinusOneVec = span.Length - Vector128<ushort>.Count;

                var min = Vector128.Create((ushort)'A');
                var max = Vector128.Create((ushort)('Z' - 'A'));
                var underscore = Vector128.Create((ushort)'_');
                Vector128<ushort> value, cmp;

                int i = 0;
                while (i < lenMinusOneVec)
                {
                    value = Vector128.LoadUnsafe(in data, (nuint)i);

                    cmp = Vector128.LessThanOrEqual(value - min, max);
                    cmp |= Vector128.Equals(value, underscore);

                    if (Vector128.EqualsAny(cmp, Vector128<ushort>.Zero))
                    {
                        return false;
                    }

                    i += Vector128<ushort>.Count;
                }

                value = Vector128.LoadUnsafe(in data, (nuint)lenMinusOneVec);

                cmp = Vector128.LessThanOrEqual(value - min, max);
                cmp |= Vector128.Equals(value, underscore);

                if (Vector128.EqualsAny(cmp, Vector128<ushort>.Zero))
                {
                    return false;
                }

                return true;
            }

            // Scalar code
            for (int i = 0; i < span.Length; ++i)
            {
                char c = span[i];

                // The original code only expected Ascii with seemingly very limited support for Unicode
                if (!char.IsAsciiLetterUpper(c) && c != '_')
                {
                    return false;
                }
            }

            return true;
        }

        [DoesNotReturn]
        static void ThrowInvalidSpec(string message)
        {
            throw new GitInvalidReferenceNameException(message);
        }
    }

    internal static void ThrowIfInvalidReferenceName(ReadOnlySpan<char> referenceName, GitReferenceFormat format)
    {
        bool success = NormalizeReferenceName(null, referenceName, format, true);
        Debug.Assert(success);
    }

    /// <summary>
    /// The name without "refs/heads/", "refs/tags/", "refs/remotes/" or
    /// "refs/".
    /// </summary>
    internal static string GetShorthand(string referenceName)
    {
        foreach (string prefix in (ReadOnlySpan<string>)[Constants.RefsHeadsDir, Constants.RefsTagsDir, Constants.RefsRemotesDir, Constants.RefsDir])
        {
            if (referenceName.StartsWith(prefix, StringComparison.Ordinal))
            {
                return referenceName[prefix.Length..];
            }
        }

        // No short form applies, so the name is returned unchanged
        return referenceName;
    }

    internal static bool ReferenceNameIsBranch(ReadOnlySpan<char> referenceName)
    {
        return referenceName.StartsWith(Constants.RefsHeadsDir);
    }

    internal static bool ReferenceNameIsRemote(ReadOnlySpan<char> referenceName)
    {
        return referenceName.StartsWith(Constants.RefsRemotesDir);
    }

    internal static bool ReferenceNameIsTag(ReadOnlySpan<char> referenceName)
    {
        return referenceName.StartsWith(Constants.RefsTagsDir);
    }

    internal static bool ReferenceNameIsNote(string referenceName)
    {
        return referenceName.StartsWith(Constants.RefsNotesDir);
    }


    internal static string ReferenceNormalizeForRepo(GitRepository repo, string name, bool validate)
    {
        var flags = GitReferenceFormat.AllowOneLevel;

        if (repo.ConfigMapLookup(GitConfigMapItem.Precompose) != 0)
        {
            flags |= PrecomposeUnicodeFlag;
        }

        if (!validate)
        {
            flags |= ValidationDisableFlag;
        }

        return NormalizeReferenceName(name, flags);
    }
}