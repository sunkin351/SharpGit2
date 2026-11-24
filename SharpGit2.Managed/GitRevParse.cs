using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed;

/// <summary>Resolves revision specifications, like <c>git rev-parse</c>.</summary>
public static partial class GitRevParse
{
    /// <summary>Finds the object a revision specification names.</summary>
    /// <param name="repository">The repository.</param>
    /// <param name="spec">The revision specification, such as <c>HEAD~2</c>, <c>main:path</c> or an abbreviated id.</param>
    /// <returns>The object.</returns>
    /// <exception cref="GitInvalidRevSpecException"><paramref name="spec"/> is not valid.</exception>
    /// <exception cref="GitObjectNotFoundException">No object matches <paramref name="spec"/>.</exception>
    public static GitObject RevParseSingle(GitRepository repository, string spec)
    {
        return RevParse(repository, spec).Item1;
    }

    /// <summary>Finds the object a revision specification names, and the reference it went through, if any.</summary>
    /// <param name="repository">The repository.</param>
    /// <param name="spec">The revision specification, such as <c>HEAD~2</c>, <c>main:path</c> or an abbreviated id.</param>
    /// <returns>
    /// The object, and the reference <paramref name="spec"/> named when it is just a reference (like <c>main</c> or
    /// <c>@{-1}</c>), or <see langword="null"/>.
    /// </returns>
    /// <exception cref="GitInvalidRevSpecException"><paramref name="spec"/> is not valid.</exception>
    /// <exception cref="GitObjectNotFoundException">No object matches <paramref name="spec"/>.</exception>
    public static (GitObject obj, GitReference? reference) RevParse(GitRepository repository, string spec)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(spec);

        bool shouldReturnReference = true, parsed = false;
        int pos = 0, identifierLength = 0, n;

        GitReference? reference = null;
        GitObject? baseRev = null;

        while (!parsed && (uint)pos < (uint)spec.Length)
        {
            switch (spec[pos])
            {
                case '^':
                {
                    shouldReturnReference = false;
                    EnsureBaseRevLoaded(spec, identifierLength, repository, false, ref baseRev, ref reference);
                    Debug.Assert(baseRev != null);

                    if ((uint)pos + 1 < (uint)spec.Length && spec[pos + 1] == '{')
                    {
                        baseRev = HandleCaretCurlySyntax(baseRev, ExtractCurlyBracesContent(spec, ref pos));
                    }
                    else
                    {
                        n = ExtractHowMany(spec, ref pos);

                        baseRev = HandleCaretParentSyntax(baseRev, n);
                    }

                    break;
                }

                case '~':
                {
                    shouldReturnReference = false;

                    n = ExtractHowMany(spec, ref pos);

                    EnsureBaseRevLoaded(spec, identifierLength, repository, false, ref baseRev, ref reference);
                    Debug.Assert(baseRev != null);

                    baseRev = HandleLinearSyntax(baseRev, n);

                    break;
                }

                case ':':
                {
                    shouldReturnReference = false;

                    // The path is the rest of the spec
                    var path = spec.AsSpan(pos + 1);
                    pos = spec.Length;

                    // if any left hand identifier
                    if (baseRev != null || reference != null || identifierLength > 0)
                    {
                        EnsureBaseRevLoaded(spec, identifierLength, repository, true, ref baseRev, ref reference);
                        Debug.Assert(baseRev != null);

                        if (!baseRev.TryPeel(GitObjectType.Tree, out var tree))
                        {
                            throw new GitInvalidRevSpecException($"'{baseRev.ObjectID}' can't be peeled to a tree");
                        }

                        if (path.IsEmpty)
                        {
                            baseRev = tree;
                        }
                        else
                        {
                            // TODO: Handle relative path syntax
                            baseRev = tree.LookupByPath(path.ToString(), GitObjectType.Any);
                        }
                    }
                    else if (path.StartsWith('/'))
                    {
                        baseRev = HandleGrepSyntax(repository, default, path[1..]);
                    }
                    else
                    {
                        // Unsupported: stage-specific paths such as ":2:Makefile", and blob lookups by bare index path such as ":i-am/a/blob"
                        throw new GitException("Unimplemented: index path lookup (':path' / ':N:path')");
                    }

                    break;
                }

                case '@':
                    if ((uint)pos + 1 < (uint)spec.Length && spec[pos + 1] == '{')
                    {
                        var content = ExtractCurlyBracesContent(spec, ref pos);

                        // The base revision must not be known yet
                        if (baseRev != null)
                        {
                            throw new GitInvalidRevSpecException();
                        }

                        HandleAtSyntax(spec, identifierLength, repository, content, ref baseRev, ref reference);
                        break;
                    }
                    else if ((uint)pos + 1 >= (uint)spec.Length && pos == 0)
                    {
                        spec = "HEAD";
                        identifierLength = 4;
                        parsed = true;
                        break;
                    }

                    goto default;

                default:
                    if (baseRev != null || reference != null)
                    {
                        throw new GitInvalidRevSpecException();
                    }

                    pos += 1;
                    identifierLength += 1;
                    break;
            }
        }

