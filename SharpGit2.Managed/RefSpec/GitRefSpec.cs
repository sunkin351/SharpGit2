using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

using CommunityToolkit.HighPerformance;

using JetBrains.Annotations;

using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed.RefSpec;

[PublicAPI]
public sealed class GitRefSpec
{
    public string InputString { get; private set; } = null!;
    public string Source { get; private set; } = null!;
    public string? Destination { get; private set; }

    public bool Force { get; private set; }
    internal bool Push, IsPattern, Matching;

    private const string RefSpecTags = "refs/tags/*:refs/tags/*";

    internal bool IsWildcard => this.Source is { Length: > 0 } source && source.Contains('*');

    internal bool IsNegative => this.Source is { Length: > 0 } source && source[0] == '^';

    public GitDirection Direction => this.Push ? GitDirection.Push : GitDirection.Fetch;

    private GitRefSpec()
    {
    }

    public bool SourceMatchesNegative(string referenceName)
    {
        if (!this.IsNegative)
            return false;

        var source = this.Source.AsSpan(1);

        if (this.IsPattern)
        {
            return WildMatch.Match(source, referenceName, default) == WildMatch.Result.Match;
        }

        return source.SequenceEqual(referenceName);
    }

    public bool SourceMatches(string referenceName)
    {
        if (referenceName == null!)
            return false;

        if (this.IsPattern)
        {
            return WildMatch.Match(this.Source, referenceName, default) == WildMatch.Result.Match;
        }

        return string.Equals(this.Source, referenceName, StringComparison.Ordinal);
    }

    public bool DestinationMatches(string referenceName)
    {
        if (referenceName == null!)
            return false;

        if (this.IsPattern)
        {
            return WildMatch.Match(this.Destination, referenceName, default) == WildMatch.Result.Match;
        }

        return string.IsNullOrEmpty(this.Destination) || string.Equals(this.Destination, referenceName, StringComparison.Ordinal);
    }

    public bool TryTransform(string referenceName, [NotNullWhen(true)] out string? destinationName)
    {
        if (!this.SourceMatches(referenceName))
        {
            destinationName = null;
            return false;
        }

        destinationName = !this.IsPattern ? this.Destination ?? "" : Transform(this.Source, this.Destination!, referenceName);
        return true;
    }

    public bool TryTransformReverse(string referenceName, [NotNullWhen(true)] out string? destinationName)
    {
        if (!this.DestinationMatches(referenceName))
        {
            destinationName = null;
            return false;
        }

        destinationName = !this.IsPattern ? this.Source : Transform(this.Destination!, this.Source, referenceName);
        return true;
    }

    private static string Transform(string from, string to, string name)
    {
        Debug.Assert(from != null && to != null && name != null);
        Debug.Assert(from.Count('*') == 1 && to.Count('*') == 1);

        int fromStar = from.IndexOf('*');
        int toStar = to.IndexOf('*');

        if (fromStar < 0 || toStar < 0)
        {
            throw new GitInternalException("Unexpectedly, one of the source and destination patterns, was not actually a pattern.");
        }

        var namePart = name.AsSpan(fromStar, name.Length - fromStar - (from.Length - fromStar - 1));

        var pre = to.AsSpan(0, toStar);
        var post = to.AsSpan(toStar + 1);

        return string.Concat(pre, namePart, post);
    }

    public static GitRefSpec Parse(string input, bool isFetch)
    {
        var destinationObject = new GitRefSpec()
        {
            InputString = input
        };

        if (ParseAndValidate(input, isFetch, destinationObject))
        {
            return destinationObject;
        }

        throw new ArgumentException($"Invalid reference spec! '{input}'");
    }

    public static bool TryParse(string input, bool isFetch, [NotNullWhen(true)] out GitRefSpec? result)
    {
        var destinationObject = new GitRefSpec()
        {
            InputString = input
        };

        if (ParseAndValidate(input, isFetch, destinationObject))
        {
            result = destinationObject;
            return true;
        }

        result = null;
        return false;
    }

