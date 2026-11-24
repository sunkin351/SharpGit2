namespace SharpGit2.Benchmarks;

using System;
using System.IO;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using Microsoft.Win32.SafeHandles;

using Mono.Unix;
using Mono.Unix.Native;

[SimpleJob]
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[Config(typeof(UnixOnlyConfig))]
public class FileBenchmarks
{
    private string fileName;
    private SafeFileHandle fileHandle;
    private DateTime fileTime;
    private Timespec[] fileTimespecs;

    [GlobalSetup]
    public void Setup()
    {
        this.fileName = Path.Combine(Path.GetTempPath(), $"test.{Guid.NewGuid():N}.txt");
        File.WriteAllText(this.fileName, "This is a test file for benchmarking file API's.");

        this.fileHandle = File.OpenHandle(this.fileName);
        this.fileTime = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        // Converted up front, as the managed APIs don't do this conversion on top of their syscall costs in a comparable way.
        var (seconds, milliseconds) = Math.DivRem(new DateTimeOffset(this.fileTime).ToUnixTimeMilliseconds(), 1000);
        var time = new Timespec() { tv_sec = seconds, tv_nsec = milliseconds * 1_000_000 };

        this.fileTimespecs = [time, time];

        if (!OperatingSystem.IsWindows())
        {
            this.ValidateUnixSyscalls();
        }
    }

    // The syscall return values are ignored in the benchmarks, so make sure that they work, and have the right effect,
    // as a call that fails early would otherwise just look very fast in the results.
    private void ValidateUnixSyscalls()
    {
        if (Syscall.utimensat(Syscall.AT_FDCWD, this.fileName, this.fileTimespecs, default) != 0)
        {
            UnixMarshal.ThrowExceptionForLastError();
        }

        if (File.GetLastWriteTimeUtc(this.fileName) != this.fileTime || File.GetLastAccessTimeUtc(this.fileName) != this.fileTime)
        {
            throw new InvalidOperationException("utimensat() with explicit times did not set both timestamps!");
        }

        if (Syscall.utimensat(Syscall.AT_FDCWD, this.fileName, null, default) != 0)
        {
            UnixMarshal.ThrowExceptionForLastError();
        }

        if (File.GetLastWriteTimeUtc(this.fileName) <= this.fileTime || File.GetLastAccessTimeUtc(this.fileName) <= this.fileTime)
        {
            throw new InvalidOperationException("utimensat() with null times did not set both timestamps to the current time!");
        }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        this.fileHandle.Dispose();
        this.fileHandle = null;
        File.Delete(this.fileName);
    }

    //[Benchmark]
    //[BenchmarkCategory("Unrelated")]
    public string GetFullPath()
    {
        return Path.GetFullPath(this.fileName);
    }

    //[Benchmark(Baseline = true)]
    //[BenchmarkCategory("GetLastWriteTime")]
    public DateTime GetFileWriteTime_FilePath()
    {
        return File.GetLastWriteTimeUtc(this.fileName);
    }

    //[Benchmark]
    //[BenchmarkCategory("GetLastWriteTime")]
    public DateTime GetFileWriteTime_FileHandle()
    {
        return File.GetLastWriteTimeUtc(this.fileHandle);
    }

    //[Benchmark]
    //[BenchmarkCategory("GetLastWriteTime")]
    public DateTime GetFileWriteTime_WithOpeningHandle()
    {
        using var handle = File.OpenHandle(this.fileName);

        return File.GetLastWriteTimeUtc(handle);
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("SetLastWriteTime")]
    public void SetFileWriteTime_FilePath()
    {
        File.SetLastWriteTimeUtc(this.fileName, this.fileTime);
    }

    [Benchmark]
    [BenchmarkCategory("SetLastWriteTime")]
    public void SetFileWriteTime_FileHandle()
    {
        File.SetLastWriteTimeUtc(this.fileHandle, this.fileTime);
    }

    [Benchmark]
    [BenchmarkCategory("SetLastWriteTime")]
    public void SetFileWriteTime_WithOpeningHandle()
    {
        using var handle = File.OpenHandle(this.fileName);

        File.SetLastWriteTimeUtc(handle, this.fileTime);
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("SetLastWriteAndAccessTime")]
    public void SetFileWriteAndAccessTime_FilePath()
    {
        File.SetLastWriteTimeUtc(this.fileName, this.fileTime);
        File.SetLastAccessTimeUtc(this.fileName, this.fileTime);
    }

    [Benchmark]
    [BenchmarkCategory("SetLastWriteAndAccessTime")]
    public void SetFileWriteAndAccessTime_FileHandle()
    {
        File.SetLastWriteTimeUtc(this.fileHandle, this.fileTime);
        File.SetLastAccessTimeUtc(this.fileHandle, this.fileTime);
    }

    [Benchmark]
    [BenchmarkCategory("SetLastWriteAndAccessTime")]
    public void SetFileWriteAndAccessTime_WithOpeningHandle()
    {
        using var handle = File.OpenHandle(this.fileName);

        File.SetLastWriteTimeUtc(handle, this.fileTime);
        File.SetLastAccessTimeUtc(handle, this.fileTime);
    }

    [Benchmark]
    [BenchmarkCategory("SetLastWriteAndAccessTime")]
    [UnixOnly]
    public void SetFileWriteAndAccessTime_UnixSyscall()
    {
        Syscall.utimensat(Syscall.AT_FDCWD, this.fileName, this.fileTimespecs, default);
    }

    // What Freshen() actually needs: both timestamps set to the current time, in a single syscall.
    [Benchmark]
    [BenchmarkCategory("SetLastWriteAndAccessTime")]
    [UnixOnly]
    public void SetFileWriteAndAccessTime_UnixSyscall_Now()
    {
        Syscall.utimensat(Syscall.AT_FDCWD, this.fileName, null, default);
    }
}
