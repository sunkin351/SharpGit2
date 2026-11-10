using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

using SharpGit2.Managed.ReferenceDB;

namespace SharpGit2.Managed;

public static partial class GitRevParse
{
    public static GitObject RevParseSingle(GitRepository repository, string spec)
    {
        return RevParse(repository, spec).Item1;
    }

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

                        var tmp = (GitCommit)baseRev.Peel(GitObjectType.Commit);

                        if (n == 0)
                        {
                            baseRev = tmp;
                        }
                        else
                        {
                            baseRev = tmp.GetParent(n - 1);
                        }
                    }

                    break;
                }

                case '~':
                {
                    shouldReturnReference = false;

                    n = ExtractHowMany(spec, ref pos);

                    EnsureBaseRevLoaded(spec, identifierLength, repository, false, ref baseRev, ref reference);
                    Debug.Assert(baseRev != null);

                    var tmp = (GitCommit)baseRev.Peel(GitObjectType.Commit);

                    baseRev = tmp.NthGenerationAncestor(n);

                    break;
                }

                case ':':
                {
                    shouldReturnReference = false;

                    pos += 1;

                    var path = spec.AsSpan(pos);

                    // if any left hand identifier
                    if (baseRev != null || reference != null || identifierLength > 0)
                    {
                        EnsureBaseRevLoaded(spec, identifierLength, repository, true, ref baseRev, ref reference);
                        Debug.Assert(baseRev != null);

                        var tree = baseRev.Peel(GitObjectType.Tree);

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
                        // TODO: merge-stage path lookup, like ":2:Makefile", is still missing
                        throw new NotImplementedException();
                    }

                    break;
                }

                case '@':
                    if ((uint)pos + 1 < (uint)spec.Length && spec[pos + 1] == '{')
                    {
                        if (baseRev != null)
                        {
                            throw new GitInvalidRevSpecException();
                        }

                        var content = ExtractCurlyBracesContent(spec, ref pos);

                        throw new NotImplementedException();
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
            var regex = Utilities.GetCachedRegex(pattern.ToString());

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

                if (regex.IsMatch(obj.Message))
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

                if (char.IsAsciiDigit(spec[pos]))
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

            bool isNumeric = int.TryParse(curlyBracesContent, out int parsed);

            if (curlyBracesContent.StartsWith('-') && (!isNumeric || parsed == 0))
            {
                throw new GitInvalidRevSpecException();
            }

            if (isNumeric)
            {
                if (parsed < 0)
                {
                    RetrievePreviouslyCheckedOutBranchOrRevision(repository, -parsed, out baseRev, out reference);
                }
                else
                {

                }

                return;
            }

            if (identifier is "u" or "upstream")
            {

            }

            if (!Utilities.TryParseDateTimeOffset(curlyBracesContent, out var date))
            {
                throw new GitInvalidRevSpecException();
            }

            RetrieveRevObjectFromReflog(repository, identifier, date.ToUnixTimeSeconds(), ref baseRev, ref reference);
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
            throw new ArgumentOutOfRangeException(nameof(identifierLength), identifierLength, null);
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
        if (repository.TryReferenceLookupByDWIM(spec, out var tmp))
        {
            Debug.Assert(tmp.ReferenceType == GitReferenceType.Direct);

            gitObject = repository.ObjectLookup(in tmp.DirectTarget, GitObjectType.Any);
            reference = tmp;
            return;
        }

        if (MaybeShaOrAbbrev(repository, spec, out gitObject)
            || MaybeDescribe(repository, spec, out gitObject))
        {
            reference = null;
            return;
        }

        throw new GitReferenceException($"Revspec '{spec}' not found!");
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

    private static bool RetrievePreviouslyCheckedOutBranchOrRevision(
        GitRepository repository,
        int position,
        out GitObject? result,
        out GitReference? baseRef)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentOutOfRangeException.ThrowIfNegative(position);

        repository.References.EnsureLog(Constants.GitHeadFile);

        var log = repository.ReferenceLogs.Read(Constants.GitHeadFile);

        int entryCount = log.Entries.Count;
        int current = position;
        var regex = LogRegex();

        for (int i = 0; i < entryCount; ++i)
        {
            var entry = log.Entries[i];

            string? message = entry.Message;

            if (message == null)
            {
                continue;
            }

            if (!regex.IsMatch(message) || --current > 0)
            {
                continue;
            }

            var match = regex.Match(message);

            Debug.Assert(match is { Success: true, Captures.Count: 2 });

            var capture = match.Captures[1];

            var span = message.AsSpan(capture.Index, capture.Length);

            baseRef = repository.ReferenceLookupByDWIM(span);

            if (baseRef != null)
            {
                result = null;
                return true;
            }

            return MaybeShaOrAbbrev(repository, span, out result);
        }

        result = null;
        baseRef = null;
        return false;
    }

    private static GitObjectID RetrieveOidFromReflog(GitReference reference, long identifier)
    {
        var reflog = reference.Repository.ReferenceLogs.Read(reference.ReferenceName);

        ReadOnlySpan<GitReferenceLogEntry> entries = CollectionsMarshal.AsSpan(reflog.Entries);

        bool searchByPos = identifier <= 100000000;

        if (searchByPos)
        {
            if ((uint)identifier < (uint)entries.Length)
            {
                return entries[(int)identifier].ObjectID_Current;
            }

            throw new IndexOutOfRangeException($"Reflog for '{reference.ReferenceName}' has only {entries.Length} entries, asked for {identifier}");
        }

        var offset = DateTimeOffset.FromUnixTimeSeconds(identifier);

        Debug.Assert(reflog.Entries.OrderBy(x => x.Committer.When).SequenceEqual(reflog.Entries),
            "Reference log entries were not ordered!");

        int position = -1;

        for (int i = 0; i < entries.Length; ++i)
        {
            if (offset < entries[i].Committer.When)
            {
                continue;
            }

            position = i;
            break;
        }

        if (position < 0)
        {
            if (entries.IsEmpty)
                throw new GitReferenceException("There are no reflog entries!");

            // TODO: Warn
            position = entries.Length - 1;
        }

        return entries[position].ObjectID_Current;
    }

    private static void RetrieveRevObjectFromReflog(
        GitRepository repository,
        ReadOnlySpan<char> identifier,
        long position,
        ref GitObject? baseRev,
        ref GitReference? baseReference)
    {
        GitReference reference;
        if (baseReference == null)
        {
            if (position > 0 && identifier.Equals(Constants.GitHeadFile, StringComparison.Ordinal))
            {
                reference = repository.References.Lookup(Constants.GitHeadFile);
            }
            else
            {
                reference = repository.ReferenceLookupByDWIM(identifier) ?? throw new GitReferenceNotFoundException($"A reference for the identifier {identifier} could not be found!");
            }
        }
        else
        {
            reference = baseReference;
            baseReference = null;
        }

        if (position == 0)
        {
            baseRev = repository.ObjectLookup(in reference.DirectTarget, GitObjectType.Any);
            return;
        }

        var oid = RetrieveOidFromReflog(reference, position);

        baseRev = repository.ObjectLookup(in oid, GitObjectType.Any);
    }

}