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
        var desktop = Files(Environment.SpecialFolder.CommonDesktopDirectory, recursive: false)
            .Concat(Files(Environment.SpecialFolder.DesktopDirectory, recursive: false));
        var startMenu = Files(Environment.SpecialFolder.CommonPrograms, recursive: true)
            .Concat(Files(Environment.SpecialFolder.Programs, recursive: true));

        return GameEntries.Build(desktop, startMenu).Where(entry => CanBeChosen(entry.Path, rules)).ToList();
    }

    /// <summary>False for something that would be closed right after it starts (a browser, Windows settings, a link to a web page).</summary>
    public static bool CanBeChosen(string path, ProgramRules rules)
    {
        if (path.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return !GameEntries.OpensBrowser(GameEntries.UrlOf(File.ReadAllText(path)));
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
