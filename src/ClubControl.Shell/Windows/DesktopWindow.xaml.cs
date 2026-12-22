using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using ClubControl.Shared;
using ClubControl.Shell.Native;
using ClubControl.Shell.Resources;
using ClubControl.Shell.Services;

namespace ClubControl.Shell.Windows;

/// <summary>The background of one monitor, always behind every other window. On the main monitor it shows the chosen games.</summary>
public partial class DesktopWindow : Window
{
    private readonly System.Drawing.Rectangle _bounds;
    private readonly bool _showsGames;
    private bool _mayClose;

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

        if (!showsGames)
            Content1.Visibility = Visibility.Collapsed;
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

        // A game that was uninstalled just disappears.
        var games = config.Games.Where(File.Exists).Select(path => new GameTile(path)).OrderBy(tile => tile.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        ClubNameText.Text = config.ClubName;
        Games.ItemsSource = games;
        MessageText.Text = games.Count == 0 ? Strings.Get("NoGames") : "";
    }

    public void ShowMessage(string text) => MessageText.Text = text;

    private void OnGameDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && (sender as FrameworkElement)?.DataContext is GameTile tile)
            tile.Start();
    }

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
