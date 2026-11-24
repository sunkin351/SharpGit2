namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitCertificateX509
    {
        public GitCertificateBase Parent;
        public void* Data;
        public nuint Length;

        public GitCertificateX509()
        {
            Parent.CertificateType = GitCertificateType.X509;
        }
    }
}
