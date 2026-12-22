using System;
using System.Diagnostics;
using System.Linq;
using ClubControl.Client.Native;
using ClubControl.Shared;

namespace ClubControl.Client.Services;

/// <summary>
/// Closes what staff opened during a repair, so the next player does not find, say, a file manager. The restart used to do that.
/// <see cref="GameScreenPlan.IsLeftFromRepair"/> decides; the games the player had open before the repair stay.
/// </summary>
public static class RepairPrograms
{
    public static void Close(DateTime repairStartedUtc)
    {
        foreach (var processId in TopWindows.Visible().Select(w => w.ProcessId).Distinct())
        {
            try
            {
                using var process = Process.GetProcessById(processId);
                if (GameScreenPlan.IsLeftFromRepair(process.ProcessName, process.StartTime.ToUniversalTime(), repairStartedUtc))
                    process.Kill();
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                // It has ended already.
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                ClientLog.ErrorThrottled("RepairPrograms", ex); // it runs with more rights than this client
            }
        }
    }
}
