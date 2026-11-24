namespace SharpGit2.Benchmarks.LibGit2.Native;

public unsafe struct GitConfigEntry
{
    /// <summary>Name of the configuration entry (normalized)</summary>
    public byte* Name;
    /// <summary>Literal (string) value of the entry</summary>
    public byte* Value;
    /// <summary>The type of backend that this entry exists in (eg, "file")</summary>
    public byte* BackendType;
    /// <summary>The path to the origin of this entry. For config files, this is the path to the file.</summary>
    public byte* OriginPath;
    /// <summary>Depth of includes where this variable was found</summary>
    public uint IncludeDepth;
    /// <summary>Configuration level for the file this was found in</summary>
    public GitConfigLevel Level;
    /// <summary>Free function for this entry; for internal purposes. Use <c>git_config_entry_free</c>.</summary>
    public delegate* unmanaged[Cdecl]<GitConfigEntry*, void> Free;
}
