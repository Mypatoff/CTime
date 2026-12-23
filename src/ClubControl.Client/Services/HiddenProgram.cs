using System;
using System.Diagnostics;
using System.Threading;

namespace ClubControl.Client.Services;

/// <summary>Runs a program without a window and waits until it is finished. Never call it on the UI thread.</summary>
public static class HiddenProgram
{
    /// <summary>Its exit code and everything it printed. Throws <see cref="TimeoutException"/> when it takes too long.</summary>
    /// <param name="stop">Ends the program. Leave it out for an installer: one that is ended halfway leaves a mess.</param>
    public static (int ExitCode, string Output) Run(string fileName, string arguments, TimeSpan atMost, CancellationToken stop = default)
    {
        using var process = Process.Start(new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        }) ?? throw new InvalidOperationException($"{fileName} did not start.");

        var output = process.StandardOutput.ReadToEndAsync();
        var waiting = Stopwatch.StartNew();
        while (!process.WaitForExit(200))
        {
            if (stop.IsCancellationRequested)
            {
                process.Kill();
                stop.ThrowIfCancellationRequested();
            }

            if (waiting.Elapsed > atMost)
                throw new TimeoutException($"{fileName} did not finish within {atMost.TotalMinutes:0} minutes.");
        }

        // A program it started may still hold the output open; what is there by now is enough.
        return (process.ExitCode, output.Wait(TimeSpan.FromSeconds(5)) ? output.Result : "");
    }
}
