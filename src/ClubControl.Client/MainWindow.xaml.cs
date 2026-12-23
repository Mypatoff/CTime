using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using ClubControl.Client.Services;

namespace ClubControl.Client;

/// <summary>
/// Hosts the connection bootstrap - never shown (see MainWindow.xaml/App.xaml.cs). Runs its
/// startup logic from the constructor rather than Loaded, since Loaded never fires for a window
/// that is never shown.
/// </summary>
public partial class MainWindow : Window
{
    private readonly AppController _controller = new();
    private ServerConnection? _connection;

    public MainWindow()
    {
        InitializeComponent();

        // Lock the PC right away, before any server is found. The unlock hotkey works from this
        // moment on, so a PC that boots while the server is down can still be opened by staff.
        _controller.Start();

        _ = ConnectToServerAsync();
    }

    /// <summary>
    /// Started fire-and-forget, so nothing may escape it: a failure is written to the log and tried
    /// again a little later (reading the MachineGuid or the token file can fail for a passing reason).
    /// </summary>
    private async Task ConnectToServerAsync()
    {
        while (_connection is null)
        {
            try
            {
                _connection = await CreateConnectionAsync();
            }
            catch (Exception ex)
            {
                ClientLog.ErrorThrottled("MainWindow.ConnectToServerAsync", ex);
                await Task.Delay(TimeSpan.FromSeconds(5));
            }
        }

        try
        {
            StatusText.Text = "Connecting...";
            await _connection.ConnectAsync();
        }
        catch (Exception ex)
        {
            ClientLog.ErrorThrottled("MainWindow.ConnectToServerAsync (connect)", ex);
        }
    }

    private async Task<ServerConnection> CreateConnectionAsync()
    {
        var machineGuid = MachineIdentity.GetMachineGuid();

        // DiscoverAsync with no cancellation retries forever, so this always eventually finds a server.
        var server = await ServerDiscoveryClient.DiscoverAsync(CancellationToken.None);
        DetailText.Text = $"Found server {server!.ServerId} at {server.ServerIp}:{server.Port}";

        var connection = new ServerConnection(server.ServerIp, server.Port, machineGuid, _controller.Games);
        connection.StateChanged += state => Dispatcher.Invoke(() => StatusText.Text = $"Connection: {state}");
        _controller.AttachConnection(connection);
        return connection;
    }

    // Defense in depth: this window is never shown, so nothing should ever be able to close it -
    // but if something ever does, hide rather than let it tear down the whole process.
    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }
}
