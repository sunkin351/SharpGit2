namespace SharpGit2.Managed.Attributes;

/// <summary>
/// A pattern and the attributes it sets. Ignore rules only use the pattern.
/// </summary>
internal struct GitAttributeRule
{
    public GitAttributeFNMatch Match;

    /// <summary>
    /// The assignments, sorted by name hash, at most one per name.
    /// <see langword="null"/> for ignore rules.
    /// </summary>
    public List<GitAttributeAssignment>? Assigns;

    /// <summary>
    /// A negative pattern matches the paths its pattern doesn't.
    /// </summary>
    internal readonly bool IsMatch(in GitAttributePath path)
    {
        return this.Match.IsMatch(in path) ^ ((this.Match.Flags & GitAttributeFNMatchFlags.Negate) != 0);
    }

    /// <summary>
    /// Finds the assignment of one attribute name in the rule.
    /// </summary>
    public readonly GitAttributeAssignment? LookupAssignment(string name)
    {
        return this.Assigns is { } assigns && FindAssignment(assigns, GitAttributeAssignment.HashName(name), name, out int position)
            ? assigns[position]
            : null;
    }

    internal static bool FindAssignment(List<GitAttributeAssignment> assigns, uint hash, string name, out int position)
    {
        int low = 0, high = assigns.Count;

        while (low < high)
        {
            int mid = (int)((uint)(low + high) >> 1);
            int comparison = GitAttributeAssignment.Compare(hash, name, assigns[mid]);

            if (comparison > 0)
            {
                low = mid + 1;
            }
            else if (comparison < 0)
            {
                high = mid;
            }
            else
            {
                position = mid;
                return true;
            }
        }

        position = low;
        return false;
    }

    /// <summary>
    /// Inserts an assignment in sorted order. A later assignment of a name replaces the earlier one.
    /// </summary>
    private static void InsertSorted(List<GitAttributeAssignment> assigns, GitAttributeAssignment assign)
    {
        if (FindAssignment(assigns, assign.NameHash, assign.Name, out int position))
        {
            assigns[position] = assign;
        }
        else
        {
            assigns.Insert(position, assign);
        }
    }

    /// <summary>
    /// Parses the assignments to the end of the line, and moves <paramref name="input"/> to the next line.
    /// </summary>
    /// <param name="repo">When given, its macros are expanded.</param>
    /// <returns><see langword="false"/> if there are no assignments.</returns>
    /// <param name="input">The text to parse, starting after the pattern.</param>
    /// <param name="assigns">Receives the assignments, sorted by name.</param>
    public static bool TryParseAssignments(ref ReadOnlySpan<char> input, GitRepository? repo, List<GitAttributeAssignment> assigns)
    {
        var scan = input;

        while (!scan.IsEmpty && scan[0] != '\n')
        {
            // Skip leading blanks
            while (!scan.IsEmpty && Utilities.IsSpace(scan[0]) && scan[0] != '\n')
            {
                scan = scan[1..];
            }

            // Comments might come after blanks; and a line can end in blanks
            if (scan.IsEmpty || scan[0] == '\n')
            {
                break;
            }

            string value = Constants.attribute_internal_true;

            // Look for magic name prefixes
            if (scan[0] == '-')
            {
                value = Constants.attribute_internal_false;
                scan = scan[1..];
            }
            else if (scan[0] == '!')
            {
                // The explicit unspecified state
                value = Constants.attribute_internal_unset;
                scan = scan[1..];
            }
            else if (scan[0] == '#')
            {
                // A comment to the end of the line
                break;
            }

            // Find the name
            int nameLength = 0;

            while (nameLength < scan.Length && !Utilities.IsSpace(scan[nameLength]) && scan[nameLength] != '=')
            {
                nameLength++;
            }

            if (nameLength == 0)
            {
                // A lone prefix (" - "), a leading '=' ("=foo") or the end of the buffer: skip to whitespace
                while (!scan.IsEmpty && !Utilities.IsSpace(scan[0]))
                {
                    scan = scan[1..];
                }

                continue;
            }

            string name = scan[..nameLength].ToString();
            scan = scan[nameLength..];

            // An equals sign introduces the value
            if (!scan.IsEmpty && scan[0] == '=')
            {
                scan = scan[1..];

                int valueLength = 0;

                while (valueLength < scan.Length && !Utilities.IsSpace(scan[valueLength]))
                {
                    valueLength++;
                }

                if (valueLength > 0)
                {
                    value = scan[..valueLength].ToString();
                }

                scan = scan[valueLength..];
            }

            // Expand macros (given a repository with a macro cache)
            if (repo != null && ReferenceEquals(value, Constants.attribute_internal_true)
                && repo.AttributeCache.LookupMacro(name) is { Assigns: { } macroAssigns })
            {
                foreach (var macroAssign in macroAssigns)
                {
                    InsertSorted(assigns, macroAssign);
                }
            }

            InsertSorted(assigns, new GitAttributeAssignment(name, value));
        }

        input = GitAttributeFNMatch.NextLine(scan);

        return assigns.Count > 0;
    }
}
