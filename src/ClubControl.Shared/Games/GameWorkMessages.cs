using ClubControl.Shared.Security;

namespace ClubControl.Shared.Games;

public enum GameWorkKind
{
    /// <summary>On the PC the games come from: check a game for viruses and make its list of files.</summary>
    Prepare,
    /// <summary>Copy a game from another PC.</summary>
    Receive,
    /// <summary>Install Visual C++ and DirectX where they are missing.</summary>
    InstallHelpers,
}

public enum GameWorkState
{
    /// <summary>Nothing given to this PC yet (also after its client restarted).</summary>
    None,
    Running,
    Done,
    /// <summary>Stopped in the middle because the PC is needed (a player, a repair, an update). What was copied is kept.</summary>
    Paused,
    Failed,
}

public enum GameWorkProblem
{
    None,
    CannotConnect,
    ConnectionLost,
    NotEnoughSpace,
    /// <summary>A file of the game is open on the receiving PC, or Windows does not let us write it.</summary>
    CannotWrite,
    /// <summary>The files are not the ones on the list, e.g. because the game was changed while it was being sent.</summary>
    FilesChanged,
    CannotRead,
    /// <summary>Installing needs a Windows account that is an administrator.</summary>
    NeedsAdministrator,
    InstallFailed,
    /// <summary>The PC's client is from before this feature.</summary>
    OldClient,
    /// <summary>The server could not get the installers from Microsoft.</summary>
    CannotDownload,
    Other,
}

/// <summary>What a PC says when it is given work.</summary>
public enum GameWorkAnswer
{
    Accepted,
    /// <summary>Not locked right now, or already working on something else.</summary>
    NotNow,
    /// <summary>Not signed by this PC's own server.</summary>
    Refused,
    /// <summary>Asked to send a game it does not have ready (its client was restarted since).</summary>
    NotReady,
    /// <summary>Asked to send, but another program on this PC uses the port.</summary>
    CannotSend,
}

/// <summary>One thing for a PC to do. Travels signed, see <see cref="GameWorkSigning"/>.</summary>
public sealed class GameWorkOrder
{
    public string Id { get; set; } = "";
    public GameWorkKind Kind { get; set; }

    public string Game { get; set; } = "";              // Prepare, Receive
    public string ManifestSha256 { get; set; } = "";    // Receive: checksum of the list of files
    public string SenderAddress { get; set; } = "";     // Receive
    public List<GameHelperFile> Helpers { get; set; } = new(); // InstallHelpers
}

/// <summary>Tells a PC to let one other PC copy one game from it.</summary>
public sealed class GameOffer
{
    /// <summary>The same as the <see cref="GameWorkOrder.Id"/> of the PC that receives; it has to show it to get the files.</summary>
    public string Id { get; set; } = "";
    public string Game { get; set; } = "";
    public string ManifestSha256 { get; set; } = "";
    public string ReceiverAddress { get; set; } = "";
}

/// <summary>A PC's answer to "how far are you?".</summary>
public sealed class GameWorkStatus
{
    public string Id { get; set; } = "";
    public GameWorkState State { get; set; }
    public GameWorkProblem Problem { get; set; }

    /// <summary>More about the problem, for the admin to read (a file name, the missing GB).</summary>
    public string Detail { get; set; } = "";

    public long DoneBytes { get; set; }
    public long TotalBytes { get; set; }

    // Prepare
    public bool IsScanning { get; set; } // for viruses: that comes first and has no progress to show
    public string ManifestSha256 { get; set; } = "";
    public VirusScanResult? Scan { get; set; }

    // InstallHelpers
    public string CurrentHelper { get; set; } = "";
    public List<string> InstalledHelpers { get; set; } = new();
    public List<string> FailedHelpers { get; set; } = new();
    public bool NeedsRestart { get; set; }
}

/// <param name="Checked">False when Windows Defender is switched off or could not scan.</param>
/// <param name="Threats">What it found, e.g. "HackTool:Win32/Keygen".</param>
public sealed record VirusScanResult(bool Checked, List<string> Threats);

/// <param name="Name">File name on the server, see <see cref="GameHelper.FileName"/>.</param>
public sealed record GameHelperFile(string Id, string Name, string Sha256);

/// <summary>
/// Signs what the server tells a PC to copy or install, with the PC's own secret (same idea as <see cref="ClientUpdateAuth"/>).
/// Without it, anybody in the club's network could pretend to be the server and put a program on every PC.
/// </summary>
public static class GameWorkSigning
{
    // In front of the text, so that a signature made for something else can never be used here.
    private const string Order = "ctime-game-work:";
    private const string Offer = "ctime-game-offer:";

    public static string SignOrder(string tokenHash, string json) => ClientUpdateAuth.Sign(tokenHash, Order + json);
    public static bool VerifyOrder(string token, string json, string? signature) => ClientUpdateAuth.Verify(token, Order + json, signature);
    public static string SignOffer(string tokenHash, string json) => ClientUpdateAuth.Sign(tokenHash, Offer + json);
    public static bool VerifyOffer(string token, string json, string? signature) => ClientUpdateAuth.Verify(token, Offer + json, signature);
}
