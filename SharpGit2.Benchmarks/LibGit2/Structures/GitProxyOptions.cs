namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitProxyOptions
    {
        public uint Version;
        public GitProxyType Type;
        public byte* Url;
        public delegate* unmanaged[Cdecl]<Git2.Credential**, byte*, byte*, GitCredentialType, nint, int> Credentials;
        public delegate* unmanaged[Cdecl]<GitCertificateBase*, int, byte*, nint, int> CertificateCheck;
        public nint Payload;

        public GitProxyOptions()
        {
            Version = 1;
        }
    }
}
