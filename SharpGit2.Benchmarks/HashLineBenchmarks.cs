using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Diagnostics.dotTrace;

using SharpGit2.Managed.Diff;

using SharpGit2Benchmarks;

namespace SharpGit2.Managed.Benchmarks;

[SimpleJob]
[DotTraceDiagnoser]
public class HashLineBenchmarks
{
    private string data = DiffBenchmarkInputs.ProjectFileBefore;
    private XDiff.PooledList<XDiff.XRecord> records = CreateRecords();

    private static XDiff.PooledList<XDiff.XRecord> CreateRecords()
    {
        var records = new XDiff.PooledList<XDiff.XRecord>();
        records.EnsureCapacity(48);
        return records;
    }

    [Benchmark]
    public void NoOptions()
    {
        XDiff.XDL.HashLines<char>(this.data, ref this.records, default);
        this.records.Clear();
    }

    [Benchmark]
    public void IgnoreCRAtEOL()
    {
        XDiff.XDL.HashLines<char>(this.data, ref this.records, XDiffFlags.IgnoreCRAtEOL);
        this.records.Clear();
    }

    [Benchmark]
    public void IgnoreWhitespace()
    {
        XDiff.XDL.HashLines<char>(this.data, ref this.records, XDiffFlags.IgnoreWhitespace);
        this.records.Clear();
    }

    [Benchmark]
    public void IgnoreWhitespaceChange()
    {
        XDiff.XDL.HashLines<char>(this.data, ref this.records, XDiffFlags.IgnoreWhitespaceChange);
        this.records.Clear();
    }

    [Benchmark]
    public void IgnoreWhitespaceAtEOL()
    {
        XDiff.XDL.HashLines<char>(this.data, ref this.records, XDiffFlags.IgnoreWhitespaceAtEOL);
        this.records.Clear();
    }
}