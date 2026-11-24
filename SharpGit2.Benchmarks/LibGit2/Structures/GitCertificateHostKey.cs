namespace SharpGit2.Benchmarks.LibGit2.Native
{
    using System.Runtime.CompilerServices;

    public unsafe struct GitCertificateHostKey
    {
        public GitCertificateBase Parent; // C Equivilent of base class/type
        public GitCertificateSSHType Type;
        public MD5HashMemory HashMD5;
        public SHA1HashMemory HashSHA1;
        public SHA256HashMemory HashSHA256;
        public GitCertificateSSHRawType RawType;
        public byte* HostKey;
        public nuint HostKeyLength;

        public GitCertificateHostKey()
        {
            Parent.CertificateType = GitCertificateType.HostkeyLibSSH2;
        }

        [InlineArray(16)]
        public struct MD5HashMemory
        {
            public byte Element;
        }

        [InlineArray(20)]
        public struct SHA1HashMemory
        {
            public byte Element;
        }

        [InlineArray(32)]
        public struct SHA256HashMemory
        {
            public byte Element;
        }
    }
}
