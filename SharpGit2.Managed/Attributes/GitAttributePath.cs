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

        this.FullPath = fullPath.AsSpan().TrimEnd('/');
        this.RelativePath = fullPath.AsSpan(root).TrimStart('/');
        this.Basename = Path.GetFileName(this.RelativePath);
        if (this.Basename.IsEmpty)
        {
            this.Basename = this.RelativePath;
        }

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