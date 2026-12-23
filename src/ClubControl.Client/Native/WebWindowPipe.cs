using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ClubControl.Client.Services;

namespace ClubControl.Client.Native;

/// <summary>
/// How the client tells the game screen program to show a web page: it closes the browser that was started for it, but has too many
/// rights to open a web page itself. One line with the address per connection. Compiled into both programs.
/// </summary>
public static class WebWindowPipe
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    // Pipes are shared by everybody who is logged on to the PC; the game screen is not.
    private static string Name
    {
        get
        {
            using var me = Process.GetCurrentProcess();
            return "ClubControl.WebWindow." + me.SessionId;
        }
    }

    /// <summary>False when the game screen is not running, so nobody will show the page.</summary>
    public static bool Send(string address)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // "Identification": whoever is at the other end may see who we are, but never act with the client's admin rights.
                using var pipe = new NamedPipeClientStream(".", Name, PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Identification);
                pipe.Connect((int)Patience.TotalMilliseconds);
                pipe.Write(Encoding.UTF8.GetBytes(address + "\n")); // what is written stays readable after this side has closed
                return true;
            }
            catch (IOException) when (attempt < 3)
            {
                Thread.Sleep(100); // the other side was just getting ready for the next one
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
            {
                ClientLog.ErrorThrottled("WebWindowPipe.Send", ex);
                return false;
            }
        }
    }

    /// <summary>For the game screen program: calls <paramref name="open"/> for every address until the program ends.</summary>
    public static async Task ListenAsync(Action<string> open)
    {
        while (true)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(Name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await pipe.WaitForConnectionAsync();

                // Somebody who connects and says nothing must not keep the next one waiting.
                using var patience = new CancellationTokenSource(Patience);
                using var reader = new StreamReader(pipe, Encoding.UTF8);
                if (await reader.ReadLineAsync(patience.Token) is { Length: > 0 } address)
                    open(address);
            }
            catch (OperationCanceledException)
            {
                // the next one, please
            }
            catch (Exception ex)
            {
                ClientLog.ErrorThrottled("WebWindowPipe.Listen", ex);
                await Task.Delay(TimeSpan.FromSeconds(1));
            }
        }
    }
}
