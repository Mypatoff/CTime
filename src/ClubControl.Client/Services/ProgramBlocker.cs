using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ClubControl.Client.Native;
using ClubControl.Shared;

namespace ClubControl.Client.Services;

/// <summary>
/// Closes the programs players may not use (<see cref="ProgramRules"/> decides which). Runs once a second on a worker thread, so
/// a slow look at the process list never delays the lock screen or the keyboard hook. A browser that a program started for a web page
/// (most launchers log in that way) is closed too, but the page opens in the game screen's own web window (<see cref="WebWindowRules"/>).
/// </summary>
public sealed class ProgramBlocker
{
    // A program is judged once, not every second: finding out its path is the slow part.
    private readonly Dictionary<int, (string Name, ProgramVerdict Verdict, bool IsBrowser)> _judged = new();
    private ProgramRules? _judgedWith;
    private int _isChecking;
    private (string Page, long Time) _lastPage;

    /// <summary>The name of a program the player saw being closed. Raised on a worker thread.</summary>
    public event Action<string>? Closed;

    /// <param name="closeFolderWindows">Also close explorer's folder windows (not on a PC that has the normal desktop).</param>
    public void CheckInBackground(ProgramRules rules, bool closeFolderWindows)
    {
        if (Interlocked.Exchange(ref _isChecking, 1) != 0)
            return; // the previous check is still running

        Task.Run(() =>
        {
            try
            {
                Check(rules, closeFolderWindows);
            }
            catch (Exception ex)
            {
                ClientLog.ErrorThrottled("ProgramBlocker", ex);
            }
            finally
            {
                Interlocked.Exchange(ref _isChecking, 0);
            }
        });
    }

    private void Check(ProgramRules rules, bool closeFolderWindows)
    {
        if (!ReferenceEquals(rules, _judgedWith))
        {
            _judged.Clear();
            _judgedWith = rules;
        }

        var windows = TopWindows.Visible();
        if (closeFolderWindows)
            TopWindows.CloseFolderWindows(windows);

        var withWindow = windows.Select(w => w.ProcessId).ToHashSet();
        var running = new HashSet<int>();
        using var me = Process.GetCurrentProcess();

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.SessionId != me.SessionId)
                        continue; // Windows services

                    running.Add(process.Id);
                    CheckProcess(process, rules, withWindow.Contains(process.Id));
                }
                catch (InvalidOperationException)
                {
                    // It ended while we were looking.
                }
            }
        }

        foreach (var id in _judged.Keys.Where(id => !running.Contains(id)).ToList())
            _judged.Remove(id);
    }

    private void CheckProcess(Process process, ProgramRules rules, bool hasWindow)
    {
        // The name is compared too, because Windows gives the number of an ended program to a new one.
        var name = process.ProcessName;
        if (!_judged.TryGetValue(process.Id, out var known) || known.Name != name)
        {
            var path = PathOf(process.Id);
            known = (name, rules.Judge(name, path), ProgramRules.IsBrowser(name, path));
            _judged[process.Id] = known;
        }

        if (known.Verdict == ProgramVerdict.Allowed || (known.Verdict == ProgramVerdict.BlockedWindow && !hasWindow))
            return;

        var page = known.Verdict == ProgramVerdict.BlockedName && known.IsBrowser ? WebWindowRules.PageIn(ProcessCommandLine.Of(process.Id)) : null;
        try
        {
            process.Kill();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            // It runs with more rights than this client (possible when the player's account is not an administrator).
            ClientLog.ErrorThrottled($"ProgramBlocker ({name})", ex);
            return;
        }

        if (page is not null && ShowInWebWindow(page))
            return;

        if (hasWindow || known.Verdict == ProgramVerdict.BlockedFolder)
            Closed?.Invoke(name);
    }

    /// <summary>A browser that starts itself a second time (Edge does, to get rid of admin rights) must not load the login twice.</summary>
    private bool ShowInWebWindow(string page)
    {
        var now = Environment.TickCount64;
        if (_lastPage.Page == page && now - _lastPage.Time < 5000)
            return true;

        if (!WebWindowPipe.Send(page))
            return false;

        _lastPage = (page, now);
        return true;
    }

    /// <summary>Full path of a running program, or null when Windows does not tell.</summary>
    private static string? PathOf(int processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero)
            return null;

        try
        {
            var path = new StringBuilder(1024);
            var length = path.Capacity;
            return QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString() : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private const int ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(int access, bool inherit, int processId);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int length);
}
