using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ClubControl.Server.Data;
using ClubControl.Server.Data.Models;
using ClubControl.Shared;
using ClubControl.Shared.Dto;

namespace ClubControl.Server.Services;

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
    private readonly IPcLink _link;

    public RemoteProcessService(ClubDbContext db, IPcLink link)
    {
        _db = db;
        _link = link;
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

    private Task<T> AskAsync<T>(Guid machineGuid, string method, params object?[] args) =>
        _link.AskAsync<T>(machineGuid, AnswerTimeout, method, args);
}
