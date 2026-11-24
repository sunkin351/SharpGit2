using System;
using System.Net.Http;
using System.Threading.Tasks;

using BenchmarkDotNet.Attributes;

using SharpGit2.Managed;

namespace SharpGit2Benchmarks;

[SimpleJob]
[DisassemblyDiagnoser]
[MemoryRandomization]
public class CharacterSearchBenchmarks
{
    internal byte[] _data;

    private Utilities.ByteOrderMark _bom;
    private int _printable;
    private int _nul;
    private int _nonprintable;
    private int _lf;
    private int _cr;
    private int _crlf;

    private static readonly HttpClient _http = new();

    [GlobalSetup]
    public void Setup()
    {
        this._data = Download().Result;

        static async Task<byte[]> Download()
        {
            using var result = await _http.GetAsync(
                "https://folger-main-site-assets.s3.amazonaws.com/uploads/2022/11/alls-well-that-ends-well_TXT_FolgerShakespeare.txt");

            result.EnsureSuccessStatusCode();

            return await result.Content.ReadAsByteArrayAsync();
        }
    }

    [Benchmark(Baseline = true)]
    public bool GatherTextStats_Scalar()
    {
        ReadOnlySpan<byte> span = this._data;
        this._bom = Utilities.DetectByteOrderMark(span, out int toSkip);
        return this.ScalarAlgorithm(span[toSkip..]);
    }

    [Benchmark]
    public bool GatherTextStats_Vector()
    {
        return Utilities.GatherTextStats(this._data, false, out _);
    }

    private bool ScalarAlgorithm(ReadOnlySpan<byte> data)
    {
        int printable = 0, nonprintable = 0;
        var nul = 0;
        int lf = 0, cr = 0, crlf = 0;

        for (var i = 0; i < data.Length; ++i)
        {
            byte c = data[i];

            if (c > 0x1f && c != 0x7f)
            {
                printable += 1;
            }
            else
            {
                switch (c)
                {
                    case 0:
                        nul += 1;
                        nonprintable += 1;
                        break;
                    case (byte)'\n':
                        lf += 1;
                        break;
                    case (byte)'\r':
                        cr += 1;
                        if ((uint)i + 1 < data.Length && data[i + 1] == (byte)'\n')
                        {
                            crlf += 1;
                        }

                        break;
                    case (byte)'\t' or (byte)'\f' or (byte)'\v' or (byte)'\b' or 0x1b:
                        printable += 1;
                        break;
                    default:
                        nonprintable += 1;
                        break;
                }
            }
        }

        this._printable = printable;
        this._nonprintable = nonprintable;
        this._nul = nul;
        this._lf = lf;
        this._cr = cr;
        this._crlf = crlf;

        return cr != crlf || nul > 0 || printable >> 7 < nonprintable;
    }
}