    /// <summary>
    /// Input is validated and if <param name="destinationObject"/> is not null,
    /// </summary>
    /// <param name="input"></param>
    /// <param name="isFetch"></param>
    /// <param name="destinationObject"></param>
    /// <returns></returns>
    internal static bool ParseAndValidate(ReadOnlySpan<char> input, bool isFetch, GitRefSpec? destinationObject)
    {
        Debug.Assert(destinationObject is null || input.SequenceEqual(destinationObject.InputString));

        bool push = !isFetch, force = false;

        ReadOnlySpan<char> lhs = input;

        if (lhs.StartsWith('+'))
        {
            force = true;
            lhs = lhs.Slice(1);
        }

        bool isNegative = lhs.StartsWith('^');
        int rhsIndex = lhs.IndexOf(':');

        if (push && rhsIndex == 0 && lhs.Length == 1)
        {
            if (destinationObject != null)
            {
                destinationObject.Source = "";
                destinationObject.Destination = "";
                destinationObject.Force = force;
                destinationObject.Matching = true;
                destinationObject.Push = push;
            }

            return true;
        }

        ReadOnlySpan<char> destination = default; // default empty string
        bool isGlob = false;

        if (rhsIndex >= 0)
        {
            destination = lhs.Slice(rhsIndex + 1);

            if (!destination.IsEmpty || push)
            {
                isGlob = destination.Contains('*');
            }
        }

        ReadOnlySpan<char> source = rhsIndex < 0 ? lhs : lhs[..rhsIndex];

        if (source.Length >= 1 && source.Contains('*'))
        {
            // A left-hand side containing a glob is valid only in one of these cases:
            //  1) The right-hand side exists and also has a glob
            //  2) The refspec is negative, which means there is no right-hand side
            //  3) There is no right-hand side and this is a fetch

            if ((rhsIndex >= 0 && !isGlob) || (rhsIndex >= 0 && isNegative) || (rhsIndex < 0 && isFetch && !isNegative))
            {
                return false;
            }

            isGlob = true;
        }
        else if (rhsIndex >= 0 && isGlob)
        {
            return false;
        }

        var flags = GitReferenceFormat.AllowOneLevel | GitReferenceFormat.RefSpecShorthand;

        if (isGlob)
        {
            flags |= GitReferenceFormat.RefSpecPattern;
        }

        if (isFetch)
        {
            // Empty means HEAD, and is allowed
            if (!source.IsEmpty && !GitReference.IsReferenceNameValid(source, flags))
            {
                return false;
            }

            // Empty means 'do not store', and is allowed
            if (!destination.IsEmpty && !GitReference.IsReferenceNameValid(destination, flags))
            {
                return false;
            }
        }
        else
        {
            bool sourceIsValidRef = GitReference.IsReferenceNameValid(source, flags);

            // Empty is allowed, and means 'delete'.
            // Must be a valid looking reference if it contains a wildcard
            // Otherwise, anything goes for now
            if (!source.IsEmpty && isGlob && !sourceIsValidRef)
            {
                return false;
            }

            if (rhsIndex < 0) // No rhs specified
            {
                if (!sourceIsValidRef)
                {
                    return false;
                }

                Debug.Assert(destination.IsEmpty);
                destination = source;
            }
            else if (destination.IsEmpty || !GitReference.IsReferenceNameValid(destination, flags))
            {
                return false;
            }
        }

        if (destinationObject != null)
        {
            destinationObject.Source = source.ToString();
            destinationObject.Push = push;
            destinationObject.Force = force;
            destinationObject.IsPattern = isGlob;
            // A fetch refspec without a right-hand side (or with an empty one) has no destination, while a push refspec
            // without one pushes to the same name.
            destinationObject.Destination = !push && destination.IsEmpty
                ? null
                : source.SequenceEqual(destination) ? destinationObject.Source : destination.ToString();
        }

        return true;
    }

    public override string ToString()
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Expands shorthand names ("master" to "refs/heads/master" when the remote has it) and adds the result to
    /// <paramref name="destination"/>. A refspec without a destination (like "HEAD") keeps none.
    /// </summary>
    internal void DoWhatIMeanOnce(List<GitRemoteHead> references, ref GitValueList<GitRefSpec> destination)
    {
        if (this.Source == null)
        {
            throw new InvalidOperationException("GitRefSpec source was found to be null!");
        }

        string? source = null;

        if (!this.Source.StartsWith(Constants.RefsDir))
        {
            string source2 = Constants.RefsHeadsDir + this.Source;

            if (references.FindIndex(x => x.Name == source2) >= 0)
            {
                source = source2;
            }
            else
            {
                source2 = Constants.RefsTagsDir + this.Source;

                if (references.FindIndex(x => x.Name == source2) >= 0)
                {
                    source = source2;
                }
                else
                {
                    source2 = Constants.RefsDir + this.Source;

                    if (references.FindIndex(x => x.Name == source2) >= 0)
                    {
                        source = source2;
                    }
                }
            }
        }

        source ??= this.Source;

        string? dest = null;

        if (this.Destination != null && !this.Destination.StartsWith(Constants.RefsDir))
        {
            dest = (this.Destination.StartsWith("remotes/") ? Constants.RefsDir : Constants.RefsHeadsDir) + this.Destination;
        }

        dest ??= this.Destination;

        destination.Add(
            new GitRefSpec()
            {
                InputString = this.InputString,
                Source = source,
                Destination = dest,
                Force = this.Force,
                Matching = this.Matching,
                Push = this.Push,
                IsPattern = this.IsPattern
            });
    }
}