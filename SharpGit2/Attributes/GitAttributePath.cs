using System.Diagnostics;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Attributes;

internal ref struct GitAttributePath
{
    public ReadOnlySpan<char> FullPath;
    public ReadOnlySpan<char> RelativePath;
    public ReadOnlySpan<char> Basename;
    public bool IsDirectory;

    public GitAttributePath(string path, string? @base, bool? dirFlag)
    {
        string fullPath = PathUtilities.JoinUnrooted(path, @base, out int root);

        Debug.Assert(root >= 0);

        // Remove trailing slashes (from the relative path too, it's the end of the full path), and leading ones.
        this.FullPath = fullPath.AsSpan().TrimEnd('/');
        this.RelativePath = this.FullPath.Length > root ? this.FullPath[root..].TrimStart('/') : [];

        // The trailing component; Path.GetFileName would also split on '\\' on Windows.
        int slash = this.RelativePath.LastIndexOf('/');
        this.Basename = slash >= 0 && slash + 1 < this.RelativePath.Length ? this.RelativePath[(slash + 1)..] : this.RelativePath;

        if (dirFlag.HasValue)
        {
            this.IsDirectory = dirFlag.GetValueOrDefault();
        }
        else
        {
            this.IsDirectory = Directory.Exists(fullPath);
        }
    }
}