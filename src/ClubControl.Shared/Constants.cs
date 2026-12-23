namespace ClubControl.Shared;

public static class NetworkConstants
{
    public const int SignalRPort = 5050;
    public const int DiscoveryPort = 5051;
    public const string HubRoute = "/clubhub";

    /// <summary>Plain HTTP GET on the same host/port as the hub - see ClientUpdateFile on the server.</summary>
    public const string ClientUpdateRoute = "/client-update/package";

    /// <summary>Plain HTTP GET: the Visual C++ / DirectX installers, for "Install game helpers" (see GameHelperFiles on the server).</summary>
    public const string GameHelpersRoute = "/game-helpers";

    /// <summary>The firewall rule on a gaming PC that other PCs copy games from. The uninstaller removes it by this name.</summary>
    public const string GamesFirewallRule = "CTime games (TCP 5052)";

    // UDP discovery is a two-line text exchange, not JSON, so it is easy to read in a packet sniffer.
    public const string DiscoveryRequestText = "CLUBCONTROL_DISCOVER";
    public const string DiscoveryResponsePrefix = "CLUBCONTROL_SERVER";
}

public static class HubMethodNames
{
    // Client -> server
    public const string Heartbeat = "Heartbeat";

    /// <summary>Tells the server (for the event log only) that staff unlocked this PC with the hotkey.</summary>
    public const string ReportManualUnlock = "ReportManualUnlock";

    /// <summary>Tells the server that staff closed Repair with the same hotkey: the PC has locked itself again.</summary>
    public const string ReportRepairEnded = "ReportRepairEnded";

    // Server -> client
    public const string ReceiveCommand = "ReceiveCommand";

    // Server -> client questions that wait for the PC's answer (SignalR "client results"). The PC only answers; it can
    // never call these itself, so the hub still exposes nothing but Heartbeat and the two Repair reports above to the PCs.

    /// <summary>Answer: the processes running on this PC (a list of <see cref="Dto.ProcessInfo"/>).</summary>
    public const string GetProcesses = "GetProcesses";

    /// <summary>Arguments: process id and name. Answer: an <see cref="EndProcessResult"/>.</summary>
    public const string EndProcess = "EndProcess";

    // Sending games and installing helpers (see Games.GameWorker). The orders are signed, so that only this PC's own server can give them.

    /// <summary>Answer: the games in C:\Games (a list of <see cref="Games.GameInfo"/>).</summary>
    public const string ListGames = "ListGames";

    /// <summary>Arguments: a <see cref="Games.GameWorkOrder"/> as JSON and its signature. Answer: a <see cref="Games.GameWorkAnswer"/>.</summary>
    public const string StartGameWork = "StartGameWork";

    /// <summary>Arguments: a <see cref="Games.GameOffer"/> as JSON and its signature. Answer: a <see cref="Games.GameWorkAnswer"/>.</summary>
    public const string OfferGame = "OfferGame";

    /// <summary>Answer: how far this PC is (<see cref="Games.GameWorkStatus"/>).</summary>
    public const string GetGameWork = "GetGameWork";

    /// <summary>Argument: the id of the order. Answer: true.</summary>
    public const string StopGameWork = "StopGameWork";
}
