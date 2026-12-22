using System;
using System.Diagnostics;
using System.Threading.Tasks;
using ClubControl.Shared;

namespace ClubControl.Client.Services;

/// <summary>Starts a program with the player's normal rights, although the client itself runs with the highest ones (see <see cref="NormalRightsTask"/>).</summary>
public static class NormalRights
{
    public static void StartInBackground(string exePath) => Task.Run(() =>
    {
        try
        {
            if (!Environment.IsPrivilegedProcess)
            {
                Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = false })?.Dispose();
                return;
            }

            var result = PowerShellScript.Run(NormalRightsTask.BuildScript(exePath));
            if (result is not { ExitCode: 0 })
                ClientLog.Info("NormalRights", $"Could not start {exePath}: {result?.Errors ?? "timed out"}");
        }
        catch (Exception ex)
        {
            ClientLog.ErrorThrottled("NormalRights", ex);
        }
    });
}
