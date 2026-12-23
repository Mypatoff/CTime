using System;
using System.Threading;
using System.Threading.Tasks;
using ClubControl.Server.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace ClubControl.Server.Services;

/// <summary>Thrown when the PC has no live connection to ask (switched off, or its client is not running).</summary>
public sealed class PcNotConnectedException : Exception
{
}

/// <summary>Asks one PC something and waits for its answer (SignalR client results). An interface so that tests can answer instead.</summary>
public interface IPcLink
{
    bool IsConnected(Guid machineGuid);

    /// <summary>
    /// Throws <see cref="PcNotConnectedException"/> when the PC has no connection and <see cref="TimeoutException"/> when it does
    /// not answer in time. Anything else (most often a client from before the feature: "Client didn't provide a result", see
    /// <see cref="PcLink.IsOldClient"/>) comes through as SignalR's own exception.
    /// </summary>
    Task<T> AskAsync<T>(Guid machineGuid, TimeSpan timeout, string method, params object?[] args);
}

public sealed class PcLink : IPcLink
{
    private readonly IHubContext<ClubHub> _hub;

    public PcLink(IHubContext<ClubHub> hub) => _hub = hub;

    public bool IsConnected(Guid machineGuid) => ClubHub.TryGetConnectionId(machineGuid, out _);

    public async Task<T> AskAsync<T>(Guid machineGuid, TimeSpan timeout, string method, params object?[] args)
    {
        if (!ClubHub.TryGetConnectionId(machineGuid, out var connectionId))
            throw new PcNotConnectedException();

        using var timer = new CancellationTokenSource(timeout);
        try
        {
            return await _hub.Clients.Client(connectionId).InvokeCoreAsync<T>(method, args, timer.Token);
        }
        catch (Exception) when (timer.IsCancellationRequested)
        {
            // SignalR reports its own cancel as a HubException ("Invocation canceled by the server"), not as a cancellation.
            throw new TimeoutException($"The PC did not answer within {timeout.TotalSeconds:0} s.");
        }
    }

    /// <summary>The client on that PC does not know what it was asked: it is from before the feature.</summary>
    public static bool IsOldClient(Exception ex) => ex is HubException && ex.Message.Contains("didn't provide a result", StringComparison.OrdinalIgnoreCase);
}