        EnsureBaseRevLoaded(spec, identifierLength, repository, false, ref baseRev, ref reference);

        if (!shouldReturnReference)
        {
            reference = null;
        }

        return (baseRev!, reference);

        static ReadOnlySpan<char> ExtractCurlyBracesContent(string spec, scoped ref int position)
        {
            Debug.Assert(spec[position] is '^' or '@');

            int pos = position + 1;

            if ((uint)pos >= (uint)spec.Length || spec[pos] != '{')
            {
                throw new GitInvalidRevSpecException();
            }

            pos += 1;

            int idx = spec.IndexOf('}', pos);

            if (idx < 0)
            {
                throw new GitInvalidRevSpecException();
            }

            // idx is the position of the '}' in the whole spec
            position = idx + 1;

            return spec.AsSpan(pos, idx - pos);
        }

        static GitObject HandleCaretCurlySyntax(GitObject obj, ReadOnlySpan<char> curlyBracesContent)
        {
            if (curlyBracesContent.IsEmpty)
            {
                return obj is GitTag ? obj.Peel(GitObjectType.Any) : obj;
            }

            if (curlyBracesContent.StartsWith('/'))
            {
                return HandleGrepSyntax(obj.Repository, in obj.ObjectID, curlyBracesContent[1..]);
            }

            var expectedType = curlyBracesContent switch
            {
                "commit" => GitObjectType.Commit,
                "tree" => GitObjectType.Tree,
                "blob" => GitObjectType.Blob,
                "tag" => GitObjectType.Tag,
                _ => throw new GitInvalidRevSpecException()
            };

            return obj.Peel(expectedType);
        }

        static GitObject HandleGrepSyntax(GitRepository repository, in GitObjectID specOid, ReadOnlySpan<char> pattern)
        {
            // An empty or invalid pattern is an invalid revision spec
            if (pattern.IsEmpty)
            {
                throw new GitInvalidRevSpecException("Empty pattern");
            }

            Regex regex;
            try
            {
                regex = Utilities.GetCachedRegex(pattern.ToString());
            }
            catch (ArgumentException e)
            {
                throw new GitInvalidRevSpecException(e.Message);
            }

            var walk = new GitRevWalk(repository);

            walk.Sorting(GitRevWalk.SortType.Time);

            if (specOid.IsZero)
            {
                walk.PushGlob("refs/*");
            }
            else
            {
                walk.Push(in specOid);
            }

            while (walk.Next(out GitObjectID oid))
            {
                var obj = (GitCommit)repository.ObjectLookup(in oid, GitObjectType.Commit);

                // A message that couldn't be decoded can't be searched; it never matches.
                if (obj.Message is string message && regex.IsMatch(message))
                {
                    return obj;
                }
            }

            throw new GitObjectNotFoundException("No object could be found for revspec!");
        }

        static int ExtractHowMany(string spec, ref int position)
        {
            int accumulated = 0, pos = position;
            char kind = spec[pos];

            Debug.Assert(kind is '^' or '~');

            if (kind == '~')
            {
                do
                {
                    do
                    {
                        pos += 1;
                        accumulated += 1;
                    }
                    while ((uint)pos < (uint)spec.Length && spec[pos] == '~');

                    if ((uint)pos < (uint)spec.Length && char.IsAsciiDigit(spec[pos]))
                    {
                        if (!Utilities.TryParseInt32(spec.AsSpan(pos), out int value, out int consumed, 10))
                        {
                            throw new GitInvalidRevSpecException();
                        }

                        accumulated += value - 1;
                        pos += consumed;
                    }
                }
                while ((uint)pos < (uint)spec.Length && spec[pos] == '~');
            }
            else
            {
                pos += 1;
                accumulated += 1;

                if ((uint)pos < (uint)spec.Length && char.IsAsciiDigit(spec[pos]))
                {
                    if (!Utilities.TryParseInt32(spec.AsSpan(pos), out int value, out int consumed, 10))
                    {
                        throw new GitInvalidRevSpecException();
                    }

                    accumulated += value - 1;
                    pos += consumed;
                }
            }

            position = pos;
            return accumulated;
        }

