using System.Diagnostics;
using System.IO.MemoryMappedFiles;

namespace SharpGit2.Managed.ObjectDB.Backends.Pack;

file static class MWindowStatics
{
    public static long DefaultWindowSize => nint.Size >= 8 ? 1 * 1024 * 1024 * 1024 : 32 * 1024 * 1024;
    public static long DefaultMappedLimit => (nint.Size >= 8 ? 8192L : 256L) * 1024 * 1024;
    public const long DefaultFileLimit = 0; // Unlimited

    public static long WindowSize = DefaultWindowSize;
    public static long MappedLimit = DefaultMappedLimit;
    public static long FileLimit = DefaultFileLimit;
    public static readonly Lock Lock = new();

    public static readonly GitMWindowCtl MemCtl = new();

    public static readonly Dictionary<string, GitPackFile> PackCache = new();
}

internal sealed class GitMWindow : IDisposable
{
    internal const int LRU = -1;
    internal const int MRU = 1;

    public GitMWindow? Next;
    public MemoryMappedViewAccessor WindowMap;
    public long Offset;
    public long LastUsed;
    public int InUseCount;

    public bool Contains(long offset, long extra)
    {
        long windowOffset = this.Offset;
        return windowOffset <= offset && offset + extra <= windowOffset + this.WindowMap.Capacity;
    }

    public void Dispose()
    {
        this.WindowMap.Dispose();
    }

    public static GitPackFile? GetPack(string path, GitObjectIDType oidType)
    {
        string packName = GitPackFile.Name(path);

        lock (MWindowStatics.Lock)
        {
            if (MWindowStatics.PackCache.TryGetValue(packName, out var pack))
            {
                Interlocked.Increment(ref pack.RefCount);
                return pack;
            }

            pack = new GitPackFile(path, oidType)
            {
                RefCount = 1
            };

            MWindowStatics.PackCache.Add(packName, pack);
            return pack;
        }
    }

    internal static void CloseLRUWindowLocked()
    {
        GitMWindow? lruWindow = null, lruLast = null;
        GitMWindowFile? file = null;
        var ctl = MWindowStatics.MemCtl;

        foreach (var currentFile in ctl.WindowFiles)
        {
            if (currentFile.ScanRecentlyUsed(ref lruWindow, out lruLast, false, LRU))
            {
                file = currentFile;
            }
        }

        if (lruWindow == null)
        {
            throw new GitOSException("Failed to close memory window; Couldn't find LRU");
        }

        ctl.Mapped -= lruWindow.WindowMap.Capacity;
        lruWindow.WindowMap.Dispose();

        if (lruLast != null)
        {
            lruLast.Next = lruWindow.Next;
        }
        else
        {
            Debug.Assert(file != null);
            file.Windows = lruWindow.Next;
        }

        ctl.OpenWindows -= 1;
    }

    internal static GitMWindowFile FindLruFileLocked()
    {
        var ctl = MWindowStatics.MemCtl;
        GitMWindow? lruWindow = null, lruLast = null;
        GitMWindowFile? lruFile = null;

        foreach (var currentFile in ctl.WindowFiles)
        {
            GitMWindow? mruWindow = null;
            if (!currentFile.ScanRecentlyUsed(ref mruWindow, out _, true, MRU))
            {
                continue;
            }

            if (lruWindow == null || lruWindow.LastUsed > mruWindow!.LastUsed)
            {
                lruWindow = mruWindow;
                lruFile = currentFile;
            }
        }

        if (lruFile == null)
        {
            throw new GitOSException("Failed to close memory window; Couldn't find LRU");
        }

        return lruFile;
    }

    internal static GitMWindow CreateWindowLocked(MemoryMappedFile file, long size, long offset)
    {
        var ctl = MWindowStatics.MemCtl;
        long align = MWindowStatics.WindowSize / 2;

        var window = new GitMWindow();

        long len = Math.Min(size - (window.Offset = offset / align * align), MWindowStatics.WindowSize);

        ctl.Mapped += len;

        while (ctl.Mapped > MWindowStatics.MappedLimit)
        {
            // Potential for exceptions. The original implementation
            // ignored all errors that came from this function. We are not.
            // We need to be mindful in case this results in a difference in behavior.
            CloseLRUWindowLocked();
        }

        // Apparently there's a potential for this to fail due to address range fragmentation,
        // even if we are under our set limit. Keep an eye on this, though we shouldn't expect this
        // to fail on 64-bit platforms because of this particular reason. 32-bit platforms are out of support,
        // so I will not be supporting 32-bit systems here either.
        window.WindowMap = file.CreateViewAccessor(window.Offset, len, MemoryMappedFileAccess.Read);

        ctl.MMapCalls += 1;
        ctl.OpenWindows += 1;

        if (ctl.Mapped > ctl.PeakMapped)
        {
            ctl.PeakMapped = ctl.Mapped;
        }

        if (ctl.OpenWindows > ctl.PeakOpenWindows)
        {
            ctl.PeakOpenWindows = ctl.OpenWindows;
        }

        return window;
    }

