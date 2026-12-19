using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using ClubControl.Server.Data;
using ClubControl.Server.Resources;
using ClubControl.Server.Services;
using ClubControl.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;

namespace ClubControl.Server.Windows;

/// <summary>Daily/weekly/monthly reports (SPEC section 9), scoped to one resource kind at a time.</summary>
public partial class ReportsWindow : Window
{
    private readonly IServiceProvider _services;
    private enum Period { Shift, Day, Week, Month, Custom }

    private ResourceKind _kind = ResourceKind.Computer;
    private Period _period = Period.Day;
    private DateTime _day = DateTime.Today; // the day shown in Day mode; the arrows move it
    private DateTime _filterFrom = DateTime.Today.AddDays(-6);               // Filter mode: first moment shown (local time)...
    private DateTime _filterTo = DateTime.Today.AddDays(1).AddMinutes(-1);   // ...and the last minute shown (23:59 by default), included
    private List<ReportsService.ShiftInfo> _shifts = new(); // newest first
    private int _shiftIndex;                                // the shift shown in Shift mode; the arrows move it
    private ReportsService.Report? _lastReport;
    private List<ReportsService.BarShiftReport> _barShifts = new(); // newest first

    private sealed record BarShiftRow(int ShiftId, string ShiftDisplay, string CounterDisplay, string BillsDisplay, string DebtsDisplay,
        string TotalDisplay, string CreditDisplay, int Units);

    // Staff: only the newest shift (the open one, or the one just closed, to hand over its cash). No Day / Week / Month,
    // no arrows to older shifts, and the bar tab lists only that shift.
    private readonly bool _currentShiftOnly;

    public ReportsWindow(IServiceProvider services, bool currentShiftOnly = false)
    {
        InitializeComponent();
        _services = services;
        _currentShiftOnly = currentShiftOnly;
        ApplyLocalization();

        if (currentShiftOnly)
        {
            _period = Period.Shift;
            foreach (var button in new[] { PreviousButton, NextButton, DailyButton, WeeklyButton, MonthlyButton, FilterButton })
                button.Visibility = Visibility.Collapsed;
            BarNoteText.Visibility = Visibility.Collapsed; // it talks about the last month of shifts
        }

        Loaded += async (_, _) =>
        {
            // A club that works in shifts wants to see the current shift first, not a calendar day.
            using (var scope = _services.CreateScope())
                _shifts = await scope.ServiceProvider.GetRequiredService<ReportsService>().GetShiftsAsync();
            if (_shifts.Count > 0)
                _period = Period.Shift;

            await RefreshAsync();
        };
    }

