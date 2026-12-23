using System;
using System.Threading;

namespace ClubControl.Client.Native;

/// <summary>Runs something on a thread of its own in the mode Windows' shortcut functions need ("STA"), and waits for it.</summary>
public static class StaThread
{
    public static T Run<T>(Func<T> action)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            return action();

        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        return error is null ? result : throw new InvalidOperationException(error.Message, error);
    }
}
