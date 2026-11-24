using System.Buffers;
using System.IO.MemoryMappedFiles;

namespace SharpGit2.Managed.ReferenceDB.RefTable;

/// <summary>
/// A seekable, readable source of table bytes. The memory handed out by <see cref="Read"/> stays valid
/// until the source is disposed.
/// </summary>
internal abstract class ReftableBlockSource : IDisposable
{
    /// <summary>The total length of the underlying resource.</summary>
    public abstract long Size { get; }

    /// <summary>Reads <paramref name="size"/> bytes at <paramref name="offset"/>; reading beyond the end is an error.</summary>
    public abstract ReadOnlyMemory<byte> Read(long offset, int size);

    /// <summary>Releases the underlying resource.</summary>
    public abstract void Dispose();

    /// <summary>An in-memory source.</summary>
    public static ReftableBlockSource FromMemory(ReadOnlyMemory<byte> data) => new MemorySource(data);

    /// <summary>Maps a file into memory.</summary>
    /// <exception cref="ReftableException"><see cref="ReftableError.NotExist"/> when the file doesn't exist.</exception>
    public static ReftableBlockSource FromFile(string path)
    {
        FileStream stream;

        try
        {
            // Sharing deletion lets a compacting process remove the table while it is mapped here, also on Windows
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new ReftableException(ReftableError.NotExist, $"reftable '{path}' does not exist", e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ReftableException(ReftableError.IO, $"cannot open reftable '{path}'", e);
        }

        try
        {
            long size = stream.Length;

            // Nothing to map; the table then reports the format error
            if (size == 0)
            {
                stream.Dispose();
                return new MemorySource(ReadOnlyMemory<byte>.Empty);
            }

            return new MappedFileSource(stream, size);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            stream.Dispose();
            throw new ReftableException(ReftableError.IO, $"cannot map reftable '{path}'", e);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private sealed class MemorySource(ReadOnlyMemory<byte> data) : ReftableBlockSource
    {
        public override long Size => data.Length;

        public override ReadOnlyMemory<byte> Read(long offset, int size) => data.Slice(checked((int)offset), size);

        public override void Dispose()
        {
        }
    }

    // The whole file is mapped read-only
    private sealed unsafe class MappedFileSource : ReftableBlockSource
    {
        private readonly MemoryMappedFile file;
        private readonly MemoryMappedViewAccessor view;
        private readonly PointerMemoryManager memory;
        private bool disposed;

        public MappedFileSource(FileStream stream, long size)
        {
            if (size > int.MaxValue)
            {
                throw new ReftableException(ReftableError.IO, "reftables of 2 GiB or more are not supported");
            }

            this.file = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: false);

            try
            {
                this.view = this.file.CreateViewAccessor(0, size, MemoryMappedFileAccess.Read);

                byte* pointer = null;
                this.view.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);
                this.memory = new PointerMemoryManager(pointer + this.view.PointerOffset, (int)size);
            }
            catch
            {
                this.view?.Dispose();
                this.file.Dispose();
                throw;
            }

            this.Size = size;
        }

        public override long Size { get; }

        public override ReadOnlyMemory<byte> Read(long offset, int size)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            return this.memory.Memory.Slice(checked((int)offset), size);
        }

        // Unmaps the file's memory
        public override void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            this.view.SafeMemoryMappedViewHandle.ReleasePointer();
            this.view.Dispose();
            this.file.Dispose();
        }
    }

    private sealed unsafe class PointerMemoryManager(byte* pointer, int length) : MemoryManager<byte>
    {
        public override Span<byte> GetSpan() => new(pointer, length);

        public override MemoryHandle Pin(int elementIndex = 0) => new(pointer + elementIndex);

        public override void Unpin()
        {
        }

        protected override void Dispose(bool disposing)
        {
        }
    }
}
