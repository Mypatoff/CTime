using System;
using System.IO;
using ClubControl.Client.Services;
using ClubControl.Shared;
using Microsoft.Win32;

namespace ClubControl.Shell.Native;

/// <summary>Which program Windows starts for a link like "com.epicgames.launcher://...".</summary>
public static class ProgramLinks
{
    /// <summary>
    /// True for the link of an installed program that is allowed here. Not for Windows' own ones (they open Settings, the search,
    /// a console...) and not for browsers.
    /// </summary>
    public static bool CanOpen(string link)
    {
        if (!WebWindowRules.IsProgramLink(link) || ProgramFor(new Uri(link).Scheme) is not { } program)
            return false;

        var rules = new ProgramRules(GameScreenStore.Load().BlockedProgramsCsv, Array.Empty<string>(), Array.Empty<string>());
        return rules.CanShowByItself(program, Environment.GetFolderPath(Environment.SpecialFolder.Windows));
    }

    /// <summary>Full path, or null when no normal program is installed for it.</summary>
    public static string? ProgramFor(string scheme)
    {
        using var link = Registry.ClassesRoot.OpenSubKey(scheme);
        using var command = link?.OpenSubKey(@"shell\open\command");
        if (link?.GetValue("URL Protocol") is null || command?.GetValue("") is not string { Length: > 0 } line)
            return null;

        var program = ShellCommand.Split(Environment.ExpandEnvironmentVariables(line), File.Exists).File;
        return Path.IsPathFullyQualified(program) && File.Exists(program) ? Path.GetFullPath(program) : null;
    }
}