    private void ApplyLocalization()
    {
        Title = Strings.Get("ReportsTitle");
        ComputersKindButton.Content = "🖥 " + Strings.ResourceKindName(ResourceKind.Computer);
        OtherKindButton.Content = "📦 " + Strings.ResourceKindName(ResourceKind.Other);
        ShiftButton.Content = Strings.Get("PeriodShift");
        DailyButton.Content = Strings.Get("PeriodDaily");
        WeeklyButton.Content = Strings.Get("PeriodWeekly");
        MonthlyButton.Content = Strings.Get("PeriodMonthly");
        FilterButton.Content = "🔎 " + Strings.Get("PeriodFilter");
        FilterFromLabel.Text = Strings.Get("FilterFrom");
        FilterToLabel.Text = Strings.Get("FilterTo");
        ShowFilterValues();
        ExportButton.Content = Strings.Get("Export");
        CloseButton.Content = Strings.Get("Close");

        TotalIncomeLabel.Text = Strings.Get("TotalIncome");
        TotalSessionsLabel.Text = Strings.Get("TotalSessions");
        TotalHoursLabel.Text = Strings.Get("TotalHours");
        ExtrasLabel.Text = Strings.Get("ReportItemsSold");

        SessionsTab.Header = Strings.Get("SessionsTab");
        ByPcTab.Header = Strings.Get("ByPc");
        ByTariffTab.Header = Strings.Get("ByTariff");
        ByTypeTab.Header = Strings.Get("BySessionType");

        BarReportTab.Header = "🍹 " + Strings.Get("ReportsBarTitle");
        BarNoteText.Text = Strings.Format("ReportsBarNote", ReportsService.BarHistoryDays);
        BarShiftColumn.Header = Strings.Get("ReportsBarShift");
        BarCounterColumn.Header = Strings.Get("ReportsBarCounter");
        BarBillsColumn.Header = Strings.Get("ReportsBarSessions");
        BarDebtsColumn.Header = Strings.Get("ReportsBarDebtsPaid");
        BarTotalColumn.Header = Strings.Get("TotalIncome");
        BarCreditColumn.Header = Strings.Get("ReportsBarCredit");
        BarShiftUnitsColumn.Header = Strings.Get("ReportsBarUnits");
        BarProductColumn.Header = Strings.Get("BarColProduct");
        BarUnitsColumn.Header = Strings.Get("ReportsBarUnits");
        BarIncomeColumn.Header = Strings.Get("BarColAmount");

        SessionResourceColumn.Header = Strings.Get("ColumnPcNumber");
        SessionStartColumn.Header = Strings.Get("ColumnStart");
        SessionEndColumn.Header = Strings.Get("ColumnEnd");
        SessionDurationColumn.Header = Strings.Get("ColumnDuration");
        SessionTypeColumn.Header = Strings.Get("ColumnType");
        SessionTariffColumn.Header = Strings.Get("ColumnTariff");
        SessionIncomeColumn.Header = Strings.Get("ColumnIncome");
        SessionItemsColumn.Header = Strings.Get("ReportItemsSold");
        SessionNoteColumn.Header = Strings.Get("ColumnNote");

        ByPcNumberColumn.Header = Strings.Get("ColumnPcNumber");
        ByTariffNameColumn.Header = Strings.Get("ColumnTariff");
        ByTypeNameColumn.Header = Strings.Get("ColumnType");
        foreach (var (income, sessions, hours) in new[]
                 {
                     (ByPcIncomeColumn, ByPcSessionsColumn, ByPcHoursColumn),
                     (ByTariffIncomeColumn, ByTariffSessionsColumn, ByTariffHoursColumn),
                     (ByTypeIncomeColumn, ByTypeSessionsColumn, ByTypeHoursColumn)
                 })
        {
            income.Header = Strings.Get("ColumnIncome");
            sessions.Header = Strings.Get("TotalSessions");
            hours.Header = Strings.Get("ColumnHours");
        }
    }

