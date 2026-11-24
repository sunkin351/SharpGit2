using JetBrains.Annotations;

namespace SharpGit2.Managed;

/// <summary>
/// The integer values that mapped configuration settings are read as, for the settings that take a few keywords
/// rather than a plain boolean or number (<c>core.safecrlf</c>, <c>core.autocrlf</c>, <c>core.eol</c>,
/// <c>core.logAllRefUpdates</c> and <c>core.abbrev</c>).
/// </summary>
[PublicAPI]
public static class GitConfigMapValues
{
    /// <summary><c>core.safecrlf</c> is false or unset: irreversible line ending conversions are allowed.</summary>
    public const int SafeCrlfFalse = 0;
    /// <summary><c>core.safecrlf</c> is true: an irreversible line ending conversion fails.</summary>
    public const int SafeCrlfFail = 1;
    /// <summary><c>core.safecrlf</c> is <c>warn</c>: an irreversible line ending conversion only warns.</summary>
    public const int SafeCrlfWarn = 2;

    /// <summary><c>core.autocrlf</c> is false: line endings are not converted (unless attributes say so).</summary>
    public const int AutoCrlfFalse = 0;
    /// <summary><c>core.autocrlf</c> is true: CRLF in the working directory, LF in the object database.</summary>
    public const int AutoCrlfTrue = 1;
    /// <summary><c>core.autocrlf</c> is <c>input</c>: CRLF is converted to LF when adding, nothing is converted on checkout.</summary>
    public const int AutoCrlfInput = 2;
    /// <summary>The value of an unset <c>core.autocrlf</c>: <see cref="AutoCrlfFalse"/>.</summary>
    public const int AutoCrlfDefault = AutoCrlfFalse;

    /// <summary><c>core.eol</c> is unset.</summary>
    public const int Eol_Unset = 0;

    /// <summary><c>core.eol</c> is <c>crlf</c>, or <c>native</c> on Windows.</summary>
    public const int Eol_CRLF = 1;

    /// <summary><c>core.eol</c> is <c>lf</c>, or <c>native</c> elsewhere.</summary>
    public const int Eol_LF = 2;

    /// <summary><c>core.logAllRefUpdates</c> is unset: reflogs are written in non-bare repositories only.</summary>
    public const int LogalLRefUpdatesUnset = 2;
    /// <summary><c>core.logAllRefUpdates</c> is true: reflogs are written for branches, remote-tracking branches, notes and HEAD.</summary>
    public const int LogalLRefUpdatesTrue = 1;
    /// <summary><c>core.logAllRefUpdates</c> is false: only references that already have a reflog get new entries.</summary>
    public const int LogalLRefUpdatesFalse = 0;
    /// <summary><c>core.logAllRefUpdates</c> is <c>always</c>: reflogs are written for every reference.</summary>
    public const int LogalLRefUpdatesAlways = 3;

    /// <summary>The shortest abbreviation <c>core.abbrev</c> can ask for.</summary>
    public const int AbbrevMinimum = 4;
    /// <summary>The abbreviation length of an unset <c>core.abbrev</c> (or <c>auto</c>).</summary>
    public const int AbbrevDefault = 7;
    /// <summary>The abbreviation length of <c>core.abbrev=false</c>: the full length of an id, so ids aren't abbreviated.</summary>
    public static int AbbrevFalse => GitObjectID.MaxHexSize;
}