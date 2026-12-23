namespace ClubControl.Shared;

/// <summary>What kind of billable thing a Pc row represents (SPEC extension: not every billable thing is a computer).</summary>
public enum ResourceKind
{
    Computer,
    Other
}

public enum PcState
{
    Free,
    Locked,
    PrepaySession,
    PostpaySession,
    LimitReached,
    ManualUnlocked
}

public enum SessionType
{
    Prepay,
    Postpay,
    Free
}

public enum SessionStatus
{
    Active,
    Ended
}

public enum EventType
{
    PcConnected,
    PcDisconnected,
    SessionStarted,
    SessionEnded,
    SessionExtended,
    SessionMoved,
    Warning,
    LimitReached,
    OfflineUnlock,
    PowerCommand,
    AuthRejected,
    ManualUnlock,
    ItemAdded,
    ShiftOpened,
    ShiftClosed,
    BarSale,
    BarPaid,
    LoggedIn,
    ProcessEnded,
    RepairEnded,
    /// <summary>Games copied from PC to PC, or Visual C++ / DirectX installed.</summary>
    Games
}

/// <summary>What a gaming PC answers to "end this process" (<see cref="HubMethodNames.EndProcess"/>).</summary>
public enum EndProcessResult
{
    Ended,
    /// <summary>Not running any more (it closed by itself, or the id now belongs to another program).</summary>
    NotRunning,
    /// <summary>Windows-critical or ClubControl itself: refused.</summary>
    Protected,
    /// <summary>Windows refused, or it did not close within a few seconds.</summary>
    Failed
}

/// <summary>Who is using the admin panel (see <see cref="StaffAccount"/>).</summary>
public enum UserRole
{
    Admin,
    Staff
}

public enum LockScreenLanguage
{
    Uzbek,
    Russian,
    English
}

public enum AdminPanelLanguage
{
    Russian,
    Uzbek
}

public enum AfterSessionAction
{
    CloseProcesses,
    Restart,
    Shutdown
}

public enum CommandType
{
    Lock,
    Unlock,
    StartSession,
    UpdateSession,
    EndSession,
    Shutdown,
    Restart,
    ApplySettings,
    ProvisionToken,
    UpdateClient
}
