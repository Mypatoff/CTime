using System;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;
using ClubControl.Client.Services;
using ClubControl.Shared;

namespace ClubControl.Shell.Services;

/// <summary>
/// The window for web pages that programs open, seen from the game screen. It is this program a second time (<see cref="Argument"/>), so that a web page
/// that hangs or crashes never takes the game screen with it. The addresses go through its standard input; when that ends, because the
/// game screen closes it or is gone itself, the window closes too. Used on the UI thread only.
/// </summary>
public sealed class WebWindowProcess
{
    public const string Argument = "--web-window";

    private Process? _process;

    public bool IsOpen => _process is { HasExited: false };

    public void Show(string page)
    {
        if (!WebWindowRules.CanOpen(page))
            return;

        try
        {
            if (!IsOpen)
            {
                _process?.Dispose();
                _process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, Argument)
                {
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                })!;
            }

            _process!.StandardInput.WriteLine(page);
            _process.StandardInput.Flush();
        }
        catch (Exception ex)
        {
            ClientLog.ErrorThrottled("WebWindowProcess.Show", ex);
        }
    }

    public void Close()
    {
        if (_process is not { } process)
            return;

        _process = null;
        Task.Run(() =>
        {
            using (process)
            {
                try
                {
                    process.StandardInput.Dispose();
                    if (!process.WaitForExit(TimeSpan.FromSeconds(5)))
                        process.Kill(entireProcessTree: true); // it hangs
                }
                catch (Exception ex)
                {
                    ClientLog.ErrorThrottled("WebWindowProcess.Close", ex);
                }
            }
        });
    }
}
