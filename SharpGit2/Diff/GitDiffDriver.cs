using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

using SharpGit2.Managed.Config;

namespace SharpGit2.Managed.Diff;

/// <summary>
/// How to diff one kind of file: whether it's binary, and which lines name the function a hunk is in.
/// </summary>
/// <remarks>
/// A file's driver comes from its <c>diff</c> attribute: unset is the automatic driver, <c>-diff</c> is binary,
/// <c>diff</c> is text, and <c>diff=name</c> is the <c>diff.name.*</c> configuration or a built-in driver (like
/// <c>csharp</c> or <c>python</c>). The drivers are cached per repository.
/// <para/>
/// The patterns are matched as PCRE2 does in 8-bit mode: on the raw bytes of a line (decoded as Latin-1, so each
/// byte is one character), with POSIX bracket classes (<c>[[:alpha:]]</c>, ...) meaning their ASCII sets.
/// </remarks>
internal sealed class GitDiffDriver
{
    private enum DriverType
    {
        Auto = 0,
        Binary = 1,
        Text = 2,
        PatternList = 3
    }

    private readonly record struct Pattern(Regex Regex, bool Negate);

    // The combination of the two force flags
    private const GitDiffOptionFlags ForceDiffable = GitDiffOptionFlags.ForceText | GitDiffOptionFlags.ForceBinary;

    public static readonly GitDiffDriver Auto = new("", DriverType.Auto, 0);
    public static readonly GitDiffDriver Binary = new("", DriverType.Binary, GitDiffOptionFlags.ForceBinary);
    public static readonly GitDiffDriver Text = new("", DriverType.Text, GitDiffOptionFlags.ForceText);

    // The driver registry: one per repository
    private static readonly ConditionalWeakTable<GitRepository, ConcurrentDictionary<string, GitDiffDriver>> Registries = new();

    private readonly List<Pattern> functionPatterns = [];
    private DriverType type;
    private GitDiffOptionFlags binaryFlags;

    private GitDiffDriver(string name, DriverType type, GitDiffOptionFlags binaryFlags)
    {
        this.Name = name;
        this.type = type;
        this.binaryFlags = binaryFlags;
    }

    public string Name { get; }

    /// <summary>The word pattern (<c>diff.name.wordRegex</c>). It's compiled, but never used.</summary>
    public Regex? WordPattern { get; private set; }

    // Other flags are never set (diff.<driver>.algorithm isn't read)
    private static GitDiffOptionFlags OtherFlags => 0;

    /// <summary>
    /// The driver of <paramref name="path"/>, from its <c>diff</c> attribute.
    /// </summary>
    public static GitDiffDriver Lookup(GitRepository? repository, string? path)
    {
        if (repository == null || string.IsNullOrEmpty(path))
        {
            return Auto;
        }

        var value = repository.GetAttribute(path, "diff");

        if (value.IsUnspecified)
        {
            return Auto;
        }

        if (value.IsFalse)
        {
            return Binary;
        }

        if (value.IsTrue)
        {
            return Text;
        }

        // Otherwise, build the driver from the configuration
        return Load(repository, value.String!) ?? Auto;
    }

    /// <summary>
    /// Forgets the cached drivers of <paramref name="repository"/>.
    /// </summary>
    internal static void ClearRegistry(GitRepository repository)
    {
        Registries.Remove(repository);
    }

