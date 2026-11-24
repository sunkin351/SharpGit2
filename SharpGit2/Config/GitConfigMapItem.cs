namespace SharpGit2.Managed.Config;

internal enum GitConfigMapItem
{
    /// <summary>
    /// core.autocrlf
    /// </summary>
    AutoCRLF = 0,

    /// <summary>
    /// core.eol
    /// </summary>
    EOL,

    /// <summary>
    /// core.symlinks
    /// </summary>
    Symlinks,

    /// <summary>
    /// core.ignorecase
    /// </summary>
    IgnoreCase,

    /// <summary>
    /// core.filemode
    /// </summary>
    FileMode,

    /// <summary>
    /// core.ignorestat
    /// </summary>
    IgnoreStat,

    /// <summary>
    /// core.trustctime
    /// </summary>
    TrustCTime,

    /// <summary>
    /// core.abbrev
    /// </summary>
    Abbrev,

    /// <summary>
    /// core.precomposeunicode
    /// </summary>
    Precompose,

    /// <summary>
    /// core.safecrlf
    /// </summary>
    SafeCRLF,

    /// <summary>
    /// core.logallrefupdates
    /// </summary>
    LogalLRefUpdates,

    /// <summary>
    /// core.protectHFS
    /// </summary>
    ProtectHFS,

    /// <summary>
    /// core.protectNTFS
    /// </summary>
    ProtectNTFS,

    /// <summary>
    /// core.fsyncObjectFiles
    /// </summary>
    FSyncObjectFiles,

    /// <summary>
    /// core.longpaths
    /// </summary>
    LongPaths
}