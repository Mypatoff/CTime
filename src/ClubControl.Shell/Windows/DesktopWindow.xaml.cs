using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ClubControl.Client.Look;
using ClubControl.Shared;
using ClubControl.Shell.Native;
using ClubControl.Shell.Resources;
using ClubControl.Shell.Services;

namespace ClubControl.Shell.Windows;

/// <summary>
/// The background of one monitor, always behind every other window. On the main monitor it shows the games: they stand on a light
/// strip, and the whole room takes the colour of the one the mouse is on. The Play button or a double-click starts it.
/// </summary>
public partial class DesktopWindow : Window
{
    private const double SideMargin = 80;

    private readonly System.Drawing.Rectangle _bounds;
    private readonly bool _showsGames;
    private readonly SolidColorBrush _playBrush = new();
    private readonly List<LightStrip> _shelfStrips = new();

    private List<GameTile> _games = new();
    private GameTile? _selected;
    private GameShelves _layout = GameShelves.For(0, 0);
    private bool _mayClose;

    // The game under the mouse; it becomes the selected one at once or after a moment (GameHover).
    private readonly DispatcherTimer _hoverTimer = new();
    private GameTile? _hovered;
    private (Point Place, long Time) _mouseBefore, _mouseLately;

    /// <summary>Another game was selected on the main monitor: everything else that is lit gets the same colour.</summary>
    public event Action<Color>? LightChanged;

    public bool ShowsGames => _showsGames;

    public DesktopWindow(System.Drawing.Rectangle bounds, bool showsGames)
    {
        InitializeComponent();
        _bounds = bounds;
        _showsGames = showsGames;

        // Roughly the right place already; OnSourceInitialized sets the exact one in real pixels.
        Left = bounds.Left;
        Top = bounds.Top;
        Width = bounds.Width;
        Height = bounds.Height;

        PlayButton.Background = _playBrush;
        if (!showsGames)
            Content1.Visibility = Visibility.Collapsed;

        SizeChanged += (_, e) =>
        {
            var scale = PlayerScreen.Scale(e.NewSize.Width, e.NewSize.Height);
            Root.LayoutTransform = new ScaleTransform(scale, scale);
            BuildShelves();
        };
        Light(GameTile.ClubLight, x: null, animate: false);

        Root.PreviewMouseMove += (_, e) => RememberMouse(e.GetPosition(Root));
        _hoverTimer.Tick += (_, _) => SelectHovered();
        Closed += (_, _) => _hoverTimer.Stop();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowStyles.MakeDesktop(this, _bounds);
    }

    public void Render(GameScreenConfig config)
    {
        if (!_showsGames)
            return;

        ClubNameText.Text = config.ClubName;
        PcNumberText.Text = config.PcNumber is { } number ? Strings.Format("PcNumberFormat", number) : "";

        // A game that was uninstalled just disappears. The others keep their tile, so one that is starting right now goes on.
        var known = _games.ToDictionary(tile => tile.Path, StringComparer.OrdinalIgnoreCase);
        _games = config.Games.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => known.TryGetValue(path, out var tile) ? tile : NewTile(path))
            .OrderBy(tile => tile.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        ShowMessage(_games.Count == 0 ? Strings.Get("NoGames") : "");
        BuildShelves();
        Select(_games.Find(tile => tile == _selected) ?? _games.FirstOrDefault(), animate: false);
    }