    /// <summary>
    /// A driver from <c>diff.&lt;name&gt;.*</c> configuration, or a built-in one.
    /// </summary>
    private static GitDiffDriver? Load(GitRepository repository, string name)
    {
        var registry = Registries.GetOrCreateValue(repository);

        if (registry.TryGetValue(name, out var cached))
        {
            return cached;
        }

        var driver = new GitDiffDriver(name, DriverType.Auto, 0);
        bool found = false;

        GitConfig config;

        try
        {
            config = repository.Config.CreateSnapshot();
        }
        catch (GitException)
        {
            // Without a configuration, use the built-in driver (if any)
            return Builtin(registry, name);
        }

        using (config)
        {
            // A boolean read with -1 as the default: an unset or invalid value (like "auto") is neither
            switch (GetBoolOrDefault(config, $"diff.{name}.binary"))
            {
                case true:
                    // diff.<driver>.binary is true: just use the binary driver
                    return Binary;
                case false:
                    // With diff.<driver>.binary set to false, binary checks are off, but function patterns may still apply
                    driver.binaryFlags = GitDiffOptionFlags.ForceText;
                    found = true;
                    break;
            }

            foreach (var entry in config.EnumerateMultiVar($"diff.{name}.xfuncname"))
            {
                driver.AddPatterns(entry.Value ?? "", ignoreCase: false);
            }

            foreach (var entry in config.EnumerateMultiVar($"diff.{name}.funcname"))
            {
                driver.AddPatterns(entry.Value ?? "", ignoreCase: false);
            }

            // With any patterns, the driver uses them to find function lines
            if (driver.functionPatterns.Count > 0)
            {
                driver.type = DriverType.PatternList;
                found = true;
            }

            if (config.TryGetEntry($"diff.{name}.wordregex", out var wordEntry) && wordEntry.Value != null)
            {
                // A bad word pattern is an error (unlike bad function patterns, which are skipped)
                driver.WordPattern = Compile(wordEntry.Value, ignoreCase: false);
                found = true;
            }
        }

        // Without any configuration, fall back on a built-in driver, or the automatic one
        if (!found)
        {
            return Builtin(registry, name);
        }

        registry[driver.Name] = driver;
        return driver;
    }

    private static bool? GetBoolOrDefault(GitConfig config, string name)
    {
        if (!config.TryGetEntry(name, out var entry))
        {
            return null;
        }

        // A variable without a value is true
        if (entry.Value == null)
        {
            return true;
        }

        return GitConfig.TryParseBoolean(entry.Value, out bool value) ? value : null;
    }

    /// <summary>
    /// A built-in driver (the name is case-insensitive).
    /// </summary>
    private static GitDiffDriver? Builtin(ConcurrentDictionary<string, GitDiffDriver> registry, string name)
    {
        var definition = GitUserDiff.Find(name);

        if (definition == null)
        {
            return null;
        }

        var driver = new GitDiffDriver(definition.Name, DriverType.PatternList, 0);

        driver.AddPatterns(definition.FunctionPatterns, definition.IgnoreCase);
        driver.WordPattern = Compile(definition.WordPattern, definition.IgnoreCase);

        registry[driver.Name] = driver;
        return driver;
    }

    /// <summary>
    /// Adds newline-separated patterns, each negated by a leading <c>!</c>. Bad patterns are skipped.
    /// </summary>
    private void AddPatterns(string patterns, bool ignoreCase)
    {
        foreach (string line in patterns.Split('\n'))
        {
            bool negate = line.StartsWith('!');
            string pattern = negate ? line[1..] : line;

            try
            {
                this.functionPatterns.Add(new Pattern(Compile(pattern, ignoreCase), negate));
            }
            catch (ArgumentException)
            {
                // Bad patterns are ignored
            }
        }
    }

    /// <summary>
    /// Compiles a pattern the way PCRE2 does: the POSIX bracket classes become their ASCII sets.
    /// </summary>
    internal static Regex Compile(string pattern, bool ignoreCase)
    {
        var options = RegexOptions.CultureInvariant;

        if (ignoreCase)
        {
            options |= RegexOptions.IgnoreCase;
        }

        return new Regex(TranslatePosixClasses(pattern), options);
    }

    /// <summary>
    /// Rewrites the bracket expressions of <paramref name="pattern"/> for .NET: <c>[:name:]</c> classes become ASCII
    /// ranges (PCRE2 without UCP), and a <c>]</c> right after the opening bracket is escaped.
    /// </summary>
    internal static string TranslatePosixClasses(string pattern)
    {
        if (!pattern.Contains('['))
        {
            return pattern;
        }

        var result = new StringBuilder(pattern.Length + 16);
        int i = 0;

        while (i < pattern.Length)
        {
            char c = pattern[i];

            if (c == '\\' && i + 1 < pattern.Length)
            {
                result.Append(c).Append(pattern[i + 1]);
                i += 2;
                continue;
            }

            if (c != '[')
            {
                result.Append(c);
                i++;
                continue;
            }

            // A bracket expression
            result.Append('[');
            i++;

            if (i < pattern.Length && pattern[i] == '^')
            {
                result.Append('^');
                i++;
            }

            // A leading ']' is a literal
            if (i < pattern.Length && pattern[i] == ']')
            {
                result.Append(@"\]");
                i++;
            }

            while (i < pattern.Length && pattern[i] != ']')
            {
                if (pattern[i] == '\\' && i + 1 < pattern.Length)
                {
                    result.Append(pattern, i, 2);
                    i += 2;
                }
                else if (pattern[i] == '[' && i + 1 < pattern.Length && pattern[i + 1] == ':'
                    && pattern.IndexOf(":]", i + 2, StringComparison.Ordinal) is int end and >= 0
                    && PosixClass(pattern.AsSpan(i + 2, end - i - 2)) is { } set)
                {
                    result.Append(set);
                    i = end + 2;
                }
                else if (pattern[i] == '[')
                {
                    // A literal '[' in a class
                    result.Append(@"\[");
                    i++;
                }
                else
                {
                    result.Append(pattern[i]);
                    i++;
                }
            }

            if (i < pattern.Length)
            {
                result.Append(']');
                i++;
            }
        }

        return result.ToString();
    }

