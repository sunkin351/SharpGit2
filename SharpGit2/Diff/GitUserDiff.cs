namespace SharpGit2.Managed.Diff;

/// <summary>
/// The built-in diff drivers.
/// </summary>
/// <remarks>
/// The function patterns are newline-separated; a leading <c>!</c> rejects a line (like a negated match). The word
/// patterns are OR'ed with the default (any non-space, or a UTF-8 sequence). <see cref="GitDiffDriver.Compile"/> turns
/// the POSIX classes into what .NET understands.
/// </remarks>
internal static class GitUserDiff
{
    internal sealed record Definition(string Name, string FunctionPatterns, string WordPattern, bool IgnoreCase);

    // The built-in drivers. The word patterns include the default word pattern.
    internal static readonly Definition[] Builtins =
    [
        new("ada",
            "!^(.*[ \t])?(is[ \t]+new|renames|is[ \t]+separate)([ \t].*)?$\n"
            + "!^[ \t]*with[ \t].*$\n"
            + "^[ \t]*((procedure|function)[ \t]+.*)$\n"
            + "^[ \t]*((package|protected|task)[ \t]+.*)$",
            "[a-zA-Z][a-zA-Z0-9_]*|[-+]?[0-9][0-9#_.aAbBcCdDeEfF]*([eE][+-]?[0-9_]+)?|=>|\\.\\.|\\*\\*|:=|/=|>=|<=|<<|>>|<>|[^[:space:]]|[\u00c0-\u00ff][\u0080-\u00bf]+",
            true),

        new("fortran",
            "!^([C*]|[ \t]*!)\n"
            + "!^[ \t]*MODULE[ \t]+PROCEDURE[ \t]\n"
            + "^[ \t]*((END[ \t]+)?(PROGRAM|MODULE|BLOCK[ \t]+DATA|([^'\" \t]+[ \t]+)*(SUBROUTINE|FUNCTION))[ \t]+[A-Z].*)$",
            "[a-zA-Z][a-zA-Z0-9_]*|\\.([Ee][Qq]|[Nn][Ee]|[Gg][TtEe]|[Ll][TtEe]|[Tt][Rr][Uu][Ee]|[Ff][Aa][Ll][Ss][Ee]|[Aa][Nn][Dd]|[Oo][Rr]|[Nn]?[Ee][Qq][Vv]|[Nn][Oo][Tt])\\.|[-+]?[0-9.]+([AaIiDdEeFfLlTtXx][Ss]?[-+]?[0-9.]*)?(_[a-zA-Z0-9][a-zA-Z0-9_]*)?|//|\\*\\*|::|[/<>=]=|[^[:space:]]|[\u00c0-\u00ff][\u0080-\u00bf]+",
            true),

        new("html",
            "^[ \t]*(<[Hh][1-6][ \t].*>.*)$",
            "[^<>= \t]+|[^[:space:]]|[\u00c0-\u00ff][\u0080-\u00bf]+",
            false),

        new("java",
            "!^[ \t]*(catch|do|for|if|instanceof|new|return|switch|throw|while)\n"
            + "^[ \t]*(([A-Za-z_][A-Za-z_0-9]*[ \t]+)+[A-Za-z_][A-Za-z_0-9]*[ \t]*\\([^;]*)$",
            "[a-zA-Z_][a-zA-Z0-9_]*|[-+0-9.e]+[fFlL]?|0[xXbB]?[0-9a-fA-F]+[lL]?|[-+*/<>%&^|=!]=|--|\\+\\+|<<=?|>>>?=?|&&|\\|\\||[^[:space:]]|[\u00c0-\u00ff][\u0080-\u00bf]+",
            false),

        new("matlab",
            "^[[:space:]]*((classdef|function)[[:space:]].*)$|^%%[[:space:]].*$",
            "[a-zA-Z_][a-zA-Z0-9_]*|[-+0-9.e]+|[=~<>]=|\\.[*/\\^']|\\|\\||&&|[^[:space:]]|[\u00c0-\u00ff][\u0080-\u00bf]+",
            false),

        new("objc",
            "!^[ \t]*(do|for|if|else|return|switch|while)\n"
            + "^[ \t]*([-+][ \t]*\\([ \t]*[A-Za-z_][A-Za-z_0-9* \t]*\\)[ \t]*[A-Za-z_].*)$\n"
            + "^[ \t]*(([A-Za-z_][A-Za-z_0-9]*[ \t]+)+[A-Za-z_][A-Za-z_0-9]*[ \t]*\\([^;]*)$\n"
            + "^(@(implementation|interface|protocol)[ \t].*)$",
            "[a-zA-Z_][a-zA-Z0-9_]*|[-+0-9.e]+[fFlL]?|0[xXbB]?[0-9a-fA-F]+[lL]?|[-+*/<>%&^|=!]=|--|\\+\\+|<<=?|>>=?|&&|\\|\\||::|->|[^[:space:]]|[\u00c0-\u00ff][\u0080-\u00bf]+",
            false),

        new("pascal",
            "^(((class[ \t]+)?(procedure|function)|constructor|destructor|interface|implementation|initialization|finalization)[ \t]*.*)$\n"
            + "^(.*=[ \t]*(class|record).*)$",
            "[a-zA-Z_][a-zA-Z0-9_]*|[-+0-9.e]+|0[xXbB]?[0-9a-fA-F]+|<>|<=|>=|:=|\\.\\.|[^[:space:]]|[\u00c0-\u00ff][\u0080-\u00bf]+",
            false),

        new("perl",
            "^package .*\n"
            + "^sub [[:alnum:]_':]+[ \t]*(\\([^)]*\\)[ \t]*)?(:[^;#]*)?(\\{[ \t]*)?(#.*)?$\n"
            + "^(BEGIN|END|INIT|CHECK|UNITCHECK|AUTOLOAD|DESTROY)[ \t]*(\\{[ \t]*)?(#.*)?$\n"
            + "^=head[0-9] .*",
            "[[:alpha:]_'][[:alnum:]_']*|0[xb]?[0-9a-fA-F_]*|[0-9a-fA-F_]+(\\.[0-9a-fA-F_]+)?([eE][-+]?[0-9_]+)?|=>|-[rwxoRWXOezsfdlpSugkbctTBMAC>]|~~|::|&&=|\\|\\|=|//=|\\*\\*=|&&|\\|\\||//|\\+\\+|--|\\*\\*|\\.\\.\\.?|[-+*/%.^&<>=!|]=|=~|!~|<<|<>|<=>|>>|[^[:space:]]|[\u00c0-\u00ff][\u0080-\u00bf]+",
            false),

        new("python",
            "^[ \t]*((class|def)[ \t].*)$",
            "[a-zA-Z_][a-zA-Z0-9_]*|[-+0-9.e]+[jJlL]?|0[xX]?[0-9a-fA-F]+[lL]?|[-+*/<>%&^|=!]=|//=?|<<=?|>>=?|\\*\\*=?|[^[:space:]]|[\u00c0-\u00ff][\u0080-\u00bf]+",
            false),

        new("ruby",
            "^[ \t]*((class|module|def)[ \t].*)$",
            "(@|@@|\\$)?[a-zA-Z_][a-zA-Z0-9_]*|[-+0-9.e]+|0[xXbB]?[0-9a-fA-F]+|\\?(\\\\C-)?(\\\\M-)?.|//=?|[-+*/<>%&^|=!]=|<<=?|>>=?|===|\\.{1,3}|::|[!=]~|[^[:space:]]|[\u00c0-\u00ff][\u0080-\u00bf]+",
            false),

        new("bibtex",
            "(@[a-zA-Z]{1,}[ \t]*\\{{0,1}[ \t]*[^ \t\"@',\\#}{~%]*).*$",
            "[={}\"]|[^={}\" \t]+|[^[:space:]]|[\u00c0-\u00ff][\u0080-\u00bf]+",
            false),

        new("tex",
            "^(\\\\((sub)*section|chapter|part)\\*{0,1}\\{.*)$",
            "\\\\[a-zA-Z@]+|\\\\.|[a-zA-Z0-9\u0080-\u00ff]+|[^[:space:]]|[\u00c0-\u00ff][\u0080-\u00bf]+",
            false),

        new("cpp",
            "!^[ \t]*[A-Za-z_][A-Za-z_0-9]*:[[:space:]]*($|/[/*])\n"
            + "^((::[[:space:]]*)?[A-Za-z_].*)$",
            "[a-zA-Z_][a-zA-Z0-9_]*|[-+0-9.e]+[fFlL]?|0[xXbB]?[0-9a-fA-F]+[lLuU]*|[-+*/<>%&^|=!]=|--|\\+\\+|<<=?|>>=?|&&|\\|\\||::|->\\*?|\\.\\*|[^[:space:]]|[\u00c0-\u00ff][\u0080-\u00bf]+",
            false),

        new("csharp",
            "!^[ \t]*(do|while|for|if|else|instanceof|new|return|switch|case|throw|catch|using)\n"
            + "^[ \t]*(((static|public|internal|private|protected|new|virtual|sealed|override|unsafe)[ \t]+)*[][<>@.~_[:alnum:]]+[ \t]+[<>@._[:alnum:]]+[ \t]*\\(.*\\))[ \t]*$\n"
            + "^[ \t]*(((static|public|internal|private|protected|new|virtual|sealed|override|unsafe)[ \t]+)*[][<>@.~_[:alnum:]]+[ \t]+[@._[:alnum:]]+)[ \t]*$\n"
            + "^[ \t]*(((static|public|internal|private|protected|new|unsafe|sealed|abstract|partial)[ \t]+)*(class|enum|interface|struct)[ \t]+.*)$\n"
            + "^[ \t]*(namespace[ \t]+.*)$",
            "[a-zA-Z_][a-zA-Z0-9_]*|[-+0-9.e]+[fFlL]?|0[xXbB]?[0-9a-fA-F]+[lL]?|[-+*/<>%&^|=!]=|--|\\+\\+|<<=?|>>=?|&&|\\|\\||::|->|[^[:space:]]|[\u00c0-\u00ff][\u0080-\u00bf]+",
            false),

        new("php",
            "^[ \t]*(((public|private|protected|static|final)[ \t]+)*((class|function)[ \t].*))$",
            "[a-zA-Z_][a-zA-Z0-9_]*|[-+0-9.e]+[fFlL]?|0[xX]?[0-9a-fA-F]+[lL]?|[-+*/<>%&^|=!]=|--|\\+\\+|<<=?|>>=?|&&|\\|\\||::|->|[^[:space:]]|[\u00c0-\u00ff][\u0080-\u00bf]+",
            false),

        new("javascript",
            "([a-zA-Z_$][a-zA-Z0-9_$]*(\\.[a-zA-Z0-9_$]+)*[ \t]*=[ \t]*function([ \t][a-zA-Z_$][a-zA-Z0-9_$]*)?[^\\{]*)\n"
            + "([a-zA-Z_$][a-zA-Z0-9_$]*[ \t]*:[ \t]*function([ \t][a-zA-Z_$][a-zA-Z0-9_$]*)?[^\\{]*)\n"
            + "[^a-zA-Z0-9_\\$](function([ \t][a-zA-Z_$][a-zA-Z0-9_$]*)?[^\\{]*)",
            "[a-zA-Z_][a-zA-Z0-9_]*|[-+0-9.e]+[fFlL]?|0[xX]?[0-9a-fA-F]+[lL]?|[-+*/<>%&^|=!]=|--|\\+\\+|<<=?|>>=?|&&|\\|\\||::|->|[^[:space:]]|[\u00c0-\u00ff][\u0080-\u00bf]+",
            false)
    ];

    /// <summary>The built-in driver named <paramref name="name"/> (case-insensitively), or <see langword="null"/>.</summary>
    public static Definition? Find(string name)
    {
        foreach (var definition in Builtins)
        {
            // Compare the names ignoring case.
            if (Utilities.StartsWithGit(definition.Name, name, true) && definition.Name.Length == name.Length)
            {
                return definition;
            }
        }

        return null;
    }
}