    /// <summary>Instead of the games. An empty text brings them back.</summary>
    public void ShowMessage(string text)
    {
        MessageText.Text = text;
        Hero.Visibility = Shelves.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Light(Color color, double? x, bool animate)
    {
        Wall.Light(color, x, animate);
        foreach (var strip in _shelfStrips.Append(Strip))
            strip.Light(color, animate);
        Motion.Fade(_playBrush, SolidColorBrush.ColorProperty, color, animate);
    }

    /// <summary>A game covers the screen: nothing may move behind it.</summary>
    public void StopMotion() => Strip.Run(false);

    // ---- the games ----

    private GameTile NewTile(string path)
    {
        var tile = new GameTile(path);
        tile.PropertyChanged += (_, e) =>
        {
            if (tile != _selected || e.PropertyName != nameof(GameTile.Status))
                return;

            ShowStatus();
            SelectHovered(); // the mouse may have gone to another game while this one was starting
        };
        return tile;
    }

    private void Select(GameTile? tile, bool animate)
    {
        if (_selected is not null && _selected != tile)
            _selected.IsSelected = false;

        _selected = tile;
        if (tile is null)
            Light(GameTile.ClubLight, x: null, animate);
        else
        {
            tile.IsSelected = true;
            TitleText.Text = tile.Name;
            Light(tile.Light, SideMargin + _layout.CenterOf(_games.IndexOf(tile)), animate);
        }

        ShowStatus();
        LightChanged?.Invoke(tile?.Light ?? GameTile.ClubLight);
    }

    /// <summary>The Play button and the strip show what the selected game is doing.</summary>
    private void ShowStatus()
    {
        var status = _selected?.Status ?? GameStatus.Ready;
        PlayButton.Content = Strings.Get(status switch
        {
            GameStatus.Starting => "Starting",
            GameStatus.Failed => "StartFailed",
            _ => "Play"
        });
        Strip.Run(status == GameStatus.Starting && Motion.IsWelcome);
    }

    /// <summary>The lowest shelf is the light strip itself; more shelves hang above it, each with its own strip.</summary>
    private void BuildShelves()
    {
        Shelves.Children.Clear();
        _shelfStrips.Clear();
        OnTileLeave(this, null); // the tile under the mouse is a new one now, and it reports the mouse again

        var scale = PlayerScreen.Scale(ActualWidth, ActualHeight);
        if (ActualWidth <= 0 || _games.Count == 0)
            return;

        _layout = GameShelves.For(_games.Count, ActualWidth / scale - 2 * SideMargin);
        var below = GameShelves.BelowShelf * _layout.Size;
        Shelves.Margin = new Thickness(0, 0, 0, Wall.FloorHeight - below);

        for (var row = 0; row < _layout.Rows; row++)
        {
            var shelf = new Grid { Height = GameShelves.AboveShelf * _layout.Size + below };
            shelf.Children.Add(new ItemsControl
            {
                ItemsSource = _games.Skip(row * _layout.Columns).Take(_layout.Columns).ToList(),
                ItemTemplate = (DataTemplate)FindResource("TileTemplate"),
                ItemsPanel = (ItemsPanelTemplate)FindResource("RowPanel"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(SideMargin, 0, 0, 0),
                Focusable = false,
                LayoutTransform = new ScaleTransform(_layout.Size, _layout.Size)
            });

            if (row < _layout.Rows - 1)
            {
                var strip = new LightStrip { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, below), Opacity = 0.7 };
                shelf.Children.Add(strip);
                _shelfStrips.Add(strip);
            }

            Shelves.Children.Add(shelf);
        }

        if (_selected is not null && _games.Contains(_selected))
            Light(_selected.Light, SideMargin + _layout.CenterOf(_games.IndexOf(_selected)), animate: false);
    }

    // ---- the mouse ----

    private void OnTileEnter(object sender, MouseEventArgs e)
    {
        _hovered = (sender as FrameworkElement)?.DataContext as GameTile;

        var moved = e.GetPosition(Root) - _mouseBefore.Place;
        var delay = GameHover.Delay(moved.X, moved.Y);
        if (delay == TimeSpan.Zero)
        {
            SelectHovered();
            return;
        }

        _hoverTimer.Stop();
        _hoverTimer.Interval = delay;
        _hoverTimer.Start();
    }

    private void OnTileLeave(object sender, MouseEventArgs? e)
    {
        _hovered = null;
        _hoverTimer.Stop();
    }

    private void SelectHovered()
    {
        _hoverTimer.Stop();

        // While a game is starting, the screen keeps showing that one; the player only moves the mouse out of the way.
        if (_hovered is not null && _hovered != _selected && _selected?.Status is null or GameStatus.Ready)
            Select(_hovered, animate: true);
    }

    /// <summary>Where the mouse was a moment ago. One step of the mouse is only a pixel or two, too little to tell the direction.</summary>
    private void RememberMouse(Point place)
    {
        var now = Environment.TickCount64;
        if (now - _mouseLately.Time < 30)
            return;

        _mouseBefore = _mouseLately;
        _mouseLately = (place, now);
    }

    /// <summary>For a click that comes before the moment is over, and to look at another game while one is starting.</summary>
    private void OnTileClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is GameTile tile && tile != _selected)
            Select(tile, animate: true);
    }

    private void OnTileDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && (sender as FrameworkElement)?.DataContext is GameTile tile)
            tile.Start();
    }

    private void OnPlay(object sender, RoutedEventArgs e) => _selected?.Start();

    public void CloseForReal()
    {
        _mayClose = true;
        Close();
    }

    /// <summary>Alt+F4 on the background must not leave a black screen.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = !_mayClose;
        base.OnClosing(e);
    }
}
