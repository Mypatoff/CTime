using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClubControl.Client.Native;
using ClubControl.Client.Services;
using ClubControl.Shared;

namespace ClubControl.Shell.Services;

public enum GameStatus
{
    Ready,
    Starting,
    Failed
}

/// <summary>One game on the game screen: its icon, the light that belongs to it, and what happens after Play.</summary>
public sealed class GameTile : INotifyPropertyChanged
{
    /// <summary>The light when no game is selected; also the colour of the lock screen.</summary>
    public static readonly Color ClubLight = Color.FromRgb(0x4F, 0x8D, 0xFF);

    private const double TileSize = 84;

    private static readonly HashSet<string> Logged = new(StringComparer.OrdinalIgnoreCase);

    private GameStatus _status;
    private bool _isSelected;

    public GameTile(string path)
    {
        Path = path;
        Name = GameEntries.NameOf(path);

        // Large icons fill the tile. A small one (old games have 32 or 48 pixels) would only be blurred, so it stays small on a plate.
        var large = Cropped(IconLoader.LoadLarge(path));
        if (large is not null && Math.Max(large.PixelWidth, large.PixelHeight) > 64)
        {
            Icon = large;
            IconSize = TileSize;
            IconPlace = VerticalAlignment.Bottom;
            Light = LightOf(large);
            Silhouette = Frozen(new ImageBrush(large) { Stretch = Stretch.Uniform, AlignmentY = AlignmentY.Bottom });
            return;
        }

        var small = IconLoader.Load(path);
        Icon = small;
        IconSize = 48;
        IconPlace = VerticalAlignment.Center;
        Light = small is null ? ClubLight : LightOf(small);
        Letter = small is null && Name.Length > 0 ? Name[..1].ToUpperInvariant() : "";
        var dark = IconPixels.Dark(new Rgb(Light.R, Light.G, Light.B));
        Plate = Frozen(new SolidColorBrush(Color.FromRgb(dark.R, dark.G, dark.B)));
        Silhouette = Frozen(new DrawingBrush(new GeometryDrawing(Brushes.Black, null, new RectangleGeometry(new Rect(0, 0, TileSize, TileSize), 15, 15))));
    }

    public string Path { get; }
    public string Name { get; }

    public ImageSource? Icon { get; }
    public double IconSize { get; }
    public VerticalAlignment IconPlace { get; }

    /// <summary>Behind a small icon; null when the icon fills the tile.</summary>
    public Brush? Plate { get; }

    /// <summary>Instead of an icon, when there is none at all.</summary>
    public string Letter { get; } = "";

    /// <summary>The shape of the tile, so that only the icon gets darker while it is not selected, not the wall around it.</summary>
    public Brush Silhouette { get; }

    /// <summary>The colour of the room while this game is selected.</summary>
    public Color Light { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    /// <summary>For a few seconds "starting" or "failed", so the player sees that something happened.</summary>
    public GameStatus Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>Starts the game. Asking again while it is starting does nothing.</summary>
    public async void Start()
    {
        if (Status != GameStatus.Ready)
            return;

        try
        {
            Status = GameStatus.Starting;

            if (WebPage() is { } page)
            {
                ((App)Application.Current).OpenWebPage(page);
                await Task.Delay(TimeSpan.FromSeconds(3));
                Status = GameStatus.Ready;
                return;
            }

            // Old games look for their files (CS 1.6: its maps) in the folder they are started in.
            var shortcut = ShortcutTarget.Read(Path);
            var folder = GameEntries.StartFolder(shortcut?.StartIn, shortcut?.Program, Directory.Exists);

            // For a game that starts but misses its files: this line shows what it was started with. Once per game, so the log stays small.
            if (Logged.Add(Path))
                ClientLog.Info("GameTile.Start", shortcut is null ? Path
                    : $"{Path} -> {shortcut.Program} {shortcut.Arguments} (Start in: \"{shortcut.StartIn}\", used: \"{folder}\")");

            // Windows says so when a program is gone; the command line that runs a script would only end without a word.
            var isScript = shortcut is not null && ScriptFile.Is(shortcut.Program);
            if (isScript && !File.Exists(shortcut!.Program))
                throw new FileNotFoundException("The script is gone.", shortcut.Program);

            var start = isScript
                ? ScriptFile.StartInfo(shortcut!.Program, shortcut.Arguments, folder)
                : new ProcessStartInfo(Path) { UseShellExecute = true, WorkingDirectory = folder };
            Process.Start(start)?.Dispose();

            await Task.Delay(TimeSpan.FromSeconds(8));
        }
        catch (Exception ex)
        {
            ClientLog.ErrorThrottled("GameTile.Start " + Name, ex);
            Status = GameStatus.Failed;
            await Task.Delay(TimeSpan.FromSeconds(4));
        }

        Status = GameStatus.Ready;
    }

    /// <summary>The address when this is a link to a page our own web window shows (FACEIT).</summary>
    private string? WebPage()
    {
        if (!Path.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
            return null;

        var url = GameEntries.UrlOf(File.ReadAllText(Path));
        return WebWindowRules.IsLikeAGame(url) ? url : null;
    }

    // ---- the icon's pixels ----

    /// <summary>Without its empty edges, so that it really stands on the strip.</summary>
    private static BitmapSource? Cropped(BitmapSource? icon)
    {
        if (icon is null)
            return null;

        var (x, y, width, height) = IconPixels.Content(PixelsOf(icon), icon.PixelWidth, icon.PixelHeight);
        return width == 0 ? null : Frozen(new CroppedBitmap(icon, new Int32Rect(x, y, width, height)));
    }

    private static Color LightOf(BitmapSource icon)
    {
        var light = IconPixels.Light(PixelsOf(icon));
        return Color.FromRgb(light.R, light.G, light.B);
    }

    private static byte[] PixelsOf(BitmapSource icon)
    {
        var picture = new FormatConvertedBitmap(icon, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
        return pixels;
    }

    private static T Frozen<T>(T value) where T : Freezable
    {
        value.Freeze();
        return value;
    }
}
