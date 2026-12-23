using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ClubControl.Client.Native;
using ClubControl.Shared;
using ClubControl.Shared.Dto;
using ClubControl.Shared.Games;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace ClubControl.Client.Services;

/// <summary>Owns the SignalR connection to a discovered server and the 5-second heartbeat loop.</summary>
public class ServerConnection : IAsyncDisposable
{
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(5);

    private readonly HubConnection _connection;
    private readonly Guid _machineGuid;
    private CancellationTokenSource? _heartbeatCts;
    private string? _authToken = TokenStore.Load();

    public event Action<HubConnectionState>? StateChanged;
    public event Action<ClientCommand>? CommandReceived;

    public HubConnectionState State => _connection.State;

    /// <summary>Where this connection reached the server - ClientUpdater needs these to build the download URL.</summary>
    public string ServerIp { get; }
    public int Port { get; }

    public ServerConnection(string serverIp, int port, Guid machineGuid, GameWorker games)
    {
        ServerIp = serverIp;
        Port = port;
        _machineGuid = machineGuid;
        _connection = new HubConnectionBuilder()
            .WithUrl($"http://{serverIp}:{port}{NetworkConstants.HubRoute}")
            .WithAutomaticReconnect(new ReconnectForeverPolicy())
            .Build();

        _connection.Reconnecting += _ => { StateChanged?.Invoke(_connection.State); return Task.CompletedTask; };
        _connection.Reconnected += async _ =>
        {
            StateChanged?.Invoke(_connection.State);

            // Treat every reconnect as a resync, not a wait-for-the-next-tick: the heartbeat loop
            // may be mid-delay for up to HeartbeatInterval, during which the server still thinks
            // this PC is offline and the client is still showing stale/offline-unlocked state.
            // Sending one immediately re-registers the connection mapping and gets the server's
            // "what should this PC be doing right now" command back without that lag.
            await SendHeartbeatAsync(CancellationToken.None);
        };
        _connection.Closed += async _ =>
        {
            StateChanged?.Invoke(_connection.State);

            // Closed means automatic reconnect is over (the server closed the connection for good). This PC must still
            // come back, so start again; the heartbeat loop that is already running carries on by itself.
            if (!_disposed)
                await StartWithRetryAsync();
        };

        _connection.On<ClientCommand>(HubMethodNames.ReceiveCommand, command =>
        {
            // ProvisionToken is connection-level plumbing (see ClubHub.Heartbeat), not a visible
            // app state change - handle and persist it here rather than routing it through
            // AppController's state machine.
            if (command.Type == CommandType.ProvisionToken && command.AuthToken is not null)
            {
                _authToken = command.AuthToken;
                TokenStore.Save(command.AuthToken);
                return;
            }

            CommandReceived?.Invoke(command);
        });

        // The admin panel's "Processes" window asks these and waits for the answer (SignalR client results). Run on a
        // worker thread: listing processes takes a moment, and ending one waits up to a few seconds for it to close.
        _connection.On<List<ProcessInfo>>(HubMethodNames.GetProcesses,
            () => Task.Run(RunningProcesses.List));
        _connection.On<int, string, EndProcessResult>(HubMethodNames.EndProcess,
            (id, name) => Task.Run(() => RunningProcesses.End(id, name)));

        // "Send games" and "Install game helpers": the server gives the orders and asks how far this PC is.
        _connection.On<List<GameInfo>>(HubMethodNames.ListGames, () => Task.Run(games.ListGames));
        _connection.On<string, string, GameWorkAnswer>(HubMethodNames.StartGameWork, (order, signature) => Task.Run(() => games.Start(order, signature)));
        _connection.On<string, string, GameWorkAnswer>(HubMethodNames.OfferGame, (offer, signature) => Task.Run(() => games.Offer(offer, signature)));
        _connection.On<GameWorkStatus>(HubMethodNames.GetGameWork, () => Task.Run(games.Status));
        _connection.On<string, bool>(HubMethodNames.StopGameWork, id => Task.Run(() =>
        {
            games.Stop(id);
            return true;
        }));
    }

