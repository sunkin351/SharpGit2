using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Index;

/// <summary>
/// Holds the lock of an index file until the index is written.
/// </summary>
/// <remarks>
/// Taking the lock first lets an operation (like a merge) make sure that nobody else writes the index while it works.
/// Disposing the writer without committing releases the lock and leaves the file alone.
/// </remarks>
internal sealed class GitIndexWriter : IDisposable
{
    // The mode of the index file, 0666 before the umask is applied
    private const UnixFileMode IndexFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
        | UnixFileMode.GroupRead | UnixFileMode.GroupWrite
        | UnixFileMode.OtherRead | UnixFileMode.OtherWrite;

    private GitIndex? index;
    private GitFileBuffer? file;

    /// <summary>
    /// Whether <see cref="Commit"/> writes the index (cleared for operations that write it themselves).
    /// </summary>
    public bool ShouldWrite { get; set; }

    /// <summary>
    /// Locks the index file.
    /// </summary>
    /// <exception cref="GitIndexLockedException">The index is already locked.</exception>
    public GitIndexWriter(GitIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);

        string path = index.Path ?? throw new GitIndexException("failed to write index: The index is in-memory only");

        try
        {
            this.file = new GitFileBuffer(path, 0, IndexFileMode);
        }
        catch (GitOSException e) when (GitFileBuffer.IsAlreadyLocked(e))
        {
            throw new GitIndexLockedException(
                "the index is locked; this might be due to a concurrent or crashed process", e);
        }

        this.index = index;
        this.ShouldWrite = true;
    }

    /// <summary>
    /// Locks the repository's index for an operation that checks out its results (merge, revert, cherry-pick, rebase).
    /// </summary>
    /// <remarks>
    /// The writer only writes the index when the caller's strategy doesn't have
    /// <see cref="GitCheckoutStrategy.DontWriteIndex"/>; that flag is then added to <paramref name="checkoutStrategy"/>
    /// so that the checkout leaves the index for <see cref="Commit"/> to write.
    /// </remarks>
    /// <exception cref="GitIndexLockedException">The index is already locked.</exception>
    public static GitIndexWriter InitializeForOperation(GitRepository repository, ref GitCheckoutStrategy checkoutStrategy)
    {
        ArgumentNullException.ThrowIfNull(repository);

        var writer = new GitIndexWriter(repository.Index)
        {
            ShouldWrite = (checkoutStrategy & GitCheckoutStrategy.DontWriteIndex) == 0
        };

        checkoutStrategy |= GitCheckoutStrategy.DontWriteIndex;

        return writer;
    }

    /// <summary>
    /// Writes the index and releases the lock.
    /// </summary>
    public void Commit()
    {
        if (!this.ShouldWrite)
        {
            return;
        }

        var target = this.index ?? throw new InvalidOperationException("The index writer was already committed.");
        var buffer = this.file!;

        byte[] checksum;

        using (var data = new ArrayPoolBufferWriter<byte>())
        {
            target.Serialize(data, out checksum);
            buffer.Write(data.WrittenSpan);
        }

        buffer.Commit();

        this.file = null;
        this.index = null;

        target.OnWritten(checksum);
    }

    /// <summary>
    /// Releases the lock if the index wasn't committed.
    /// </summary>
    public void Dispose()
    {
        this.file?.Dispose();
        this.file = null;
        this.index = null;
    }
}
