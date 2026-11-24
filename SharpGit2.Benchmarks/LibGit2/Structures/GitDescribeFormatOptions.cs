namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitDescribeFormatOptions
    {
        public uint Version;
        public uint AbbreviatedSize;
        public int AlwaysUseLongFormat;
        public byte* DirtySuffix;

        public GitDescribeFormatOptions()
        {
            Version = 1;
            AbbreviatedSize = 7;
        }
    }
}
