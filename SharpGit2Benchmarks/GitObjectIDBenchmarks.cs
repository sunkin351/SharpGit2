using System;
using System.Collections.Generic;
using System.Text.Unicode;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using SharpGit2.Managed;

namespace SharpGit2Benchmarks;

[SimpleJob]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
//[AllCategoriesFilter("equality")]
public class GitObjectIDBenchmarks
{
    private GitObjectID _id0 = default;
    private GitObjectID _id1 = default;

    private char[] _hexString = new char[GitObjectID.MaxHexSize];
    private byte[] _hexByteString = new byte[GitObjectID.MaxHexSize + 1];

    [GlobalSetup]
    public void Setup()
    {
        Random.Shared.GetHexString(this._hexString, true);
        Utf8.FromUtf16(this._hexString, this._hexByteString, out _, out _);

        this._id0 = GitObjectID.Parse(this._hexString, GitObjectIDType.SHA256);
        this._id1 = this._id0;
    }

    [Benchmark, BenchmarkCategory("Misc")]
    public bool IsZero()
    {
        return this._id0.IsZero;
    }

    [Benchmark, BenchmarkCategory("CopyPrefix")]
    [ArgumentsSource(nameof(PrefixLengths))]
    public GitObjectID CopyPrefix(int variable)
    {
        return GitObjectID.CopyPrefix(in _id0, (ushort)variable);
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
        return GitObjectID.Equals(in this._id0, in this._id1);
    }

    [Benchmark]
    [BenchmarkCategory("equality")]
    public bool TypicalEquals()
    {
        return this._id0.Equals(this._id1);
    }

    public IEnumerable<int> PrefixLengths => [4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 20, 24, 28, 29, 32, 33, 40];
}