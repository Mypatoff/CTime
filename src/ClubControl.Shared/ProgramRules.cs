namespace ClubControl.Shared;

public enum ProgramVerdict
{
    Allowed,

    /// <summary>Its name is on the list (a browser, Windows settings...): close it.</summary>
    BlockedName,

    /// <summary>It was started from Downloads, the desktop, Documents or a USB stick: close it.</summary>
    BlockedFolder,

    /// <summary>
    /// Close it only while it has a window. Games, Steam and ClubControl itself run cmd / PowerShell / msiexec hidden to install
    /// things; a player who opens one sees a window.
    /// </summary>
    BlockedWindow,
}

/// <summary>
/// Which programs players may not use on a PC with the game screen (SPEC 7d). Pure logic, unit-tested; the client's
/// ProgramBlocker looks at the running programs and closes them.
/// </summary>
public sealed class ProgramRules
{
    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "microsoftedge", "firefox", "opera", "opera_gx", "brave", "vivaldi", "iexplore", "chromium",
        "yandex", "coccoc", "maxthon", "ucbrowser", "amigo", "palemoon", "waterfox", "librewolf", "seamonkey", "whale",
    };

    private static readonly HashSet<string> BlockedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        // Windows settings and tools
        "systemsettings", "systemsettingsadminflows", "control", "taskmgr", "regedit", "regedt32", "mmc", "msconfig",
        "perfmon", "resmon", "winstore.app", "mstsc", "windowsterminal", "wt",
        // Run scripts or web pages without looking like a browser
        "wscript", "cscript", "mshta", "hh",
    };

    private static readonly HashSet<string> BlockedWithWindow = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd", "powershell", "powershell_ise", "pwsh", "msiexec", "rundll32", "regsvr32",
    };

    private readonly HashSet<string> _extraNames;
    private readonly List<string> _userFolders;
    private readonly List<string> _allowedFolders = new();
    private readonly HashSet<string> _allowedFiles = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="extraNamesCsv">More names to block, from the server's Settings.</param>
    /// <param name="userFolders">Where players can save files: Downloads, desktop, Documents, USB drives.</param>
    /// <param name="chosenPrograms">Programs behind the chosen games (and ClubControl itself): allowed wherever they are.</param>
    public ProgramRules(string? extraNamesCsv, IEnumerable<string> userFolders, IEnumerable<string> chosenPrograms)
    {
        _extraNames = new HashSet<string>(ProcessNameList.Parse(extraNamesCsv), StringComparer.OrdinalIgnoreCase);
        _userFolders = userFolders.Where(f => !string.IsNullOrWhiteSpace(f)).Select(WindowsPath.Normalize).ToList();

        foreach (var program in chosenPrograms.Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            _allowedFiles.Add(WindowsPath.Normalize(program));

            // A game starts more programs from its own folder, so the whole folder is allowed. Not when a user folder is that
            // folder or lies inside it: one game directly on the desktop must not allow everything on the desktop.
            var folder = WindowsPath.Normalize(WindowsPath.Folder(program));
            if (folder.Length > 0 && !_userFolders.Any(user => WindowsPath.IsInside(user, folder)))
                _allowedFolders.Add(folder);
        }
    }

    /// <param name="processName">As Windows reports it, without ".exe".</param>
    /// <param name="exePath">Full path, or null when Windows does not tell (some system programs).</param>
    public ProgramVerdict Judge(string processName, string? exePath)
    {
        // First, before the names Windows needs: a virus may call itself svchost.exe, but the real one is never in Downloads.
        if (exePath is not null && IsInUserFolder(exePath) && !IsChosen(exePath))
            return ProgramVerdict.BlockedFolder;

        if (ProcessNameList.IsProtected(processName))
            return ProgramVerdict.Allowed;

        return JudgeName(processName, exePath);
    }

    /// <summary>
    /// May staff put this program on the game screen? Not when it would be closed right after it starts, and not explorer and
    /// other parts of Windows.
    /// </summary>
    public bool CanBeChosen(string programPath)
    {
        var name = GameEntries.NameOf(programPath);
        return !ProcessNameList.IsProtected(name) && JudgeName(name, programPath) == ProgramVerdict.Allowed;
    }

    /// <summary>
    /// May this program appear on the game screen without staff choosing it, just because it has a shortcut on the desktop?
    /// Stricter than <see cref="CanBeChosen"/>: not when it lies where players can save files, or one of them could turn a
    /// download into a "game", and not Windows' own programs.
    /// </summary>
    public bool CanShowByItself(string programPath, string windowsFolder) =>
        CanBeChosen(programPath) && !IsInUserFolder(programPath) && !WindowsPath.IsInside(programPath, windowsFolder);

    /// <summary>A web browser: closed, but the page a program started it for may open in the game screen's own window.</summary>
    public static bool IsBrowser(string name, string? exePath) =>
        Browsers.Contains(name)
        // Yandex Browser and Coc Coc are both just "browser.exe", a name some games also use for a helper.
        || (name.Equals("browser", StringComparison.OrdinalIgnoreCase) && exePath is not null
            && (exePath.Contains("Yandex", StringComparison.OrdinalIgnoreCase) || exePath.Contains("CocCoc", StringComparison.OrdinalIgnoreCase)));

    private ProgramVerdict JudgeName(string name, string? exePath)
    {
        if (BlockedNames.Contains(name) || _extraNames.Contains(name) || IsBrowser(name, exePath))
            return ProgramVerdict.BlockedName;

        return BlockedWithWindow.Contains(name) ? ProgramVerdict.BlockedWindow : ProgramVerdict.Allowed;
    }

    private bool IsInUserFolder(string path) => _userFolders.Any(folder => WindowsPath.IsInside(path, folder));

    private bool IsChosen(string path) =>
        _allowedFiles.Contains(WindowsPath.Normalize(path)) || _allowedFolders.Any(folder => WindowsPath.IsInside(path, folder));
}
