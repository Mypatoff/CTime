using System;
using System.Diagnostics;
using ClubControl.Shared;

namespace ClubControl.Client.Services;

/// <summary>Runs one of ClubControl's own short PowerShell scripts, without a window, and waits for it. Never call it on the UI thread.</summary>
public static class PowerShellScript
{
    /// <summary>The exit code and what it wrote as errors, or null when it could not be run or took longer than a minute.</summary>
    public static (int ExitCode, string Errors)? Run(string script)
    {
        var startInfo = new ProcessStartInfo("powershell.exe",
            $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {ClientTaskRepair.ToEncodedCommand(script)}")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
        };

        using var process = Process.Start(startInfo);
        if (process is null)
            return null;

        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(60_000))
        {
            process.Kill();
            return null;
        }

        return (process.ExitCode, errors.Result.Trim());
    }
}
