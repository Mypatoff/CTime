using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using ClubControl.Server.Resources;

namespace ClubControl.Server.Windows;

/// <summary>One PC in the stop dialog: its name, when it started and how long it ran, the unused money and the time left (already formatted for display).</summary>
public record StopPrepayLine(string Title, string Money, string TimeLeft, string UnusedLabel, IReadOnlyList<ItemLineDisplay>? Items = null, string Started = "");

/// <summary>One item bought during a session, as a line of text. <paramref name="IsUnpaid"/> items (bar products added on credit) are shown in red.</summary>
public record ItemLineDisplay(string Text, bool IsUnpaid);

/// <summary>Everything the stop dialog shows at one moment. <paramref name="ShownAt"/> is the moment each PC's numbers were computed for.</summary>
public record StopPrepayData(List<StopPrepayLine> Lines, string TotalMoney, int ItemsDueUzs, Dictionary<Guid, DateTime> ShownAt);

/// <summary>
/// Confirms stopping prepay sessions early and shows how much prepaid money is still unused on each
/// (SPEC 5: only the time used is recorded as income; the unused money shown here is handed back).
/// DialogResult is true when the admin presses Stop. The numbers are read again every second (the unused money shrinks as
/// time passes); <see cref="ShownAt"/> always belongs to what is on screen, so Stop records exactly the refund the admin sees.
/// </summary>
public partial class StopPrepayWindow : Window
{
    private readonly Func<Task<StopPrepayData>> _reload;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _reloading;

    /// <summary>The moment each PC's numbers on screen were computed for (pass it to EndSessionEarlyAsync).</summary>
    public Dictionary<Guid, DateTime> ShownAt { get; private set; } = new();

    public StopPrepayWindow(StopPrepayData first, Func<Task<StopPrepayData>> reload)
    {
        InitializeComponent();
        _reload = reload;

        Title = Strings.Get("ToolbarStop");
        HeaderText.Text = Strings.Get("StopPrepayHeader");
        TotalLabel.Text = Strings.Get("StopPrepayTotal");
        ItemsDueLabel.Text = Strings.Get("ItemsDueLabel");
        NoteText.Text = Strings.Get("StopPrepayRefundNote");
        CancelButton.Content = Strings.Get("Cancel");
        StopButton.Content = Strings.Get("ToolbarStop");

        ShowData(first);

        _timer.Tick += async (_, _) => await RefreshAsync();
        _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    private void ShowData(StopPrepayData data)
    {
        LinesList.ItemsSource = data.Lines;
        TotalText.Text = data.TotalMoney;
        TotalCard.Visibility = data.Lines.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

        // Items added during the session are not covered by the prepayment: the admin collects them now.
        ItemsDueText.Text = $"{data.ItemsDueUzs:N0} UZS";
        ItemsDueCard.Visibility = data.ItemsDueUzs > 0 ? Visibility.Visible : Visibility.Collapsed;

        ShownAt = data.ShownAt;
    }

    private async Task RefreshAsync()
    {
        if (_reloading)
            return;

        _reloading = true;
        try
        {
            var data = await _reload();
            if (IsVisible)
                ShowData(data);
        }
        catch (Exception ex)
        {
            ServerLog.Error("StopPrepayWindow.Refresh", ex); // keep showing the last numbers; Stop still ends at their moment
        }
        finally
        {
            _reloading = false;
        }
    }

    private void OnStop(object sender, RoutedEventArgs e)
    {
        _timer.Stop(); // a refresh that finishes after this must not change what was just confirmed
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
