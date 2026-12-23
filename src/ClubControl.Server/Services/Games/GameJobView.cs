using System.Collections.Generic;
using ClubControl.Shared.Games;

namespace ClubControl.Server.Services.Games;

public enum GameJobKind
{
    SendGames,
    InstallHelpers,
}

public enum GameItemState
{
    /// <summary>Not checked and listed yet (or it has to be done again).</summary>
    ToPrepare,
    Preparing,
    /// <summary>Windows Defender found something: the admin decides whether it is sent.</summary>
    NeedsDecision,
    Ready,
    LeftOut,
    Failed,
}

public enum GameRowState
{
    /// <summary>Its turn comes when a PC that has the game is free.</summary>
    Waiting,
    PcOff,
    PcInUse,
    Preparing,
    Copying,
    Installing,
    /// <summary>The PC the games come from: nothing to do for itself at the moment.</summary>
    Source,
    Done,
    Failed,
}

/// <summary>One game of the job (or the one item "helpers").</summary>
public sealed record GameJobItem(string Name, GameItemState State, double Percent, bool IsScanning, VirusScanResult? Scan, GameWorkProblem Problem, string Detail);

/// <summary>One PC of the job, as the progress window and the card show it.</summary>
/// <param name="Current">The game or helper it is busy with.</param>
/// <param name="Finished">What it has got: names of games or helpers.</param>
/// <param name="IsSending">Another PC copies from it right now.</param>
public sealed record GameJobRow(int PcId, int? Number, string Name, GameRowState State, string Current, double Percent, double BytesPerSecond,
    List<string> Finished, GameWorkProblem Problem, string Detail, bool IsSending, bool NeedsRestart);

/// <summary>
/// The state of the job at one moment. Never changed after it is made, so the window can read it at any time. It holds no texts
/// for people: those are made on the UI thread, which knows the language.
/// </summary>
public sealed record GameJobView(GameJobKind Kind, bool IsRunning, bool WasStopped, double Percent, List<GameJobItem> Items, List<GameJobRow> Rows);
