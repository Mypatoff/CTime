using System;
using System.Threading;

namespace ClubControl.Client.Native;

/// <summary>
/// The one thing the client says to the game screen program: "open the Windows desktop" (staff opened the PC for repair).
/// The program has to do it, not the client, so that explorer.exe runs with the player's normal rights. The named event is
/// made by the game screen program, so it also shows whether that program is running. Compiled into both programs.
/// </summary>
public static class GameScreenSignal
{
    private const string Name = @"Local\ClubControl.GameScreen.OpenDesktop";

    /// <summary>For the game screen program. Null when a copy of it is already running.</summary>
    public static EventWaitHandle? Create()
    {
        var signal = new EventWaitHandle(false, EventResetMode.AutoReset, Name, out var isFirst);
        if (isFirst)
            return signal;

        signal.Dispose();
        return null;
    }

    public static bool IsRunning() => WithSignal(_ => { });

    /// <summary>False when the game screen is not running, so nobody heard it.</summary>
    public static bool AskForDesktop() => WithSignal(signal => signal.Set());

    private static bool WithSignal(Action<EventWaitHandle> action)
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(Name, out var signal))
                return false;

            using (signal)
                action(signal);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true; // it exists (that is what was asked), it just belongs to somebody else
        }
    }
}