    /// <summary>The first day and the day after the last day (local time) of what the buttons currently select.</summary>
    private (DateTime From, DateTime ToExclusive) CurrentRange() => _period switch
    {
        Period.Week => (DateTime.Today.AddDays(-6), DateTime.Today.AddDays(1)),
        Period.Month => (new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1), DateTime.Today.AddDays(1)),
        Period.Custom => (_filterFrom, _filterTo.AddMinutes(1)),
        _ => (_day, _day.AddDays(1)),
    };

    // ← goes back in time: to the previous day, or to the shift before the one shown (shifts are listed newest first).
    private async void OnPrevious(object sender, RoutedEventArgs e)
    {
        if (_period == Period.Shift)
            _shiftIndex++;
        else
            _day = _day.AddDays(-1);
        await RefreshAsync();
    }

    private async void OnNext(object sender, RoutedEventArgs e)
    {
        if (_period == Period.Shift)
            _shiftIndex--;
        else
            _day = _day.AddDays(1);
        await RefreshAsync();
    }

    /// <summary>Shows which button is on and what it covers; the arrows only make sense for a single shift or day.</summary>
    private void UpdatePeriodControls()
    {
        ShiftButton.FontWeight = _period == Period.Shift ? FontWeights.Bold : FontWeights.Normal;
        DailyButton.FontWeight = _period == Period.Day ? FontWeights.Bold : FontWeights.Normal;
        WeeklyButton.FontWeight = _period == Period.Week ? FontWeights.Bold : FontWeights.Normal;
        MonthlyButton.FontWeight = _period == Period.Month ? FontWeights.Bold : FontWeights.Normal;
        FilterButton.FontWeight = _period == Period.Custom ? FontWeights.Bold : FontWeights.Normal;
        FilterPanel.Visibility = _period == Period.Custom ? Visibility.Visible : Visibility.Collapsed;
        ComputersKindButton.FontWeight = _kind == ResourceKind.Computer ? FontWeights.Bold : FontWeights.Normal;
        OtherKindButton.FontWeight = _kind == ResourceKind.Other ? FontWeights.Bold : FontWeights.Normal;

        if (_period == Period.Shift)
        {
            PreviousButton.IsEnabled = _shiftIndex < _shifts.Count - 1;
            NextButton.IsEnabled = _shiftIndex > 0;
            PeriodText.Text = _shifts.Count == 0 ? Strings.Get("ShiftNone") : ShiftText(_shifts[_shiftIndex]);
            return;
        }

        PreviousButton.IsEnabled = NextButton.IsEnabled = _period == Period.Day;

        if (_period == Period.Custom)
        {
            PeriodText.Text = $"{_filterFrom:dd.MM.yyyy HH:mm} – {_filterTo:dd.MM.yyyy HH:mm}";
            return;
        }

        var (from, toExclusive) = CurrentRange();
        var last = toExclusive.AddDays(-1);
        PeriodText.Text = from == last ? from.ToString("dd.MM.yyyy") : $"{from:dd.MM.yyyy} – {last:dd.MM.yyyy}";
    }

    /// <summary>"Shift #12: 28.10 14:05 – 29.10 02:30" (or "open" while it has not been closed).</summary>
    private static string ShiftText(ReportsService.ShiftInfo shift) =>
        Strings.Format("ShiftLabel", shift.Id, shift.OpenedUtc.ToLocalTime().ToString("dd.MM HH:mm"),
            shift.ClosedUtc is { } closed ? closed.ToLocalTime().ToString("dd.MM HH:mm") : Strings.Get("ShiftStillOpen"));

    private async void OnComputersKind(object sender, RoutedEventArgs e)
    {
        _kind = ResourceKind.Computer;
        await RefreshAsync();
    }

    private async void OnOtherKind(object sender, RoutedEventArgs e)
    {
        _kind = ResourceKind.Other;
        await RefreshAsync();
    }

    // "Shift" always goes to the newest shift (the open one, if there is one); the arrows walk to older ones.
    private async void OnShift(object sender, RoutedEventArgs e)
    {
        _period = Period.Shift;
        _shiftIndex = 0;
        await RefreshAsync();
    }

    // "Day" always goes back to today, from where the arrows walk to other days.
    private async void OnDaily(object sender, RoutedEventArgs e)
    {
        _period = Period.Day;
        _day = DateTime.Today;
        await RefreshAsync();
    }

    // The last 7 days up to today.
    private async void OnWeekly(object sender, RoutedEventArgs e)
    {
        _period = Period.Week;
        await RefreshAsync();
    }

    // From the 1st of this month up to today.
    private async void OnMonthly(object sender, RoutedEventArgs e)
    {
        _period = Period.Month;
        await RefreshAsync();
    }

    // Filter: the admin picks the first and the last day; both days are included.
    private async void OnFilter(object sender, RoutedEventArgs e)
    {
        _period = Period.Custom;
        await RefreshAsync();
    }

    private bool _settingFilterValues; // true while the code (not the admin) changes a box

    private void ShowFilterValues()
    {
        _settingFilterValues = true;
        FilterFromPicker.SelectedDate = _filterFrom.Date;
        FilterFromTimeBox.Text = _filterFrom.ToString("HH:mm");
        FilterToPicker.SelectedDate = _filterTo.Date;
        FilterToTimeBox.Text = _filterTo.ToString("HH:mm");
        _settingFilterValues = false;
    }

    private async void OnFilterDateChanged(object? sender, System.Windows.Controls.SelectionChangedEventArgs e) =>
        await ApplyFilterAsync(sender);

    // The time is applied when the admin leaves the box or presses Enter.
    private async void OnFilterTimeLostFocus(object sender, RoutedEventArgs e) => await ApplyFilterAsync(sender);

    private async void OnFilterTimeKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
            await ApplyFilterAsync(sender);
    }

    /// <summary>"5:00" or "05:00" (24-hour clock).</summary>
    private static bool TryParseTime(string text, out TimeSpan time) =>
        TimeSpan.TryParseExact(text.Trim(), new[] { @"h\:mm", @"hh\:mm" }, CultureInfo.InvariantCulture, out time);

    /// <summary>Reads the two dates and two times; what is not valid goes back to the last good value.</summary>
    private async Task ApplyFilterAsync(object? changed)
    {
        if (_settingFilterValues)
            return;

        var from = _filterFrom;
        var to = _filterTo;
        if (FilterFromPicker.SelectedDate is { } fromDate && TryParseTime(FilterFromTimeBox.Text, out var fromTime))
            from = fromDate.Date + fromTime;
        if (FilterToPicker.SelectedDate is { } toDate && TryParseTime(FilterToTimeBox.Text, out var toTime))
            to = toDate.Date + toTime;

        // "To" before "From" makes no sense: move the one that was not just changed.
        if (to < from)
        {
            if (ReferenceEquals(changed, FilterFromPicker) || ReferenceEquals(changed, FilterFromTimeBox))
                to = from;
            else
                from = to;
        }

        var same = from == _filterFrom && to == _filterTo;
        _filterFrom = from;
        _filterTo = to;
        ShowFilterValues(); // also puts a mistyped time back
        if (!same && _period == Period.Custom)
            await RefreshAsync();
    }

    // Each refresh gets a number; a slow one that finishes after a newer click must not overwrite the newer result.
    private int _refreshTicket;

    private async Task RefreshAsync()
    {
        var ticket = ++_refreshTicket;

        // What the loading needs, read here on the UI thread.
        var period = _period;
        var kind = _kind;
        var currentShiftOnly = _currentShiftOnly;
        var wantedShiftIndex = currentShiftOnly ? 0 : _shiftIndex;
        var (fromLocal, toLocalExclusive) = period == Period.Shift ? default : CurrentRange();

        // The queries run on a worker thread: SQLite reads are synchronous, so a month of sessions would freeze the window.
        var loaded = await Task.Run(async () =>
        {
            using var scope = _services.CreateScope();
            var reports = scope.ServiceProvider.GetRequiredService<ReportsService>();

            // Re-read each time: a shift may have been opened or closed since this window opened.
            var shifts = await reports.GetShiftsAsync();
            var shiftIndex = Math.Clamp(wantedShiftIndex, 0, Math.Max(0, shifts.Count - 1));

            // With no shifts at all the report is simply empty (no session has shift id 0).
            var built = period == Period.Shift
                ? await reports.BuildShiftReportAsync(shifts.Count == 0 ? 0 : shifts[shiftIndex].Id, kind)
                : await reports.BuildReportAsync(fromLocal.ToUniversalTime(), toLocalExclusive.ToUniversalTime(), kind);

            // Bar switched off in Settings: no bar report (the tab is hidden and the CSV has no bar part).
            var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
            var barEnabled = await db.Settings.AsNoTracking().Select(s => (bool?)s.BarEnabled).FirstOrDefaultAsync() ?? true;
            var barShifts = barEnabled ? await reports.GetBarShiftHistoryAsync(DateTime.UtcNow) : new List<ReportsService.BarShiftReport>();
            if (currentShiftOnly)
                barShifts = barShifts.Where(b => shifts.Count > 0 && b.ShiftId == shifts[shiftIndex].Id).ToList(); // also what the CSV gets
            var unpaidNow = barEnabled ? await reports.GetUnpaidNowAsync() : 0;
            return (shifts, shiftIndex, built, barShifts, unpaidNow, barEnabled);
        });

        if (ticket != _refreshTicket)
            return;

        _shifts = loaded.shifts;
        _shiftIndex = loaded.shiftIndex;
        UpdatePeriodControls();

        var report = loaded.built;
        _lastReport = report;

        BarReportTab.Visibility = loaded.barEnabled ? Visibility.Visible : Visibility.Collapsed;
        ShowBar(loaded.barShifts, loaded.unpaidNow);

        TotalIncomeValue.Text = $"{report.Totals.TotalIncomeUzs:N0} UZS";
        TotalSessionsValue.Text = report.Totals.SessionCount.ToString();
        TotalHoursValue.Text = report.Totals.TotalHours.ToString("N1");
        ExtrasValue.Text = $"{report.Totals.ExtrasUzs:N0} UZS";

        SessionsGrid.ItemsSource = report.Sessions.Select(s => new
        {
            ResourceLabel = (s.PcNumber.HasValue || s.PcName != "") ? Strings.ResourceLabel(_kind, s.PcName, s.PcNumber) : "—",
            StartDisplay = s.StartUtc.ToLocalTime().ToString(TimeFormat),
            EndDisplay = EndText(s),
            DurationDisplay = TimeText.Duration((s.EndUtc ?? DateTime.UtcNow) - s.StartUtc),
            TypeLabel = Strings.SessionTypeName(s.Type, s.IsFree),
            TariffLabel = string.IsNullOrEmpty(s.TariffName) ? "—" : s.TariffName,
            IncomeDisplay = $"{s.AmountUzs:N0} UZS",
            ItemsDisplay = s.ExtrasUzs > 0 ? $"{s.ExtrasUzs:N0} UZS" : "",
            s.Note
        }).ToList();

        ByPcGrid.ItemsSource = report.ByPc.Select(r => new
        {
            PcLabel = (r.PcNumber.HasValue || r.PcName != "") ? Strings.ResourceLabel(_kind, r.PcName, r.PcNumber) : "—",
            IncomeDisplay = $"{r.IncomeUzs:N0} UZS",
            r.SessionCount,
            HoursDisplay = r.Hours.ToString("N1")
        }).ToList();

        ByTariffGrid.ItemsSource = report.ByTariff.Select(r => new
        {
            TariffLabel = string.IsNullOrEmpty(r.TariffName) ? "—" : r.TariffName,
            IncomeDisplay = $"{r.IncomeUzs:N0} UZS",
            r.SessionCount,
            HoursDisplay = r.Hours.ToString("N1")
        }).ToList();

        ByTypeGrid.ItemsSource = report.ByType.Select(r => new
        {
            TypeLabel = Strings.SessionTypeName(r.Type, r.Type == SessionType.Free),
            IncomeDisplay = $"{r.IncomeUzs:N0} UZS",
            r.SessionCount,
            HoursDisplay = r.Hours.ToString("N1")
        }).ToList();
    }

    /// <summary>
    /// The bar tab: one row per working shift of the last month, newest first, whatever Day / Week / Month is chosen
    /// for the sessions. The products of the selected shift are listed below.
    /// </summary>
    private void ShowBar(List<ReportsService.BarShiftReport> barShifts, long unpaidNow)
    {
        _barShifts = barShifts;
        BarUnpaidText.Text = $"{Strings.Get("ReportsBarUnpaid")}: {unpaidNow:N0} UZS";

        var keep = (BarShiftsGrid.SelectedItem as BarShiftRow)?.ShiftId;
        var rows = _barShifts.Select(r => new BarShiftRow(r.ShiftId, BarShiftText(r), Money(r.CounterPaidUzs), Money(r.SessionItemsUzs),
            Money(r.DebtsPaidUzs), Money(r.TotalIncomeUzs), Money(r.CreditGivenUzs), r.UnitsSold)).ToList();
        BarShiftsGrid.ItemsSource = rows;
        BarShiftsGrid.SelectedItem = rows.FirstOrDefault(r => r.ShiftId == keep) ?? rows.FirstOrDefault();
        ShowBarProducts();
    }

    private static string Money(long uzs) => $"{uzs:N0} UZS";

    private static string BarShiftText(ReportsService.BarShiftReport shift) =>
        Strings.Format("ShiftLabel", shift.ShiftId, shift.OpenedUtc.ToLocalTime().ToString("dd.MM HH:mm"),
            shift.ClosedUtc is { } closed ? closed.ToLocalTime().ToString("dd.MM HH:mm") : Strings.Get("ShiftStillOpen"));

    private void OnBarShiftSelected(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => ShowBarProducts();

    private void ShowBarProducts()
    {
        var shift = BarShiftsGrid.SelectedItem is BarShiftRow row ? _barShifts.FirstOrDefault(s => s.ShiftId == row.ShiftId) : null;
        BarProductsTitle.Text = shift is null ? "" : Strings.Format("ReportsBarProductsOf", shift.ShiftId);
        BarProductsGrid.ItemsSource = shift?.ByProduct.Select(r => new { r.ProductName, r.Units, AmountDisplay = Money(r.AmountUzs) }).ToList();
    }

    private const string TimeFormat = "dd.MM.yyyy HH:mm";

    /// <summary>The end time, or "running" for a session that has not ended yet.</summary>
    private static string EndText(ReportsService.SessionLine s) =>
        s.EndUtc is { } end ? end.ToLocalTime().ToString(TimeFormat) : Strings.Get("ReportStillRunning");

    private void OnExport(object sender, RoutedEventArgs e)
    {
        if (_lastReport is null)
            return;

        var dialog = new SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv",
            FileName = _period == Period.Shift && _shifts.Count > 0
                ? $"ClubControl-report-shift-{_shifts[_shiftIndex].Id}.csv"
                : _period == Period.Custom
                    ? $"ClubControl-report-{_filterFrom:yyyy-MM-dd_HHmm}_to_{_filterTo:yyyy-MM-dd_HHmm}.csv"
                    : $"ClubControl-report-{DateTime.Today:yyyy-MM-dd}.csv"
        };
        if (dialog.ShowDialog() != true)
            return;

        try
        {
            File.WriteAllText(dialog.FileName, BuildCsv(_lastReport), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Most often the file is still open in Excel. Without this the admin would think it was saved.
            MessageBox.Show(ex.Message, Strings.Get("ConfirmTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private string BuildCsv(ReportsService.Report report)
    {
        var sb = new StringBuilder();
        void WriteRow(params object[] values) => sb.AppendLine(string.Join(",", values.Select(EscapeCsv)));

        WriteRow(Strings.Get("TotalIncome"), Strings.Get("TotalSessions"), Strings.Get("TotalHours"), Strings.Get("ReportItemsSold"));
        WriteRow(report.Totals.TotalIncomeUzs, report.Totals.SessionCount,
            report.Totals.TotalHours.ToString("F1", CultureInfo.InvariantCulture),
            report.Totals.ExtrasUzs);
        sb.AppendLine();

        WriteRow(Strings.Get("SessionsTab"));
        WriteRow(Strings.Get("ColumnPcNumber"), Strings.Get("ColumnStart"), Strings.Get("ColumnEnd"), Strings.Get("ColumnDuration"),
            Strings.Get("ColumnType"), Strings.Get("ColumnTariff"), Strings.Get("ColumnIncome"), Strings.Get("ReportItemsSold"), Strings.Get("ColumnNote"));
        foreach (var s in report.Sessions)
            WriteRow((s.PcNumber.HasValue || s.PcName != "") ? Strings.ResourceLabel(_kind, s.PcName, s.PcNumber) : "-",
                s.StartUtc.ToLocalTime().ToString(TimeFormat), EndText(s), TimeText.Duration((s.EndUtc ?? DateTime.UtcNow) - s.StartUtc),
                Strings.SessionTypeName(s.Type, s.IsFree), string.IsNullOrEmpty(s.TariffName) ? "-" : s.TariffName,
                s.AmountUzs, s.ExtrasUzs, s.Note);
        sb.AppendLine();

        WriteRow(Strings.Get("ByPc"));
        WriteRow(Strings.Get("ColumnPcNumber"), Strings.Get("ColumnIncome"), Strings.Get("TotalSessions"), Strings.Get("ColumnHours"));
        foreach (var r in report.ByPc)
            WriteRow(r.PcName != "" ? r.PcName : r.PcNumber?.ToString() ?? "-", r.IncomeUzs, r.SessionCount, r.Hours.ToString("F1", CultureInfo.InvariantCulture));
        sb.AppendLine();

        WriteRow(Strings.Get("ByTariff"));
        WriteRow(Strings.Get("ColumnTariff"), Strings.Get("ColumnIncome"), Strings.Get("TotalSessions"), Strings.Get("ColumnHours"));
        foreach (var r in report.ByTariff)
            WriteRow(string.IsNullOrEmpty(r.TariffName) ? "-" : r.TariffName, r.IncomeUzs, r.SessionCount, r.Hours.ToString("F1", CultureInfo.InvariantCulture));
        sb.AppendLine();

        WriteRow(Strings.Get("BySessionType"));
        WriteRow(Strings.Get("ColumnType"), Strings.Get("ColumnIncome"), Strings.Get("TotalSessions"), Strings.Get("ColumnHours"));
        foreach (var r in report.ByType)
            WriteRow(Strings.SessionTypeName(r.Type, r.Type == SessionType.Free), r.IncomeUzs, r.SessionCount, r.Hours.ToString("F1", CultureInfo.InvariantCulture));

        // Only with the Computers view: the bar report is the same whichever view is open, so Other would repeat it.
        if (_kind == ResourceKind.Computer && _barShifts.Count > 0)
        {
            // The bar is always listed per shift, whatever period the sessions above cover.
            sb.AppendLine();
            WriteRow(Strings.Get("ReportsBarTitle"));
            WriteRow(Strings.Get("ReportsBarShift"), Strings.Get("ReportsBarCounter"), Strings.Get("ReportsBarSessions"),
                Strings.Get("ReportsBarDebtsPaid"), Strings.Get("TotalIncome"), Strings.Get("ReportsBarCredit"), Strings.Get("ReportsBarUnits"));
            foreach (var r in _barShifts)
                WriteRow(BarShiftText(r), r.CounterPaidUzs, r.SessionItemsUzs, r.DebtsPaidUzs, r.TotalIncomeUzs, r.CreditGivenUzs, r.UnitsSold);
            sb.AppendLine();
            WriteRow(Strings.Get("ReportsBarShift"), Strings.Get("BarColProduct"), Strings.Get("ReportsBarUnits"), Strings.Get("BarColAmount"));
            foreach (var r in _barShifts)
                foreach (var p in r.ByProduct)
                    WriteRow(BarShiftText(r), p.ProductName, p.Units, p.AmountUzs);
        }

        return sb.ToString();
    }

    private static string EscapeCsv(object value)
    {
        var text = value.ToString() ?? "";
        return text.Contains(',') || text.Contains('"') || text.Contains('\n')
            ? "\"" + text.Replace("\"", "\"\"") + "\""
            : text;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
