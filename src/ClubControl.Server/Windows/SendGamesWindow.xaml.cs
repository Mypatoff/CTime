using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using ClubControl.Server.Resources;
using ClubControl.Server.Services;
using ClubControl.Server.Services.Games;
using ClubControl.Shared.Games;
using Microsoft.Extensions.DependencyInjection;

namespace ClubControl.Server.Windows;

/// <summary>
/// "Send games to other PCs": choose the PC that has them, the games in its C:\Games and Program Files, and the PCs that get them. Only starts the
/// job (<see cref="GameJobService"/>); <see cref="GameJobWindow"/> shows how it goes. Admin only.
/// </summary>
public partial class SendGamesWindow : Window
{
    private sealed class GameChoice
    {
        public required GameInfo Info { get; init; }
        public bool IsChecked { get; set; }
        public string Name => GameRoots.Label(Info.Name);
        public string Size => SizeText.Of(Info.Bytes);
        public string Shortcuts => Info.Shortcuts.Count > 0
            ? Strings.Format("SendGamesShortcutsFormat", string.Join(", ", Info.Shortcuts))
            : Strings.Get("SendGamesNoShortcut");
    }

    private readonly IServiceProvider _services;
    private readonly int? _startWith;
    private List<PcChoice> _pcs = new();
    private List<GameChoice> _games = new();
    private int _loading; // the answer of a PC that was chosen before is thrown away

    public SendGamesWindow(IServiceProvider services, int? sourcePcId = null)
    {
        InitializeComponent();
        _services = services;
        _startWith = sourcePcId;

        Title = HeaderText.Text = Strings.Get("SendGamesTitle");
        HintText.Text = Strings.Get("SendGamesHint");
        FromLabel.Text = Strings.Get("SendGamesFrom");
        ToLabel.Text = Strings.Get("SendGamesTo");
        SendButton.Content = Strings.Get("SendGamesButton");
        CancelButton.Content = Strings.Get("Cancel");
        GamesMessage.Text = Strings.Get("SendGamesChoosePc");
        TargetList.Changed += UpdateSummary;

        Loaded += async (_, _) => await LoadPcsAsync();
        UpdateSummary();
    }

    private PcChoice? Source => FromCombo.SelectedItem as PcChoice;

    private async Task LoadPcsAsync()
    {
        _pcs = await PcChoice.LoadAsync(_services);
        FromCombo.ItemsSource = _pcs.Where(pc => pc.IsOnline).ToList();
        TargetList.Show(_pcs);
        FromCombo.SelectedItem = _pcs.FirstOrDefault(pc => pc.IsOnline && pc.Id == _startWith);
        UpdateSummary();
    }

    private async void OnSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Source is not { } source)
            return;

        var ticket = ++_loading;
        _games = new List<GameChoice>();
        GameItems.ItemsSource = null;
        GamesMessage.Text = Strings.Get("SendGamesLoading");
        TargetList.Show(_pcs.Where(pc => pc.Id != source.Id).ToList());
        UpdateSummary();

        string message;
        List<GameInfo> found = new();
        try
        {
            found = await _services.GetRequiredService<GameJobService>().ListGamesAsync(source.MachineGuid);
            message = found.Count == 0 ? Strings.Format("SendGamesNoneFormat", GameFolder.Root) : "";
        }
        catch (Exception ex)
        {
            message = Explain(ex);
        }

        if (ticket != _loading)
            return;

        GamesMessage.Text = message;
        _games = found.Select(info => new GameChoice { Info = info }).ToList();
        GameItems.ItemsSource = _games;
        UpdateSummary();
    }

    private static string Explain(Exception ex)
    {
        if (ex is PcNotConnectedException)
            return Strings.Get("SendGamesNotConnected");
        if (ex is TimeoutException)
            return Strings.Get("ProcessesNoAnswer");
        if (PcLink.IsOldClient(ex))
            return GameTexts.Problem(GameWorkProblem.OldClient, "");

        ServerLog.Error("SendGamesWindow", ex);
        return GameTexts.Problem(GameWorkProblem.Other, ex.Message);
    }

    private void OnGameClick(object sender, RoutedEventArgs e) => UpdateSummary();

    private void UpdateSummary()
    {
        var games = _games.Where(g => g.IsChecked).ToList();
        var pcs = TargetList.Checked.Count;
        SendButton.IsEnabled = Source is not null && games.Count > 0 && pcs > 0;
        SummaryText.Text = games.Count == 0 ? "" : Strings.Format("SendGamesSummaryFormat", games.Count, SizeText.Of(games.Sum(g => g.Info.Bytes)), pcs);
    }

    private void OnSend(object sender, RoutedEventArgs e)
    {
        var games = _games.Where(g => g.IsChecked).Select(g => g.Info).ToList();
        if (Source is not { } source || games.Count == 0)
            return;

        if (_services.GetRequiredService<GameJobService>().StartSending(source.Id, games, TargetList.Checked.Select(pc => pc.Id)))
            DialogResult = true;
        else
            SummaryText.Text = Strings.Get("GameJobBusy");
    }
}
