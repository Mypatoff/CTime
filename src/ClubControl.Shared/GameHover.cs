namespace ClubControl.Shared;

/// <summary>
/// A game is selected as soon as the mouse is on it. On the way up to the Play button, though, the mouse crosses other games; if they
/// were selected too, Play would start the wrong one. So a mouse that moves upwards has to stay on a game for a moment first.
/// </summary>
public static class GameHover
{
    private static readonly TimeSpan OnTheWay = TimeSpan.FromMilliseconds(220);

    // The Play button is far to the side, so already a slightly rising path leads there.
    private const double Rising = 0.12;

    /// <param name="x">How far the mouse just moved to the right (negative: to the left).</param>
    /// <param name="y">How far it moved down (negative: up).</param>
    public static TimeSpan Delay(double x, double y) =>
        y < -3 && -y > Math.Abs(x) * Rising ? OnTheWay : TimeSpan.Zero;
}
