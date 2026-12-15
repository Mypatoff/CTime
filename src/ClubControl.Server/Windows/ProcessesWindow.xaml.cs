using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using ClubControl.Server.Resources;
using ClubControl.Server.Services;
using ClubControl.Shared;
using ClubControl.Shared.Dto;
using Microsoft.Extensions.DependencyInjection;

namespace ClubControl.Server.Windows;

/// <summary>
/// Right-click a PC > Processes: what runs on that PC right now, like Task Manager, and "End process" for the selected one
/// (a frozen game). Windows-critical processes and ClubControl itself are shown grey and cannot be ended.
/// Needs a client with this feature: an older one cannot answer and the window says to update it.
/// </summary>
public partial class ProcessesWindow : Window
{
    private sealed record ProcessRow(int Id, string Name, string WindowTitle, long MemoryMb, bool IsProtected, ProcessInfo Info);

    private readonly IServiceProvider _services;
    private readonly Guid _machineGuid;
    private readonly int _pcId;
    private readonly string _pcLabel;

    private List<ProcessInfo> _processes = new(); // the PC's last answer; the checkbox only filters it
    private bool _busy;                            // waiting for the PC: one question at a time

    public ProcessesWindow(IServiceProvider services, PcRow pc)
    {
        InitializeComponent();
        _services = services;
        _machineGuid = pc.MachineGuid;
        _pcId = pc.Id;
        _pcLabel = pc.Label;

        Title = Strings.Format("ProcessesTitleFormat", _pcLabel);
        HeaderText.Text = Title;
        ShowBackgroundCheck.Content = Strings.Get("ProcessesShowBackground");
        NameColumn.Header = Strings.Get("ProcessesColName");
        WindowColumn.Header = Strings.Get("ProcessesColWindow");
        MemoryColumn.Header = Strings.Get("ProcessesColMemory");
        PidColumn.Header = "PID";
        RefreshButton.Content = "🔄 " + Strings.Get("ProcessesRefresh");
        EndButton.Content = "✖ " + Strings.Get("ProcessesEnd");
        CloseButton.Content = Strings.Get("Close");
        EndButton.IsEnabled = false;

        Loaded += async (_, _) => await LoadAsync();
    }

    /// <summary>Asks the PC for its processes. A problem is shown under the list; an earlier message stays until then.</summary>
    private async Task LoadAsync()
    {
        if (_busy)
            return;

        SetBusy(true);
        StatusText.Text = Strings.Get("ProcessesLoading");
        try
        {
            using var scope = _services.CreateScope();
            _processes = await scope.ServiceProvider.GetRequiredService<RemoteProcessService>().GetProcessesAsync(_machineGuid);
            StatusText.Text = Strings.Format("ProcessesStatusFormat", _processes.Count(p => p.HasWindow), _processes.Count,
                DateTime.Now.ToString("HH:mm:ss"));
        }
        catch (Exception ex)
        {
            StatusText.Text = "";
            ErrorText.Text = Explain(ex);
        }
        finally
        {
            SetBusy(false);
        }

        ShowList();
    }

    private void ShowList()
    {
        var keep = (ProcessGrid.SelectedItem as ProcessRow)?.Id;
        var rows = ProcessListView.ForDisplay(_processes, ShowBackgroundCheck.IsChecked == true)
            .Select(p => new ProcessRow(p.Id, p.Name, p.WindowTitle, ProcessListView.MemoryMegabytes(p.MemoryBytes), p.IsProtected, p))
            .ToList();

        ProcessGrid.ItemsSource = rows;
        ProcessGrid.SelectedItem = rows.FirstOrDefault(r => r.Id == keep);
        UpdateEndButton();
    }

    /// <summary>Why the PC could not be asked, in words the admin can act on.</summary>
    private static string Explain(Exception ex)
    {
        switch (ex)
        {
            case PcNotConnectedException:
                return Strings.Get("ProcessesNotConnected");
            case TimeoutException:
                return Strings.Get("ProcessesNoAnswer");
            default:
                // Most often a client from before this feature ("Client didn't provide a result"); the log has the details.
                ServerLog.Error("ProcessesWindow", ex);
                return Strings.Get("ProcessesOldClient");
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        RefreshButton.IsEnabled = !busy;
        UpdateEndButton();
    }

    private void UpdateEndButton() =>
        EndButton.IsEnabled = !_busy && ProcessGrid.SelectedItem is ProcessRow { IsProtected: false };

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateEndButton();

    private void OnShowBackgroundToggled(object sender, RoutedEventArgs e) => ShowList();

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = "";
        await LoadAsync();
    }

    private async void OnEndProcess(object sender, RoutedEventArgs e)
    {
        if (_busy || ProcessGrid.SelectedItem is not ProcessRow row || row.IsProtected)
            return;

        if (MessageBox.Show(Strings.Format("ProcessesEndConfirmFormat", row.Name, _pcLabel), Strings.Get("ConfirmTitle"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        ErrorText.Text = "";
        SetBusy(true);
        try
        {
            using var scope = _services.CreateScope();
            var result = await scope.ServiceProvider.GetRequiredService<RemoteProcessService>().EndProcessAsync(_machineGuid, _pcId, row.Info);
            ErrorText.Text = result switch
            {
                EndProcessResult.Ended => "",
                EndProcessResult.NotRunning => Strings.Get("ProcessesEndNotRunning"),
                EndProcessResult.Protected => Strings.Get("ProcessesEndProtected"),
                _ => Strings.Get("ProcessesEndFailed")
            };
        }
        catch (Exception ex)
        {
            ErrorText.Text = Explain(ex);
        }
        finally
        {
            SetBusy(false);
        }

        await LoadAsync(); // show the list as it is now (the result message above stays)
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
