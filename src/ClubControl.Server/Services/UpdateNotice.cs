using System;
using System.Threading;
using System.Threading.Tasks;
using ClubControl.Shared;

namespace ClubControl.Server.Services;

/// <summary>
/// Remembers whether a newer version has been released, for the "Update available" chip on the main panel.
/// Asks GitHub once a day (an hour later again if it could not be reached). It only ever suggests: nothing
/// is downloaded, and without internet nothing is shown.
/// </summary>
public class UpdateNotice
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromDays(1);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromHours(1);

    // Counted from when Windows started, not by the clock: a wrong clock that is corrected later would put the next check years away.
    private TimeSpan _nextCheck = TimeSpan.Zero;

    private static TimeSpan Now => TimeSpan.FromMilliseconds(Environment.TickCount64);

    /// <summary>The released version that is newer than this server, or null.</summary>
    public Version? NewVersion { get; private set; }

    /// <summary>Call as often as you like: it returns at once until a check is due. Never throws.</summary>
    public async Task CheckIfDueAsync()
    {
        if (Now < _nextCheck)
            return;

        // Set before waiting, so calls made while this one is still asking do nothing.
        _nextCheck = Now + RetryInterval;

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var release = await new ServerUpdater().CheckAsync(timeout.Token);

            NewVersion = release.IsComplete && ServerUpdateRelease.IsNewer(ServerUpdater.InstalledVersion, release.Version)
                ? release.Version
                : null;

            if (release.IsComplete)
                _nextCheck = Now + CheckInterval;
        }
        catch (Exception)
        {
            // No internet or GitHub unavailable: not a problem of the club, try again in an hour.
        }
    }
}