    public static void Close(ref GitMWindow? currentWindow)
    {
        if (currentWindow is { } window)
        {
            Interlocked.Decrement(ref window.InUseCount);
            currentWindow = null;
        }
    }
}

internal sealed class GitMWindowFile
{
    internal readonly Lock Lock = new();
    internal GitMWindow? Windows;
    internal MemoryMappedFile? File;
    internal long Size;

    public void FreeAll()
    {
        lock (MWindowStatics.Lock)
        {
            this.FreeAllLocked();
        }
    }

    public MemoryMappedViewAccessor Open(ref GitMWindow? cursor, long offset, long extra, out uint left)
    {
        var ctl = MWindowStatics.MemCtl;
        var w = cursor;

        lock (MWindowStatics.Lock)
        {
            if (w == null || !w.Contains(offset, extra))
            {
                if (w != null)
                {
                    Interlocked.Decrement(ref w.InUseCount);
                }

                for (w = this.Windows; w != null; w = w.Next)
                {
                    if (w.Contains(offset, extra))
                    {
                        break;
                    }
                }

                if (w == null)
                {
                    w = GitMWindow.CreateWindowLocked(this.File, offset, extra);
                    w.Next = this.Windows;
                    this.Windows = w;
                }
            }

            if (w != cursor)
            {
                w.LastUsed = ctl.UsedCtr++;
                Interlocked.Increment(ref w.InUseCount);
                cursor = w;
            }

            offset -= w.Offset;
            left = checked((uint)(w.WindowMap.Capacity - offset));
            return w.WindowMap;
        }
    }

    public void Register()
    {
        throw new NotImplementedException();
    }

    public void Deregister()
    {
        throw new NotImplementedException();
    }

    private void FreeAllLocked()
    {
        var ctl = MWindowStatics.MemCtl;

        ctl.WindowFiles.Remove(this);

        var window = this.Windows;
        this.Windows = null;

        while (window != null)
        {
            Debug.Assert(window.InUseCount == 0);

            ctl.Mapped -= window.WindowMap.Capacity;
            ctl.OpenWindows -= 1;
            window.WindowMap.Dispose();

            window = window.Next;
        }
    }

    internal bool ScanRecentlyUsed(ref GitMWindow? window, out GitMWindow? last, bool onlyUnused, int comparisonSign)
    {
        GitMWindow? lruWindow = window, lruLast = null;
        last = lruWindow;
        bool found = false;

        for (GitMWindow? wlast = null, w = this.Windows; w != null; wlast = w, w = w.Next)
        {
            if (w.InUseCount != 0)
            {
                if (onlyUnused)
                {
                    return false;
                }

                continue;
            }

            if (lruWindow == null || comparisonSign * w.LastUsed > lruWindow.LastUsed)
            {
                lruWindow = w;
                lruLast = wlast;
                found = true;
            }
        }

        if (!found)
        {
            return false;
        }

        window = lruWindow;
        last = lruLast;
        return true;
    }
}

internal sealed class GitMWindowCtl
{
    internal long Mapped;
    internal uint OpenWindows;
    internal uint MMapCalls;
    internal uint PeakOpenWindows;
    internal long PeakMapped;
    internal long UsedCtr;
    internal List<GitMWindowFile> WindowFiles;
}

internal sealed partial class GitPackFile
{
    public partial void PutPack()
    {
        GitPackFile? packToDelete = null;
        lock (MWindowStatics.Lock)
        {
            Debug.Assert(MWindowStatics.PackCache.ContainsKey(this.PackName));

            if (Interlocked.Decrement(ref this.RefCount) == 0)
            {
                MWindowStatics.PackCache.Remove(this.PackName);
                packToDelete = this;
            }
        }

        packToDelete?.Free(false);
    }
}