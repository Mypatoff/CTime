using ClubControl.Shared;

namespace ClubControl.Tests;

/// <summary>The maths behind the look of the lock screen and the game screen: scaling, shelves, colours from icons.</summary>
public class PlayerScreenTests
{
    [Theory]
    [InlineData(1920, 1080, 1)]
    [InlineData(2560, 1440, 1.3333)]
    [InlineData(1366, 768, 0.7111)]
    [InlineData(1080, 1920, 0.8308)] // standing upright: the width decides
    [InlineData(0, 0, 1)]            // before Windows has given the window a size
    public void Everything_is_scaled_to_the_monitor(double width, double height, double expected) =>
        Assert.Equal(expected, PlayerScreen.Scale(width, height), 3);

    // ---- shelves ----

    [Theory]
    [InlineData(1, 1, 1, 1)]
    [InlineData(10, 10, 1, 1)]
    [InlineData(11, 6, 2, 1)]     // evenly filled: 6 and 5, not 10 and 1
    [InlineData(20, 10, 2, 1)]
    [InlineData(21, 11, 2, 0.85)] // now the icons get smaller
    [InlineData(33, 11, 3, 0.85)]
    [InlineData(34, 12, 3, 0.7)]
    public void More_games_get_more_shelves_and_then_smaller_icons(int games, int columns, int rows, double size) =>
        Assert.Equal(new GameShelves(columns, rows, size), GameShelves.For(games, 1760));

    [Fact]
    public void Every_game_has_a_place_and_the_play_button_stays_on_the_screen()
    {
        foreach (var width in new[] { 1140.0, 1280, 1760, 2400 })
        {
            for (var games = 1; games <= 60; games++)
            {
                var shelves = GameShelves.For(games, width);

                Assert.True(shelves.Columns * shelves.Rows >= games);
                Assert.True(shelves.Columns * GameShelves.TileWidth * shelves.Size <= width, $"{games} games are wider than {width}");

                // 1080 high, minus the floor (174), the top line (116) and the name with its button (285).
                var height = (shelves.Rows - 1) * (GameShelves.AboveShelf + GameShelves.BelowShelf) * shelves.Size
                    + GameShelves.AboveShelf * shelves.Size;
                Assert.True(height <= 1080 - 174 - 116 - 285, $"{games} games at {width} are {height} high");
            }
        }
    }

    [Fact]
    public void No_games_need_no_shelf() => Assert.Equal(0, GameShelves.For(0, 1760).Rows);

    [Fact]
    public void The_light_goes_to_the_middle_of_the_icon()
    {
        var shelves = new GameShelves(6, 2, 1);

        Assert.Equal(88, shelves.CenterOf(0));
        Assert.Equal(88 + 176, shelves.CenterOf(1));
        Assert.Equal(88, shelves.CenterOf(6)); // first one of the second shelf
    }

    // ---- the mouse ----

    [Theory]
    [InlineData(120, 0, false)]     // along the shelf
    [InlineData(-120, -8, false)]   // a hand never moves perfectly straight
    [InlineData(0, 60, false)]      // coming down from the name
    [InlineData(0, 0, false)]       // the mouse was there already
    [InlineData(-150, -31, true)]   // from the last game straight to the Play button
    [InlineData(-5, -80, true)]     // straight up
    public void Only_on_the_way_up_to_the_play_button_a_game_waits_before_it_is_selected(double x, double y, bool waits) =>
        Assert.Equal(waits, GameHover.Delay(x, y) > TimeSpan.Zero);

    // ---- icons ----

    private static byte[] Picture(int width, int height, Func<int, int, (byte R, byte G, byte B, byte A)> pixel)
    {
        var result = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var (r, g, b, a) = pixel(x, y);
                var i = (y * width + x) * 4;
                (result[i], result[i + 1], result[i + 2], result[i + 3]) = (b, g, r, a);
            }
        }
        return result;
    }

    [Fact]
    public void A_small_icon_in_the_corner_of_a_large_picture_is_found()
    {
        var picture = Picture(256, 256, (x, y) => x is >= 4 and < 44 && y is >= 2 and < 48 ? ((byte)90, (byte)120, (byte)40, (byte)255) : default);

        Assert.Equal((4, 2, 40, 46), IconPixels.Content(picture, 256, 256));
        Assert.Equal((0, 0, 0, 0), IconPixels.Content(new byte[16 * 16 * 4], 16, 16));
    }

    [Fact]
    public void The_light_has_the_main_colour_of_the_icon_not_its_background()
    {
        // Mostly black and white with an orange sign, and one blue pixel line.
        var light = IconPixels.Light(Picture(40, 40, (x, y) =>
            y == 0 ? ((byte)0, (byte)60, (byte)255, (byte)255)
            : x is > 12 and < 26 && y > 14 && y < 26 ? ((byte)222, (byte)120, (byte)20, (byte)255)
            : x < 20 ? ((byte)0, (byte)0, (byte)0, (byte)255)
            : ((byte)255, (byte)255, (byte)255, (byte)255)));

        Assert.True(light.R > light.G && light.G > light.B, light.ToString());
        Assert.True(light.R >= 240, "a lamp is bright");
    }

    [Fact]
    public void Red_on_both_sides_of_the_colour_circle_counts_together()
    {
        // Half the red leans to pink, half to orange; together they beat the green.
        var light = IconPixels.Light(Picture(30, 10, (x, _) =>
            x < 9 ? ((byte)230, (byte)20, (byte)50, (byte)255) : x < 18 ? ((byte)230, (byte)50, (byte)20, (byte)255) : ((byte)20, (byte)230, (byte)20, (byte)255)));

        Assert.True(light.R > light.G && light.R > light.B, light.ToString());
    }

    [Fact]
    public void An_icon_without_colour_gives_white_light()
    {
        Assert.Equal(IconPixels.WhiteLight, IconPixels.Light(Picture(16, 16, (x, _) => ((byte)(x * 15), (byte)(x * 15), (byte)(x * 15), (byte)255))));
        Assert.Equal(IconPixels.WhiteLight, IconPixels.Light(new byte[16 * 16 * 4])); // completely transparent
        Assert.Equal(IconPixels.WhiteLight, IconPixels.Light(Array.Empty<byte>()));
    }

    [Fact]
    public void Dark_text_is_readable_on_every_light()
    {
        for (var r = 0; r <= 255; r += 51)
        for (var g = 0; g <= 255; g += 51)
        for (var b = 0; b <= 255; b += 51)
        {
            var light = IconPixels.Light(Picture(4, 4, (_, _) => ((byte)r, (byte)g, (byte)b, (byte)255)));
            var contrast = (IconPixels.Luminance(light) + 0.05) / (IconPixels.Luminance(new Rgb(0x10, 0x11, 0x16)) + 0.05);

            Assert.True(contrast >= 4.5, $"({r}, {g}, {b}) became {light}: contrast {contrast:0.0}");
        }
    }
}