        static GitCommit PeelToCommit(GitObject obj)
        {
            // A failed peel (not found or ambiguous) is an invalid revision spec
            return obj.TryPeel(GitObjectType.Commit, out var commit)
                ? (GitCommit)commit
                : throw new GitInvalidRevSpecException($"'{obj.ObjectID}' can't be peeled to a commit");
        }

        static GitCommit GetParent(GitCommit commit, int index)
        {
            // A missing parent is reported as not found
            return (uint)index < (uint)commit.Parents.Length
                ? commit.GetParent(index)
                : throw new GitObjectNotFoundException($"Parent {index} does not exist");
        }

        // ^N
        static GitObject HandleCaretParentSyntax(GitObject obj, int n)
        {
            var commit = PeelToCommit(obj);

            return n == 0 ? commit : GetParent(commit, n - 1);
        }

        // ~N: the ancestor N generations back, following first parents
        static GitObject HandleLinearSyntax(GitObject obj, int n)
        {
            var commit = PeelToCommit(obj);

            for (; n > 0; --n)
            {
                commit = GetParent(commit, 0);
            }

            return commit;
        }

        static void HandleAtSyntax(
            string spec,
            int identifierLength,
            GitRepository repository,
            ReadOnlySpan<char> curlyBracesContent,
            ref GitObject? baseRev,
            ref GitReference? reference)
        {
            Debug.Assert(baseRev == null);

            var identifier = spec.AsSpan(0, identifierLength);

            // Optional leading whitespace and sign, then only digits
            bool isNumeric = int.TryParse(
                curlyBracesContent,
                NumberStyles.AllowLeadingWhite | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out int parsed);

            if (curlyBracesContent.StartsWith('-') && (!isNumeric || parsed == 0))
            {
                throw new GitInvalidRevSpecException();
            }

            if (isNumeric)
            {
                if (parsed < 0)
                {
                    RetrievePreviouslyCheckedOutBranchOrRevision(repository, identifier, -parsed, ref baseRev, ref reference);
                }
                else
                {
                    RetrieveRevObjectFromReflog(repository, identifier, (ulong)parsed, ref baseRev, ref reference);
                }

                return;
            }

            if (curlyBracesContent is "u" or "upstream")
            {
                RetrieveRemoteTrackingReference(repository, identifier, ref reference);
                return;
            }

            if (!GitDate.TryParse(curlyBracesContent, out long timestamp))
            {
                throw new GitInvalidRevSpecException();
            }

            // The timestamp is passed as an unsigned position, so a negative one wraps around to a large value
            RetrieveRevObjectFromReflog(repository, identifier, unchecked((ulong)timestamp), ref baseRev, ref reference);
        }
    }

    private static void EnsureBaseRevLoaded(
        string spec,
        int identifierLength,
        GitRepository repository,
        bool allowEmptyIdentifier,
        ref GitObject? gitObject,
        ref GitReference? reference)
    {
        if (gitObject != null)
        {
            return;
        }

        if (reference != null)
        {
            Debug.Assert(reference.Repository == repository);

            gitObject = repository.Objects.Lookup(in reference.Resolve().DirectTarget, GitObjectType.Any);
            return;
        }

        if (!allowEmptyIdentifier && identifierLength == 0)
        {
            throw new GitInvalidRevSpecException();
        }

        var identifier = spec.AsSpan(0, identifierLength);

        RevParseLookupObject(repository, identifier, out gitObject, out reference);
    }

    private static void RevParseLookupObject(
        GitRepository repository,
        ReadOnlySpan<char> spec,
        out GitObject? gitObject,
        out GitReference? reference)
    {
        if (MaybeSha(repository, spec, out gitObject))
        {
            reference = null;
            return;
        }

        // A reference lookup that finds nothing falls through to the abbreviated id lookup
        bool found;
        GitReference? tmp;

        try
        {
            found = repository.TryReferenceLookupByDWIM(spec, out tmp);
        }
        catch (ArgumentException e)
        {
            // An invalid name is reported as an invalid revision spec
            throw new GitInvalidRevSpecException(e.Message);
        }

        if (found)
        {
            Debug.Assert(tmp.ReferenceType == GitReferenceType.Direct);

            gitObject = repository.ObjectLookup(in tmp!.DirectTarget, GitObjectType.Any);
            reference = tmp;
            return;
        }

        // Only a spec shorter than a full id can be an abbreviation (a full id was tried above)
        if ((spec.Length < repository.ObjectIdType.HexSize && MaybeShaOrAbbrev(repository, spec, out gitObject))
            || MaybeDescribe(repository, spec, out gitObject))
        {
            reference = null;
            return;
        }

        throw new GitReferenceNotFoundException($"Revspec '{spec}' not found!");
    }

    private static bool MaybeShaOrAbbrev(GitRepository repository, ReadOnlySpan<char> spec, [NotNullWhen(true)] out GitObject? resultObject)
    {
        if (!GitObjectID.TryParsePrefix(spec, out var id, out var prefixLen, repository.ObjectIdType))
        {
            resultObject = null;
            return false;
        }

        return repository.Objects.TryLookupPrefix(in id, prefixLen, out resultObject, GitObjectType.Any);
    }

    private static bool MaybeSha(GitRepository repository, ReadOnlySpan<char> spec, [NotNullWhen(true)] out GitObject? resultObject)
    {
        if (!GitObjectID.TryParse(spec, out var id, repository.ObjectIdType))
        {
            resultObject = null;
            return false;
        }

        return repository.Objects.TryLookup(in id, out resultObject, GitObjectType.Any);
    }

    // Right to left matching to avoid back-tracking
    [GeneratedRegex("^.+-[0-9]+-g[0-9a-fA-F]+$", RegexOptions.RightToLeft | RegexOptions.Singleline)]
    private static partial Regex DescribeRegex(); // returns a cached instance

    private static bool MaybeDescribe(GitRepository repository, ReadOnlySpan<char> spec, [NotNullWhen(true)] out GitObject? resultObject)
    {
        int substrIndex = spec.LastIndexOf("-g");
        if (substrIndex < 0 || !DescribeRegex().IsMatch(spec))
        {
            resultObject = null;
            return false;
        }

        return MaybeShaOrAbbrev(repository, spec[(substrIndex + 2)..], out resultObject);
    }

    private static bool LookupObject(
        GitRepository repository,
        ReadOnlySpan<char> spec,
        [NotNullWhen(true)] out GitObject? resultObject,
        out GitReference? resultReference)
    {
        if (spec.Length <= repository.ObjectIdType.HexSize && MaybeShaOrAbbrev(repository, spec, out resultObject))
        {
            resultReference = null;
            return true;
        }

        var reference = repository.ReferenceLookupByDWIM(spec);

        if (reference != null)
        {
            resultObject = repository.ObjectLookup(in reference.DirectTarget, GitObjectType.Any);
            resultReference = reference;
            return true;
        }

        if (MaybeDescribe(repository, spec, out resultObject))
        {
            resultReference = null;
            return true;
        }

        resultObject = null;
        resultReference = null;
        return false;
    }

    [GeneratedRegex("checkout: moving from (.*) to .*")]
    private static partial Regex LogRegex();

    /// <summary>
    /// Looks up a reference by its shorthand name, such as "main" for "refs/heads/main".
    /// </summary>
    /// <exception cref="GitInvalidRevSpecException">No rule makes <paramref name="identifier"/> a valid name.</exception>
    /// <exception cref="GitReferenceNotFoundException">No reference matches.</exception>
    private static GitReference ReferenceDwim(GitRepository repository, ReadOnlySpan<char> identifier)
    {
        bool found;
        GitReference? reference;

        try
        {
            found = repository.TryReferenceLookupByDWIM(identifier, out reference);
        }
        catch (ArgumentException e)
        {
            // An invalid name is reported as an invalid revision spec
            throw new GitInvalidRevSpecException(e.Message);
        }

        return found ? reference! : throw new GitReferenceNotFoundException($"Revspec '{identifier}' not found");
    }

    // @{-N}: the Nth branch/commit checked out before the current one
    private static void RetrievePreviouslyCheckedOutBranchOrRevision(
        GitRepository repository,
        ReadOnlySpan<char> identifier,
        int position,
        ref GitObject? result,
        ref GitReference? baseRef)
    {
        if (!identifier.IsEmpty || baseRef != null)
        {
            throw new GitInvalidRevSpecException();
        }

        _ = repository.ReferenceLookup(Constants.GitHeadFile);

        var entries = repository.ReferenceLogs.Read(Constants.GitHeadFile).Entries;
        var regex = LogRegex();
        int current = position;

        // Index 0 is the newest entry, which is last in the list
        for (int i = entries.Count - 1; i >= 0; --i)
        {
            string? message = entries[i].Message;

            if (message == null)
            {
                continue;
            }

            var match = regex.Match(message);

            if (!match.Success || --current > 0)
            {
                continue;
            }

            string name = match.Groups[1].Value;

            GitReference? reference;

            try
            {
                if (repository.TryReferenceLookupByDWIM(name, out reference))
                {
                    baseRef = reference;
                    return;
                }
            }
            catch (ArgumentException e)
            {
                throw new GitInvalidRevSpecException(e.Message);
            }

            // An abbreviated object id, or a full one
            if (GitObjectID.TryParsePrefix(name, out var id, out ushort prefixLength, repository.ObjectIdType))
            {
                result = repository.Objects.LookupPrefix(in id, prefixLength, GitObjectType.Any);
                return;
            }

            throw new GitObjectNotFoundException($"Object '{name}' not found");
        }

        throw new GitReferenceNotFoundException($"There is no {position}th previously checked out branch");
    }

    private static GitObjectID RetrieveOidFromReflog(GitReference reference, ulong identifier)
    {
        var entries = reference.Repository.ReferenceLogs.Read(reference.ReferenceName).Entries;
        int count = entries.Count;

        bool searchByPos = identifier <= 100000000;

        // Index 0 is the newest entry, which is last in the list
        if (searchByPos)
        {
            if (identifier >= (ulong)count)
            {
                throw new GitReferenceNotFoundException(
                    $"Reflog for '{reference.ReferenceName}' has only {count} entries, asked for {identifier}");
            }

            return entries[count - 1 - (int)identifier].newId;
        }

        if (count == 0)
        {
            throw new GitReferenceNotFoundException(
                $"Reflog for '{reference.ReferenceName}' has only {count} entries, asked for {identifier}");
        }

        // The newest entry not after the date, or (with a "log only goes back to" warning in git) the oldest one
        for (int i = count - 1; i >= 0; --i)
        {
            if (entries[i].Committer.When.ToUnixTimeSeconds() <= unchecked((long)identifier))
            {
                return entries[i].newId;
            }
        }

        // TODO: warn when the reflog of a branch only goes back so far
        return entries[0].newId;
    }

    // @{n} and @{date}
    private static void RetrieveRevObjectFromReflog(
        GitRepository repository,
        ReadOnlySpan<char> identifier,
        ulong position,
        ref GitObject? baseRev,
        ref GitReference? baseReference)
    {
        GitReference reference;
        if (baseReference == null)
        {
            // For HEAD@{n}, skip the shorthand lookup: it would resolve HEAD to the branch it points to
            if (position > 0 && identifier.Equals(Constants.GitHeadFile, StringComparison.Ordinal))
            {
                reference = repository.ReferenceLookup(Constants.GitHeadFile);
            }
            else
            {
                reference = ReferenceDwim(repository, identifier);
            }
        }
        else
        {
            reference = baseReference;
            baseReference = null;
        }

        if (position == 0)
        {
            baseRev = repository.ObjectLookup(in reference.Resolve().DirectTarget, GitObjectType.Any);
            return;
        }

        var oid = RetrieveOidFromReflog(reference, position);

        baseRev = repository.ObjectLookup(in oid, GitObjectType.Any);
    }

    // @{u} and @{upstream}
    private static void RetrieveRemoteTrackingReference(
        GitRepository repository,
        ReadOnlySpan<char> identifier,
        ref GitReference? baseReference)
    {
        GitReference reference;

        if (baseReference == null)
        {
            reference = ReferenceDwim(repository, identifier);
        }
        else
        {
            reference = baseReference;
            baseReference = null;
        }

        if (reference is not GitLocalBranch branch)
        {
            throw new GitInvalidRevSpecException($"'{reference.ReferenceName}' is not a branch");
        }

        if (!branch.TryGetUpstream(out var tracking))
        {
            throw new GitReferenceNotFoundException($"Branch '{reference.ReferenceName}' has no upstream");
        }

        baseReference = tracking;
    }
}