    public async Task ConnectAsync()
    {
        await StartWithRetryAsync();

        StateChanged?.Invoke(_connection.State);

        _heartbeatCts = new CancellationTokenSource();
        _ = RunHeartbeatLoopAsync(_heartbeatCts.Token);
    }

    private bool _disposed;

    /// <summary>
    /// The very first connect is not covered by automatic reconnect, so retry it here as well:
    /// the server may be mid-restart at the moment this PC boots (SPEC section 2: reconnect forever).
    /// </summary>
    private async Task StartWithRetryAsync()
    {
        while (!_disposed)
        {
            try
            {
                await _connection.StartAsync();
                return;
            }
            catch (Exception)
            {
                await Task.Delay(ReconnectForeverPolicy.SteadyDelay);
            }
        }
    }

    private async Task RunHeartbeatLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await SendHeartbeatAsync(cancellationToken);
            await Task.Delay(HeartbeatInterval, cancellationToken);
        }
    }

    private async Task SendHeartbeatAsync(CancellationToken cancellationToken)
    {
        if (_connection.State != HubConnectionState.Connected)
            return;

        try
        {
            await _connection.InvokeAsync(HubMethodNames.Heartbeat, new HeartbeatRequest
            {
                MachineGuid = _machineGuid,
                IpAddress = MachineIdentity.GetLocalIpAddress(ServerIp),
                MacAddress = MachineIdentity.GetMacAddress(),
                Hostname = MachineIdentity.GetHostname(),
                ClientVersion = MachineIdentity.GetClientVersion(),
                AuthToken = _authToken,
            }, cancellationToken);

            // This build started and got a heartbeat through to the server: that is all a
            // just-installed update has to do to count as healthy (see ClientUpdateScript.Build).
            MarkHealthyOnce();
        }
        catch (Exception ex)
        {
            // auto-reconnect will restore the connection; the next tick (or the next Reconnected
            // event) tries again. Logged (at most once a minute) so a heartbeat that always fails leaves a trace.
            ClientLog.ErrorThrottled("ServerConnection.SendHeartbeat", ex);
        }
    }

    private bool _markedHealthy;

    private void MarkHealthyOnce()
    {
        if (_markedHealthy)
            return;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ClientUpdateScript.HealthMarkerPath)!);
            File.WriteAllText(ClientUpdateScript.HealthMarkerPath, DateTime.UtcNow.ToString("O"));
            _markedHealthy = true;
        }
        catch (Exception ex)
        {
            // Without the marker an update just in progress would be rolled back, but the client
            // itself is fine - log it and try again on the next heartbeat.
            ClientLog.Error("ServerConnection.MarkHealthyOnce", ex);
        }
    }

    /// <summary>
    /// Tells the server that staff opened this PC (<see cref="HubMethodNames.ReportManualUnlock"/>) or closed the repair
    /// again (<see cref="HubMethodNames.ReportRepairEnded"/>). Returns false if it could not be delivered: try again later.
    /// </summary>
    public async Task<bool> SendRepairReportAsync(string hubMethod)
    {
        if (_connection.State != HubConnectionState.Connected)
            return false;

        try
        {
            await _connection.InvokeAsync(hubMethod, _machineGuid, _authToken);
            return true;
        }
        catch (HubException ex)
        {
            // The server got it and refused, most likely a server from before ReportRepairEnded. Sending the same thing
            // again gives the same answer, and would hold back every later report - so it counts as done.
            ClientLog.ErrorThrottled($"ServerConnection.{hubMethod}", ex);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        _heartbeatCts?.Cancel();
        await _connection.DisposeAsync();
    }

    /// <summary>
    /// SignalR's default reconnect gives up after about 40 seconds and then never tries again, which
    /// would leave this PC offline-unlocked until it is rebooted. SPEC section 2 says reconnect forever.
    /// </summary>
    private sealed class ReconnectForeverPolicy : IRetryPolicy
    {
        public static readonly TimeSpan SteadyDelay = TimeSpan.FromSeconds(5);

        public TimeSpan? NextRetryDelay(RetryContext retryContext) =>
            retryContext.PreviousRetryCount == 0 ? TimeSpan.Zero : SteadyDelay;
    }
}
