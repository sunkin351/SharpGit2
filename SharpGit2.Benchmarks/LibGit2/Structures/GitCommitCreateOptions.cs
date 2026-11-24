namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitCommitCreateOptions
    {
        public uint Version;
        private uint _allowEmptyCommit;
        public GitSignature* Author;
        public GitSignature* Committer;
        public byte* MessageEncoding;

        public GitCommitCreateOptions()
        {
            Version = 1;
        }

        public bool AllowEmptyCommit
        {
            readonly get => (_allowEmptyCommit & 1) != 0;
            set => _allowEmptyCommit = value ? 1u : 0;
        }
    }
}
