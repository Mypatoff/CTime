using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClubControl.Client.Native;
using ClubControl.Shared;

namespace ClubControl.Client.Services;

/// <summary>Finds what staff can put on the game screen: the shortcuts on the desktops and in the Start Menu.</summary>
public static class GameScanner
{
    public static List<GameEntry> Scan(ProgramRules rules)
    {
        var startMenu = Files(Environment.SpecialFolder.CommonPrograms, recursive: true)
            .Concat(Files(Environment.SpecialFolder.Programs, recursive: true));

        return GameEntries.Build(DesktopFiles(), startMenu).Where(entry => CanBeChosen(entry.Path, rules)).ToList();
    }

    /// <summary>What the game screen shows as long as staff have not chosen: the games with a shortcut on the desktop.</summary>
    public static List<string> OnDesktop(ProgramRules rules)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        return GameEntries.Build(DesktopFiles(), Array.Empty<string>())
            .Select(entry => entry.Path)
            .Where(path => ShortcutTarget.ProgramOf(path) is { } program
                ? rules.CanShowByItself(program, windows)
                : CanBeChosen(path, rules)) // a Steam link
            .ToList();
    }

    private static IEnumerable<string> DesktopFiles() =>
        Files(Environment.SpecialFolder.CommonDesktopDirectory, recursive: false)
            .Concat(Files(Environment.SpecialFolder.DesktopDirectory, recursive: false));

    /// <summary>
    /// False for something that would be closed right after it starts (a browser, Windows settings, a link to a web page). A link to
    /// FACEIT is fine: the game screen has its own window for it.
    /// </summary>
    public static bool CanBeChosen(string path, ProgramRules rules)
    {
        if (path.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var url = GameEntries.UrlOf(File.ReadAllText(path));
                return !GameEntries.OpensBrowser(url) || WebWindowRules.IsLikeAGame(url);
            }
            catch (Exception)
            {
                return false; // gone or unreadable
            }
        }

        return ShortcutTarget.ProgramOf(path) is { } program && rules.CanBeChosen(program);
    }

    private static List<string> Files(Environment.SpecialFolder folder, bool recursive)
    {
        try
        {
            var path = Environment.GetFolderPath(folder);
            if (path.Length == 0 || !Directory.Exists(path))
                return new List<string>();

            // One locked sub-folder must not hide the rest.
            var options = new EnumerationOptions { RecurseSubdirectories = recursive, IgnoreInaccessible = true };
            return Directory.EnumerateFiles(path, "*", options).ToList();
        }
        catch (Exception ex)
        {
            ClientLog.ErrorThrottled("GameScanner " + folder, ex);
            return new List<string>();
        }
    }
}