    // The ASCII sets of the POSIX classes, for inside a .NET character class
    private static string? PosixClass(ReadOnlySpan<char> name) => name switch
    {
        "alpha" => "a-zA-Z",
        "digit" => "0-9",
        "alnum" => "a-zA-Z0-9",
        "upper" => "A-Z",
        "lower" => "a-z",
        "space" => @"\t\n\v\f\r ",
        "blank" => @" \t",
        "xdigit" => "0-9A-Fa-f",
        "punct" => @"!-/:-@\[-`{-~",
        "cntrl" => @"\x00-\x1f\x7f",
        "print" => @"\x20-\x7e",
        "graph" => @"\x21-\x7e",
        "word" => "a-zA-Z0-9_",
        _ => null
    };

    /// <summary>
    /// The option flags this driver forces on.
    /// </summary>
    public GitDiffOptionFlags UpdateOptions(GitDiffOptionFlags flags)
    {
        if ((flags & ForceDiffable) == 0)
        {
            flags |= this.binaryFlags;
        }

        return flags | OtherFlags;
    }

    // The number of bytes that are checked for a NUL byte
    private const int BytesToCheckNul = 8000;

    /// <summary>
    /// Whether the start of the content has a NUL byte, like core git.
    /// </summary>
    public static bool ContentIsBinary(ReadOnlySpan<byte> content)
    {
        return content[..Math.Min(content.Length, BytesToCheckNul)].Contains((byte)0);
    }

    /// <summary>
    /// Whether <paramref name="line"/> names a function, and the name to put in the hunk header.
    /// </summary>
    public bool FindFunction(ReadOnlySpan<byte> line, Span<byte> buffer, out int written)
    {
        written = 0;

        // The match runs on a C string: it ends at the first NUL
        int nul = line.IndexOf((byte)0);

        if (nul >= 0 && this.type == DriverType.PatternList)
        {
            line = line[..nul];
        }

        line = RightTrim(line);

        if (line.IsEmpty)
        {
            return false;
        }

        if (this.type == DriverType.PatternList)
        {
            if (!this.MatchPattern(ref line))
            {
                return false;
            }
        }
        else
        {
            byte first = line[0];

            if (!char.IsAsciiLetter((char)first) && first is not (byte)'_' and not (byte)'$')
            {
                return false;
            }
        }

        written = Math.Min(buffer.Length, line.Length);
        line[..written].CopyTo(buffer);
        return true;
    }

    private bool MatchPattern(ref ReadOnlySpan<byte> line)
    {
        string text = Encoding.Latin1.GetString(line);

        foreach (var pattern in this.functionPatterns)
        {
            var match = pattern.Regex.Match(text);

            if (!match.Success)
            {
                continue;
            }

            if (pattern.Negate)
            {
                return false;
            }

            // Use the first group, when it took part, to trim the line
            var group = match.Groups.Count > 1 && match.Groups[1].Success ? match.Groups[1] : (Capture)match;

            line = RightTrim(line.Slice(group.Index, group.Length));
            return true;
        }

        return false;
    }

    private static ReadOnlySpan<byte> RightTrim(ReadOnlySpan<byte> line)
    {
        int end = line.Length;

        while (end > 0 && line[end - 1] is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\v' or (byte)'\f' or (byte)'\r')
        {
            end--;
        }

        return line[..end];
    }
}
