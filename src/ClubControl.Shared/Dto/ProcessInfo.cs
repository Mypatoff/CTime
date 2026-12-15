namespace ClubControl.Shared.Dto;

/// <summary>
/// One running process on a gaming PC, as the client reports it when the admin panel opens "Processes"
/// (<see cref="HubMethodNames.GetProcesses"/>).
/// </summary>
public class ProcessInfo
{
    /// <summary>Process id. Windows reuses ids, so ending a process also checks <see cref="Name"/>.</summary>
    public int Id { get; set; }

    /// <summary>The name Windows gives it, without ".exe" ("steam", "cs2").</summary>
    public string Name { get; set; } = "";

    /// <summary>Title of its main window; empty when it has none.</summary>
    public string WindowTitle { get; set; } = "";

    /// <summary>Has a visible main window on the player's desktop: an app (game, browser, launcher), not a background process.</summary>
    public bool HasWindow { get; set; }

    public long MemoryBytes { get; set; }

    /// <summary>A Windows-critical process or ClubControl itself: listed, but cannot be ended (<see cref="ProcessNameList.IsProtected"/>).</summary>
    public bool IsProtected { get; set; }
}
