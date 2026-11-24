namespace SharpGit2.Managed.Config;

/// <summary>
/// The priority level of a configuration backend. Higher levels override lower ones when reading.
/// </summary>
public enum GitConfigLevel
{
    /// <summary>The highest level that has a backend, when opening a level; not a level a backend can be added at.</summary>
    HighestLevel = -1,
    /// <summary>The Windows ProgramData file, "%PROGRAMDATA%\Git\config".</summary>
    ProgramData = 1,
    /// <summary>The system file, such as "/etc/gitconfig".</summary>
    System = 2,
    /// <summary>The XDG file, "$XDG_CONFIG_HOME/git/config" or "~/.config/git/config".</summary>
    XDG = 3,
    /// <summary>The user's global file, "~/.gitconfig".</summary>
    Global = 4,
    /// <summary>The repository file, ".git/config".</summary>
    Local = 5,
    /// <summary>The per-worktree file, ".git/config.worktree", used with <c>extensions.worktreeConfig</c>.</summary>
    Worktree = 6,
    /// <summary>A level for backends added by the application, above all the files.</summary>
    App = 7
}