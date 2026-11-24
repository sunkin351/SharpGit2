namespace SharpGit2.Managed;

/// <summary>The mode of a tree entry, which says what kind of object it points to.</summary>
public enum GitFileMode
{
    /// <summary>No valid mode, as for the absent side of a change.</summary>
    Unreadable = 0,
    /// <summary>A tree, a subdirectory (<c>040000</c>).</summary>
    Tree = 0x4000,
    /// <summary>A regular file (<c>100644</c>).</summary>
    Blob = 0x81A4,
    /// <summary>An executable file (<c>100755</c>).</summary>
    BlobExecutable = 0x81ED,
    /// <summary>A symbolic link, whose blob holds the target (<c>120000</c>).</summary>
    Link = 0xA000,
    /// <summary>A submodule, pointing to a commit of another repository (<c>160000</c>).</summary>
    Commit = 0xE000
}