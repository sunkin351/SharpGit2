namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitRemoteCallbacks
    {
        public uint Version;
        public delegate* unmanaged[Cdecl]<byte*, int, nint, int> SidebandProgress;
        public delegate* unmanaged[Cdecl]<GitRemoteCompletionType, nint, int> Completion;
        public delegate* unmanaged[Cdecl]<Git2.Credential**, byte*, byte*, GitCredentialType, nint, int> Credentials;
        public delegate* unmanaged[Cdecl]<Git2.Certificate*, int, byte*, nint, int> CertificateCheck;
        public delegate* unmanaged[Cdecl]<GitIndexerProgress*, nint, int> TransferProgress;
        public delegate* unmanaged[Cdecl]<byte*, GitObjectID*, GitObjectID*, nint, int> UpdateTips;
        public delegate* unmanaged[Cdecl]<int, uint, uint, nint, int> PackProgress;
        public delegate* unmanaged[Cdecl]<uint, uint, nuint, nint, int> PushTransferProgress;
        public delegate* unmanaged[Cdecl]<byte*, byte*, nint, int> PushUpdateReference;
        public delegate* unmanaged[Cdecl]<GitPushUpdate**, nuint, nint, int> PushNegotiation;
        public delegate* unmanaged[Cdecl]<Git2.Transport**, Git2.Remote*, nint, int> Transport;
        public delegate* unmanaged[Cdecl]<Git2.Remote*, GitDirection, nint, int> RemoteReady;
        public nint Payload;
        public delegate* unmanaged[Cdecl]<GitBuffer*, byte*, int, nint, int> ResolveUrl;

        public GitRemoteCallbacks()
        {
            Version = 1;
        }
    }
}
