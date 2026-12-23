using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ClubControl.Client.Resources;
using ClubControl.Client.Services;
using ClubControl.Shared;
using Microsoft.Win32;

namespace ClubControl.Client.Windows;

/// <summary>Staff tick the games players see on the game screen of this PC. Opens by itself during a repair.</summary>
public partial class ChooseGamesWindow : Window
{
    private readonly ProgramRules _rules;
    private readonly Dictionary<string, CheckBox> _boxes = new(StringComparer.OrdinalIgnoreCase); // by path

    public ChooseGamesWindow(ProgramRules rules)
    {
        InitializeComponent();
        _rules = rules;

        Title = Strings.Get("ChooseGamesTitle");
        HintText.Text = Strings.Get(GameScreenStore.Load().IsChosenByStaff ? "ChooseGamesHint" : "ChooseGamesHintAutomatic");
        AddButton.Content = Strings.Get("ChooseGamesAdd");
        SaveButton.Content = Strings.Get("Save");

        // Out of the way, so staff can work on the desktop with this window open.
        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 16;
        Top = Math.Max(area.Top, area.Bottom - Height - 16);

        Loaded += (_, _) => LoadGames();
    }

    private void LoadGames()
    {
        var chosen = GameScreenStore.Load().Games;
        var found = GameScanner.Scan(_rules);

        // Nothing on the game screen yet: suggest what is on the desktop, because that is what players had until now.
        foreach (var game in found)
            AddRow(game.Name, game.Path, chosen.Count == 0 ? game.OnDesktop : chosen.Contains(game.Path, StringComparer.OrdinalIgnoreCase));

        foreach (var path in chosen.Where(path => !_boxes.ContainsKey(path) && File.Exists(path)))
            AddRow(GameEntries.NameOf(path), path, isChosen: true);
    }

    private void AddRow(string name, string path, bool isChosen)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new Image { Source = IconLoader.Load(path), Width = 28, Height = 28, Margin = new Thickness(4, 0, 10, 0) });
        row.Children.Add(new TextBlock { Text = name, Foreground = Brushes.White, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });

        var box = new CheckBox
        {
            Content = row,
            IsChecked = isChosen,
            ToolTip = path,
            Margin = new Thickness(0, 4, 0, 4),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        _boxes[path] = box;
        GameList.Children.Add(box);
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = Strings.Get("ChooseGamesAdd"),
            Filter = "*.exe;*.lnk;*.url;*.bat;*.cmd|*.exe;*.lnk;*.url;*.bat;*.cmd",
            DereferenceLinks = false // keep the shortcut: it knows the start folder and the arguments
        };
        if (dialog.ShowDialog(this) != true)
            return;

        var path = dialog.FileName;
        if (_boxes.TryGetValue(path, out var existing))
        {
            existing.IsChecked = true;
            existing.BringIntoView();
            return;
        }

        if (!GameEntries.IsLaunchable(path) || !GameScanner.CanBeChosen(path, _rules))
        {
            StatusText.Text = Strings.Format("ChooseGamesNotAllowed", GameEntries.NameOf(path));
            return;
        }

        StatusText.Text = "";
        AddRow(GameEntries.NameOf(path), path, isChosen: true);
        _boxes[path].BringIntoView();
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var games = _boxes.Where(box => box.Value.IsChecked == true).Select(box => box.Key).ToList();
        var saved = GameScreenStore.Update(config =>
        {
            config.Games = games;
            config.GamesFromDesktop = false;
        });

        StatusText.Text = !saved ? Strings.Get("ChooseGamesSaveFailed")
            : games.Count == 0 ? Strings.Get("ChooseGamesSavedNone")
            : Strings.Format("ChooseGamesSaved", games.Count);
    }
}
