namespace ClubControl.Shared;

/// <summary>A colour without depending on Windows' own types, so this can be tested anywhere.</summary>
public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>What the game screen reads from the pixels of a game's icon (4 bytes each: blue, green, red, alpha).</summary>
public static class IconPixels
{
    /// <summary>For icons without a colour of their own (black, grey, white).</summary>
    public static readonly Rgb WhiteLight = new(0xD5, 0xDC, 0xE8);

    private const int Hues = 24;

    /// <summary>
    /// The part of the picture that is really used. Windows puts the small icon of an old game into a corner of a large empty
    /// picture, and many icons have empty edges.
    /// </summary>
    public static (int X, int Y, int Width, int Height) Content(byte[] pixels, int width, int height)
    {
        int left = width, top = height, right = -1, bottom = -1;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (pixels[(y * width + x) * 4 + 3] <= 16)
                    continue;

                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = y;
            }
        }

        return right < 0 ? (0, 0, 0, 0) : (left, top, right - left + 1, bottom - top + 1);
    }

    /// <summary>The colour the room is lit in for this icon: its main colour, made as bright as a lamp.</summary>
    public static Rgb Light(byte[] pixels)
    {
        // Every pixel votes for its hue; the stronger its colour, the more it counts. Black, white and grey do not vote.
        var votes = new double[Hues];
        double red = 0, green = 0, blue = 0;
        var visible = 0;
        for (var i = 0; i + 3 < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 128)
                continue;

            visible++;
            votes[HueOf(pixels, i)] += Strength(pixels, i);
        }

        var best = 0;
        for (var hue = 1; hue < Hues; hue++)
        {
            if (WithNeighbours(votes, hue) > WithNeighbours(votes, best))
                best = hue;
        }

        var total = WithNeighbours(votes, best);
        if (total < visible * 0.02 || total <= 0)
            return WhiteLight;

        for (var i = 0; i + 3 < pixels.Length; i += 4)
        {
            var distance = Math.Abs(HueOf(pixels, i) - best);
            if (pixels[i + 3] < 128 || Math.Min(distance, Hues - distance) > 1)
                continue;

            var strength = Strength(pixels, i) / total;
            blue += pixels[i] * strength;
            green += pixels[i + 1] * strength;
            red += pixels[i + 2] * strength;
        }

        return AsLight(red, green, blue);
    }

    /// <summary>The same colour as a dark surface, for the plate behind a small icon.</summary>
    public static Rgb Dark(Rgb light) => new((byte)(light.R * 0.36), (byte)(light.G * 0.36), (byte)(light.B * 0.36));

    /// <summary>How bright the eye sees a colour, 0 to 1 (WCAG relative luminance).</summary>
    public static double Luminance(Rgb color)
    {
        static double Linear(byte value)
        {
            var part = value / 255.0;
            return part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }

    private static Rgb AsLight(double red, double green, double blue)
    {
        // As bright as it gets, and never a completely pure colour: that looks like a signal, not like a lamp.
        var brightest = Math.Max(red, Math.Max(green, blue));
        double Lit(double value) => Math.Max(value / brightest, 0.2) * 245;
        red = Lit(red);
        green = Lit(green);
        blue = Lit(blue);

        // Dark text must be readable on it (the Play button). Blue and violet need some white for that.
        for (var step = 0; ; step++)
        {
            var white = step * 0.05;
            byte Mixed(double value) => (byte)Math.Round(value + (255 - value) * white);
            var light = new Rgb(Mixed(red), Mixed(green), Mixed(blue));
            if (Luminance(light) >= 0.25 || step == 20)
                return light;
        }
    }

    private static double WithNeighbours(double[] votes, int hue) =>
        votes[(hue + Hues - 1) % Hues] + votes[hue] + votes[(hue + 1) % Hues];

    private static double Strength(byte[] pixels, int i)
    {
        double max = Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2]));
        double min = Math.Min(pixels[i], Math.Min(pixels[i + 1], pixels[i + 2]));
        if (max < 45)
            return 0; // black

        var saturation = (max - min) / max;
        return saturation < 0.25 ? 0 : saturation * saturation * max / 255;
    }

    private static int HueOf(byte[] pixels, int i)
    {
        double blue = pixels[i], green = pixels[i + 1], red = pixels[i + 2];
        var max = Math.Max(red, Math.Max(green, blue));
        var range = max - Math.Min(red, Math.Min(green, blue));
        if (range == 0)
            return 0;

        var sixth = max == red ? (green - blue) / range
            : max == green ? 2 + (blue - red) / range
            : 4 + (red - green) / range;
        return ((int)Math.Round(sixth * Hues / 6) + Hues) % Hues;
    }
}
