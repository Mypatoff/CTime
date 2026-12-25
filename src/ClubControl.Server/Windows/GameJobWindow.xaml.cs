using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using ClubControl.Server.Resources;
using ClubControl.Server.Services.Games;
using ClubControl.Shared;
using ClubControl.Shared.Games;
using Microsoft.Extensions.DependencyInjection;

namespace ClubControl.Server.Windows;

/// <summary>
/// How "Send games" / "Install game helpers" is going, for every PC. Closing it does not stop anything: the job runs on the
/// server, and the chip at the top of the main panel opens this window again.
/// </summary>
public partial class GameJobWindow : Window
{
    /// <summary>One line; only changed ones are redrawn, so the list does not jump every second.</summary>
    private sealed class Line : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public required int PcId { get; init; }
        public string Pc { get; private set; } = "";
        public string State { get; private set; } = "";
        public string Detail { get; private set; } = "";
        public double Percent { get; private set; }
        public string PercentText { get; private set; } = "";

        public void Show(GameJobRow row)
        {
            var fresh = (Strings.ResourceLabel(ResourceKind.Computer, row.Name, row.Number), GameTexts.State(row), GameTexts.Detail(row), row.Percent,
                row.State == GameRowState.Source ? "" : $"{row.Percent:P0}");
            if (fresh == (Pc, State, Detail, Percent, PercentText))
                return;

            (Pc, State, Detail, Percent, PercentText) = fresh;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    private readonly GameJobService _jobs;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private List<Line> _lines = new();
    private string _decisionGame = "";

    public GameJobWindow(IServiceProvider services)
    {
        InitializeComponent();
        _jobs = services.GetRequiredService<GameJobService>();

        PcColumn.Header = Strings.Get("ColumnPcNumber");
        ProgressColumn.Header = Strings.Get("GameJobColProgress");
        StateColumn.Header = Strings.Get("ColumnState");
        DetailColumn.Header = "";
        StopButton.Content = Strings.Get("GameJobStop");
        CloseButton.Content = Strings.Get("Close");
        LeaveOutButton.Content = Strings.Get("GameVirusLeaveOut");
        SendAnywayButton.Content = Strings.Get("GameVirusSend");

        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Closed += (_, _) => _timer.Stop();
        Refresh();
    }

    private void Refresh()
    {
        if (_jobs.View is not { } view)
            return;

        Title = HeaderText.Text = Strings.Get(view.Kind == GameJobKind.SendGames ? "GameJobTitleSend" : "GameJobTitleHelpers");
        GamesText.Text = view.Kind == GameJobKind.SendGames ? string.Join(", ", view.Items.Select(i => GameRoots.Label(i.Name))) : "";
        GamesText.Visibility = GamesText.Text == "" ? Visibility.Collapsed : Visibility.Visible;
        OverallText.Text = view.IsRunning ? $"{view.Percent:P0}" : Strings.Get(view.WasStopped ? "GameJobStopped" : "GameJobFinished");
        OverallBar.Value = view.Percent;
        HintText.Text = view.IsRunning ? Strings.Get("GameJobHint") : "";
        StopButton.Visibility = view.IsRunning ? Visibility.Visible : Visibility.Collapsed;

        var notes = GameTexts.Notes(view);
        NotesText.Text = string.Join("\n", notes);
        NotesText.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var warning = view.IsRunning ? view.Items.FirstOrDefault(i => i.State == GameItemState.NeedsDecision) : null;
        DecisionPanel.Visibility = warning is null ? Visibility.Collapsed : Visibility.Visible;
        _decisionGame = warning?.Name ?? "";
        if (warning is not null)
            DecisionText.Text = Strings.Format("GameVirusFormat", GameRoots.Label(warning.Name), string.Join(", ", warning.Scan!.Threats));

        if (!_lines.Select(l => l.PcId).SequenceEqual(view.Rows.Select(r => r.PcId)))
        {
            _lines = view.Rows.Select(r => new Line { PcId = r.PcId }).ToList();
            PcGrid.ItemsSource = _lines;
        }

        foreach (var (line, row) in _lines.Zip(view.Rows))
            line.Show(row);
    }

    private void OnLeaveOut(object sender, RoutedEventArgs e) => Decide(send: false);

    private void OnSendAnyway(object sender, RoutedEventArgs e) => Decide(send: true);

    private void Decide(bool send)
    {
        _jobs.Decide(_decisionGame, send);
        DecisionPanel.Visibility = Visibility.Collapsed;
    }

    private void OnStop(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Strings.Get("GameJobStopConfirm"), Strings.Get("ConfirmTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            _jobs.Stop();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
