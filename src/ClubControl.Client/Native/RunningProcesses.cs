using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using ClubControl.Client.Services;
using ClubControl.Shared;
using ClubControl.Shared.Dto;

namespace ClubControl.Client.Native;

/// <summary>
/// The admin panel's "Processes" window: what runs on this PC, and ending one of them (a frozen game). Asked by the server
/// (<see cref="HubMethodNames.GetProcesses"/> / <see cref="HubMethodNames.EndProcess"/>); this PC decides what may be ended.
/// </summary>
public static class RunningProcesses
{
    /// <summary>How long to wait for an ended process to be really gone before the answer is "failed".</summary>
    private static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(5);

    public static List<ProcessInfo> List()
    {
        var mySession = Process.GetCurrentProcess().SessionId;
        var result = new List<ProcessInfo>();

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var info = new ProcessInfo
                    {
                        Id = process.Id,
                        Name = process.ProcessName,
                        IsProtected = ProcessNameList.IsProtected(process.ProcessName) || process.Id == Environment.ProcessId,
                    };

                    // Each detail on its own: a system process may refuse one of them, and it is still listed.
                    try { info.MemoryBytes = process.WorkingSet64; } catch (Exception) { }

                    // Windows on the player's desktop only (other sessions, e.g. services, have no window the player sees).
                    try
                    {
                        if (process.SessionId == mySession && process.MainWindowHandle != IntPtr.Zero)
                        {
                            info.HasWindow = true;
                            info.WindowTitle = process.MainWindowTitle;
                        }
                    }
                    catch (Exception) { }

                    result.Add(info);
                }
                catch (Exception)
                {
                    // It ended while the list was being made: just leave it out.
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Ends one process. <paramref name="name"/> must still match: Windows reuses process ids, so a process that ended in the
    /// meantime is never confused with a new one that got its id. Critical ones and this client itself are always refused.
    /// </summary>
    public static EndProcessResult End(int id, string name)
    {
        if (ProcessNameList.IsProtected(name) || id == Environment.ProcessId)
            return EndProcessResult.Protected;

        Process process;
        try
        {
            process = Process.GetProcessById(id);
        }
        catch (ArgumentException)
        {
            return EndProcessResult.NotRunning;
        }

        using (process)
        {
            try
            {
                if (!string.Equals(process.ProcessName, name, StringComparison.OrdinalIgnoreCase))
                    return EndProcessResult.NotRunning;

                if (ProcessNameList.IsProtected(process.ProcessName))
                    return EndProcessResult.Protected;

                process.Kill();
                return process.WaitForExit(ExitWait) ? EndProcessResult.Ended : EndProcessResult.Failed;
            }
            catch (InvalidOperationException)
            {
                return EndProcessResult.NotRunning; // it exited between the checks above
            }
            catch (Win32Exception ex)
            {
                ClientLog.Error($"RunningProcesses.End({name}, {id})", ex); // access denied
                return EndProcessResult.Failed;
            }
        }
    }
}
