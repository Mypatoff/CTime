using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using ClubControl.Client.Native;
using ClubControl.Client.Services;
using ClubControl.Shared;
using Microsoft.Win32;

namespace ClubControl.Shell.Services;

/// <summary>
/// Starts what explorer.exe normally starts at logon (the "Run" registry keys and the Startup folders): sound and video card
/// panels, anti-cheat helpers, Steam. Programs switched off in Task Manager stay off, blocked ones (a browser) are left out.
/// "RunOnce" entries are left for the next time staff open the real desktop.
/// </summary>
public static class LogonPrograms
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static void StartOnce()
    {
        try
        {
            if (!IsFirstTimeSinceLogon())
                return; // the client started this program again: everything is already running

            Thread.Sleep(TimeSpan.FromSeconds(3)); // the game screen first
            var rules = new ProgramRules(GameScreenStore.Load().BlockedProgramsCsv, Array.Empty<string>(), Array.Empty<string>());

            foreach (var (file, arguments) in FromRegistry().Concat(FromStartupFolders()))
                Start(file, arguments, rules);
        }
        catch (Exception ex)
        {
            ClientLog.Error("LogonPrograms", ex);
        }
    }

    /// <summary>A "volatile" registry key lives only until the account logs off, which is exactly the memory needed here.</summary>
    private static bool IsFirstTimeSinceLogon()
    {
        const string marker = @"Software\ClubControl\StartedSinceLogon";
        using (var existing = Registry.CurrentUser.OpenSubKey(marker))
        {
            if (existing is not null)
                return false;
        }

        using (Registry.CurrentUser.CreateSubKey(marker, writable: true, RegistryOptions.Volatile))
            return true;
    }

    private static IEnumerable<(string File, string Arguments)> FromRegistry()
    {
        foreach (var (hive, view, approvedName) in new[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64, "Run"),
            (RegistryHive.LocalMachine, RegistryView.Registry32, "Run32"),
            (RegistryHive.CurrentUser, RegistryView.Registry64, "Run"),
        })
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var run = root.OpenSubKey(RunKey);
            // Task Manager's switches are always kept in the 64-bit part.
            using var root64 = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var approved = root64.OpenSubKey(ApprovedKey + approvedName);

            foreach (var name in run?.GetValueNames() ?? Array.Empty<string>())
            {
                if (run!.GetValue(name) is string command && command.Trim().Length > 0
                    && ShellCommand.IsStartupEnabled(approved?.GetValue(name) as byte[]))
                    yield return ShellCommand.Split(Environment.ExpandEnvironmentVariables(command), File.Exists);
            }
        }
    }

    private static IEnumerable<(string File, string Arguments)> FromStartupFolders()
    {
        foreach (var (folder, hive) in new[]
        {
            (Environment.SpecialFolder.CommonStartup, Registry.LocalMachine),
            (Environment.SpecialFolder.Startup, Registry.CurrentUser),
        })
        {
            var path = Environment.GetFolderPath(folder);
            if (path.Length == 0 || !Directory.Exists(path))
                continue;

            using var approved = hive.OpenSubKey(ApprovedKey + "StartupFolder");
            // No scripts: one of the two folders belongs to the player, and a script is only a text file.
            foreach (var file in Directory.EnumerateFiles(path).Where(file => GameEntries.IsLaunchable(file) && !ScriptFile.Is(file)))
            {
                if (ShellCommand.IsStartupEnabled(approved?.GetValue(Path.GetFileName(file)) as byte[]))
                    yield return (file, "");
            }
        }
    }

    private static void Start(string file, string arguments, ProgramRules rules)
    {
        try
        {
            var name = GameEntries.NameOf(ShortcutTarget.ProgramOf(file) ?? file);
            if (name.Equals("explorer", StringComparison.OrdinalIgnoreCase) || rules.Judge(name, null) == ProgramVerdict.BlockedName)
                return;

            // Not through the Windows shell for a plain program: one that asks for admin rights then fails here and is skipped, as
            // explorer does, instead of showing the player a question at every logon.
            var isShortcut = !file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(file);
            Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = isShortcut })?.Dispose();
        }
        catch (Exception ex)
        {
            ClientLog.Info("LogonPrograms", $"{file} {arguments}: {ex.Message}");
        }
    }
}
