namespace ClubControl.Shared;

/// <summary>
/// How the games are arranged: in rows ("shelves") that stand above each other. A few games get one shelf with large icons; the more
/// games, the more shelves, and only then smaller icons. All in units of the 1080 high design (see <see cref="PlayerScreen"/>).
/// </summary>
/// <param name="Columns">Games on one shelf.</param>
/// <param name="Size">1 = icons as large as designed.</param>
public readonly record struct GameShelves(int Columns, int Rows, double Size)
{
    public const double TileWidth = 176;

    /// <summary>From the top of a selected icon to the shelf it stands on.</summary>
    public const double AboveShelf = 140;

    /// <summary>The name under the shelf, and some air.</summary>
    public const double BelowShelf = 64;

    // More shelves than this at a size would push the name of the game and the Play button off the screen.
    private static readonly (double Size, int MaxRows)[] Steps = { (1, 2), (0.85, 3), (0.7, 3), (0.55, 4), (0.45, 5) };

    public static GameShelves For(int games, double width)
    {
        var result = new GameShelves(1, 0, 1);
        if (games <= 0)
            return result;

        foreach (var (size, maxRows) in Steps)
        {
            var fits = Math.Max(1, (int)(width / (TileWidth * size)));
            var rows = RoundUp(games, fits);
            result = new GameShelves(RoundUp(games, rows), rows, size); // evenly filled, not one full shelf and one lonely game
            if (rows <= maxRows)
                break;
        }

        return result;
    }

    /// <summary>The middle of a game's icon, measured from the left end of the shelves.</summary>
    public double CenterOf(int index) => (index % Columns + 0.5) * TileWidth * Size;

    private static int RoundUp(int value, int divisor) => (value + divisor - 1) / divisor;
}
