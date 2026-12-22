using ClubControl.Shared;
using Microsoft.Win32;

namespace ClubControl.Client.Services;

/// <summary>
/// Reads and writes the "Shell" value of this Windows account only (HKCU) - the one registry change ClubControl may make to
/// the Windows shell, see CLAUDE.md. Removing the value gives Windows its normal desktop back at the next start.
/// </summary>
public static class ShellValue
{
    public static string? Read()
    {
        using var key = Registry.CurrentUser.OpenSubKey(ShellCommand.RegistryKeyPath);
        return key?.GetValue(ShellCommand.RegistryValueName) as string;
    }

    public static void Set(string shellExePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(ShellCommand.RegistryKeyPath, writable: true);
        key.SetValue(ShellCommand.RegistryValueName, ShellCommand.ValueFor(shellExePath), RegistryValueKind.String);
    }

    public static void Clear()
    {
        using var key = Registry.CurrentUser.OpenSubKey(ShellCommand.RegistryKeyPath, writable: true);
        key?.DeleteValue(ShellCommand.RegistryValueName, throwOnMissingValue: false);
    }
}
