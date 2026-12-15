using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ClubControl.Server.Data;
using ClubControl.Server.Data.Models;
using ClubControl.Server.Hubs;
using ClubControl.Shared;
using ClubControl.Shared.Dto;
using Microsoft.AspNetCore.SignalR;

namespace ClubControl.Server.Services;

/// <summary>Thrown when the PC has no live connection to ask (switched off, or its client is not running).</summary>
public sealed class PcNotConnectedException : Exception
{
}

/// <summary>
/// The "Processes" window (right-click a PC): asks the PC which processes it runs and ends the one the admin picks.
/// The PC answers through SignalR client results; it decides itself what may be ended (see RunningProcesses on the client).
/// A client older than this feature answers with an error, which the window explains (update that PC first).
/// </summary>
public class RemoteProcessService
{
    /// <summary>A PC that has not answered by then is treated as not answering (busy, or the network dropped).</summary>
    public static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(10);

    private readonly ClubDbContext _db;
    private readonly IHubContext<ClubHub> _hub;

    public RemoteProcessService(ClubDbContext db, IHubContext<ClubHub> hub)
    {
        _db = db;
        _hub = hub;
    }

    public async Task<List<ProcessInfo>> GetProcessesAsync(Guid machineGuid) =>
        await AskAsync<List<ProcessInfo>>(machineGuid, HubMethodNames.GetProcesses) ?? new List<ProcessInfo>();

    /// <summary>Asks the PC to end one process; a process that was ended gets a line in the event log.</summary>
    public async Task<EndProcessResult> EndProcessAsync(Guid machineGuid, int pcId, ProcessInfo process)
    {
        var result = await AskAsync<EndProcessResult>(machineGuid, HubMethodNames.EndProcess, process.Id, process.Name);

        if (result == EndProcessResult.Ended)
        {
            _db.EventLogEntries.Add(new EventLogEntry
            {
                Type = EventType.ProcessEnded,
                PcId = pcId,
                Message = $"Process ended: {process.Name} (PID {process.Id})"
            });
            await _db.SaveChangesAsync();
        }

        return result;
    }

    /// <summary>
    /// Asks one PC and waits for its answer, at most <see cref="AnswerTimeout"/>. Throws <see cref="PcNotConnectedException"/>
    /// when it has no connection and <see cref="TimeoutException"/> when it does not answer in time. Anything else (most often a
    /// client from before this feature: "Client didn't provide a result") comes through as SignalR's own exception.
    /// </summary>
    private async Task<T> AskAsync<T>(Guid machineGuid, string method, params object?[] args)
    {
        if (!ClubHub.TryGetConnectionId(machineGuid, out var connectionId))
            throw new PcNotConnectedException();

        using var timeout = new CancellationTokenSource(AnswerTimeout);
        try
        {
            return await _hub.Clients.Client(connectionId).InvokeCoreAsync<T>(method, args, timeout.Token);
        }
        catch (Exception) when (timeout.IsCancellationRequested)
        {
            // SignalR reports its own cancel as a HubException ("Invocation canceled by the server"), not as a cancellation.
            throw new TimeoutException($"The PC did not answer within {AnswerTimeout.TotalSeconds:0} s.");
        }
    }
}
