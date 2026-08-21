using System;
using System.Collections.Generic;
using System.Text.Unicode;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using SharpGit2.Managed;

namespace SharpGit2Benchmarks;

[SimpleJob, DisassemblyDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
//[AllCategoriesFilter("equality")]
public class GitObjectIDBenchmarks
{
    private GitObjectID id0 = default;
    private GitObjectID id1 = default;
    private GitObjectID id2 = default;

    private char[] _hexString = new char[GitObjectID.MaxHexSize];
    private byte[] _hexByteString = new byte[GitObjectID.MaxHexSize + 1];

    [GlobalSetup]
    public void Setup()
    {
        Random.Shared.GetHexString(this._hexString, true);
        Utf8.FromUtf16(this._hexString, this._hexByteString, out _, out _);

        this.id0 = GitObjectID.Parse(this._hexString, GitObjectIDType.SHA256);
        this.id1 = this.id0;
        this.id2 = GitObjectID.Parse(Random.Shared.GetHexString(this._hexString.Length), GitObjectIDType.SHA256);
    }

    [Benchmark, BenchmarkCategory("Misc")]
    public bool IsZero()
    {
        return this.id0.IsZero;
    }

    public static IEnumerable<int> PrefixLengths => [4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 20, 24, 28, 29, 32, 33, 40];

    [Benchmark, BenchmarkCategory("CopyPrefix")]
    [ArgumentsSource(nameof(PrefixLengths))]
    public GitObjectID CopyPrefix(int variable)
    {
        return GitObjectID.CopyPrefix(in this.id0, (ushort)variable);
    }

    [Benchmark, BenchmarkCategory("Parsing")]
    public GitObjectID Parse()
    {
        var shaVariant = GitObjectIDType.Default;

        return GitObjectID.Parse(this._hexString.AsSpan(0, shaVariant.HexSize), shaVariant);
    }

    [Benchmark]
    [BenchmarkCategory("equality")]
    public bool SpecialEqualsMethod()
    {
        return GitObjectID.Equals(in this.id0, in this.id1);
    }

    [Benchmark]
    [BenchmarkCategory("equality")]
    public bool TypicalEquals()
    {
        return this.id0.Equals(this.id1);
    }

    [Benchmark]
    [BenchmarkCategory("comparison")]
    public int SpecialCompareTo()
    {
        return GitObjectID.CompareTo(in this.id0, in this.id2);
    }

    [Benchmark]
    [BenchmarkCategory("comparison")]
    public int TypicalCompareTo()
    {
        return this.id0.CompareTo(this.id2);
    }
}