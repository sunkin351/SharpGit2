namespace SharpGit2.Managed.Config;

/// <summary>A configuration variable read from a backend.</summary>
public class GitConfigEntry
{
    /// <summary>The normalized name of the variable: the section and name in lowercase, the subsection as written.</summary>
    public string Name { get; }

    /// <summary>The value, or <see langword="null"/> for a variable without a value (<c>[section] name</c>, which reads as true).</summary>
    public string? Value { get; }

    /// <summary>The type of the backend the entry came from, such as <c>file</c>.</summary>
    public string BackendType { get; }

    /// <summary>The path of the file the entry came from (which may be an included file).</summary>
    public string OriginPath { get; }

    /// <summary>How deep in includes the entry was found: 0 for the backend's own file.</summary>
    public uint IncludeDepth { get; }

    /// <summary>The level of the backend the entry came from.</summary>
    public GitConfigLevel Level { get; }


    /// <summary>Creates an entry.</summary>
    /// <param name="name">The normalized name of the variable.</param>
    /// <param name="value">The value, or <see langword="null"/> for a variable without a value.</param>
    /// <param name="backendType">The type of the backend.</param>
    /// <param name="originPath">The path of the file the entry came from.</param>
    /// <param name="includeDepth">How deep in includes the entry was found.</param>
    /// <param name="level">The level of the backend.</param>
    protected GitConfigEntry(
        string name,
        string? value,
        string backendType,
        string originPath,
        uint includeDepth,
        GitConfigLevel level)
    {
        this.Name = name;
        this.Value = value;
        this.BackendType = backendType;
        this.OriginPath = originPath;
        this.IncludeDepth = includeDepth;
        this.Level = level;
    }
}