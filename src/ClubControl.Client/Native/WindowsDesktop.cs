using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using ClubControl.Client.Services;

namespace ClubControl.Client.Native;

/// <summary>
/// Closes the Windows desktop (explorer.exe) after a repair by asking it to end itself. It is never killed: that was unstable in
/// the club's old software (see CLAUDE.md). First through Windows' Restart Manager, which installers use for exactly this, then with
/// the message behind the hidden "Exit Explorer" menu item. The caller checks whether the desktop is really gone.
/// </summary>
public static class WindowsDesktop
{
    private static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SecondWait = TimeSpan.FromSeconds(5);

    public static async Task AskToCloseAsync()
    {
        if (!TopWindows.IsDesktopOpen())
            return;

        // Not awaited: the Restart Manager can wait half a minute for a program that does not answer.
        _ = Task.Run(AskThroughRestartManager);
        if (await IsGoneWithinAsync(FirstWait))
            return;

        ClientLog.Info("WindowsDesktop", "The desktop is still open, trying the Exit Explorer message.");
        TopWindows.AskDesktopToExit();
        await IsGoneWithinAsync(SecondWait);
    }

    private static async Task<bool> IsGoneWithinAsync(TimeSpan time)
    {
        var waiting = Stopwatch.StartNew();
        while (TopWindows.IsDesktopOpen())
        {
            if (waiting.Elapsed > time)
                return false;
            await Task.Delay(200);
        }
        return true;
    }

    private static void AskThroughRestartManager()
    {
        try
        {
            var explorers = Explorers();
            Check("RmStartSession", RmStartSession(out var session, 0, new StringBuilder(SessionKeyLength + 1)));
            try
            {
                Check("RmRegisterResources", RmRegisterResources(session, 0, null, (uint)explorers.Length, explorers, 0, null));
                Check("RmShutdown", RmShutdown(session, 0 /* ask, never force */, IntPtr.Zero));
            }
            finally
            {
                RmEndSession(session);
            }
        }
        catch (Exception ex)
        {
            ClientLog.Error("WindowsDesktop.AskThroughRestartManager", ex);
        }
    }

    /// <summary>All explorer.exe of this Windows session: the desktop, and folder windows that have their own.</summary>
    private static UniqueProcess[] Explorers()
    {
        using var me = Process.GetCurrentProcess();
        var result = new List<UniqueProcess>();

        foreach (var process in Process.GetProcessesByName("explorer"))
        {
            using (process)
            {
                try
                {
                    if (process.SessionId == me.SessionId)
                        result.Add(new UniqueProcess { ProcessId = process.Id, StartTime = ToFileTime(process.StartTime) });
                }
                catch (InvalidOperationException)
                {
                    // It ended while we were looking.
                }
            }
        }

        return result.ToArray();
    }

    private static System.Runtime.InteropServices.ComTypes.FILETIME ToFileTime(DateTime time)
    {
        var value = time.ToFileTimeUtc();
        return new() { dwLowDateTime = unchecked((int)value), dwHighDateTime = (int)(value >> 32) };
    }

    private static void Check(string call, int error)
    {
        if (error != 0)
            throw new InvalidOperationException($"{call} failed with error {error}");
    }

    private const int SessionKeyLength = 32;

    [StructLayout(LayoutKind.Sequential)]
    private struct UniqueProcess
    {
        public int ProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME StartTime;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint session, int flags, StringBuilder key);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint session, uint fileCount, string[]? files,
        uint processCount, UniqueProcess[] processes, uint serviceCount, string[]? services);

    [DllImport("rstrtmgr.dll")] private static extern int RmShutdown(uint session, uint flags, IntPtr progress);
    [DllImport("rstrtmgr.dll")] private static extern int RmEndSession(uint session);
}
