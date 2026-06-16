using System.Runtime.InteropServices;

using JetBrains.Annotations;

namespace SharpGit2.Managed.ObjectDB;

// This type has no managed or GC-critical fields, so the runtime may lay it out however it likes.
[StructLayout(LayoutKind.Auto)]
[PublicAPI]
public struct GitObjectIDExpandStruct
{
    public GitObjectID Id;
    public ushort Length;
    public GitObjectType Type;
}