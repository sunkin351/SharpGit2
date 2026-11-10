namespace SharpGit2.Managed.Internal;

/// <summary>
/// The modification time, size and inode of a file, to notice when it was replaced.
/// </summary>
internal struct GitFileStamp
{
    public long ModifiedSeconds;
    public long ModifiedNanoseconds;
    public long Size;
    public ulong INode;

    public readonly bool IsEmpty => this.ModifiedSeconds == 0 && this.ModifiedNanoseconds == 0
        && this.Size == 0 && this.INode == 0;

    /// <summary>
    /// Updates the stamp from the file at <paramref name="path"/>.
    /// </summary>
    /// <returns><see langword="true"/> if the file changed since the stamp was taken.</returns>
    /// <exception cref="FileNotFoundException">The file doesn't exist.</exception>
    public bool Check(string path)
    {
        if (!FileSystemHelpers.p_stat(path, out var stat))
        {
            throw new FileNotFoundException($"Failed to stat '{path}'.", path);
        }

        if (this.ModifiedSeconds == stat.st_mtime
            && this.ModifiedNanoseconds == stat.st_mtime_nsec
            && this.Size == stat.st_size
            && this.INode == stat.st_ino)
        {
            return false;
        }

        this.ModifiedSeconds = stat.st_mtime;
        this.ModifiedNanoseconds = stat.st_mtime_nsec;
        this.Size = stat.st_size;
        this.INode = stat.st_ino;

        return true;
    }
}
