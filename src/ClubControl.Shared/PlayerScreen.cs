namespace ClubControl.Shared;

/// <summary>
/// The lock screen and the game screen are drawn for a screen 1080 units high and then made larger or smaller as a whole, so they
/// look the same on every monitor.
/// </summary>
public static class PlayerScreen
{
    private const double DesignHeight = 1080;
    private const double SmallestDesignWidth = 1300; // a monitor standing upright: everything gets smaller instead of being cut off

    /// <summary>How much larger (above 1) or smaller (below 1) than designed.</summary>
    public static double Scale(double width, double height) =>
        width <= 0 || height <= 0 ? 1 : Math.Min(height / DesignHeight, width / SmallestDesignWidth);
}
