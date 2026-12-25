using System.Collections.Generic;
using System.Linq;
using ClubControl.Server.Services.Games;
using ClubControl.Shared.Games;

namespace ClubControl.Server.Resources;

/// <summary>File sizes for people: "12.3 GB".</summary>
public static class SizeText
{
    private const double Mb = 1024 * 1024;

    public static string Of(double bytes) =>
        bytes >= 1024 * Mb ? $"{bytes / (1024 * Mb):0.0} GB" : bytes >= Mb ? $"{bytes / Mb:0} MB" : $"{bytes / 1024:0} KB";
}

/// <summary>Turns a <see cref="GameJobView"/> into words. UI thread only, because the texts are in the panel's language.</summary>
public static class GameTexts
{
    public static string Problem(GameWorkProblem problem, string detail)
    {
        var text = Strings.Format("GameProblem" + problem, detail).Trim();
        return problem == GameWorkProblem.Other && detail == "" ? Strings.Get("GameRowFailed") : text;
    }

    public static string State(GameJobRow row) => row.State switch
    {
        GameRowState.Preparing => Strings.Format("GameRowPreparingFormat", GameRoots.Label(row.Current)),
        GameRowState.Copying => Strings.Format("GameRowCopyingFormat", GameRoots.Label(row.Current)),
        GameRowState.Installing => Strings.Format("GameRowInstallingFormat", GameRoots.Label(row.Current)),
        _ => Strings.Get("GameRow" + row.State),
    };

    /// <summary>The grey text next to the state: speed, what went wrong, what it has got.</summary>
    public static string Detail(GameJobRow row)
    {
        var parts = new List<string>();
        if (row.Problem != GameWorkProblem.None)
            parts.Add(Problem(row.Problem, row.Detail));
        if (row.BytesPerSecond > 0)
            parts.Add(SizeText.Of(row.BytesPerSecond) + "/s");
        if (row.IsSending)
            parts.Add(Strings.Get("GameRowSending"));
        if (row.State is GameRowState.Done or GameRowState.Failed)
            parts.Add(row.Finished.Count > 0 ? "✔ " + string.Join(", ", row.Finished.Select(GameRoots.Label)) : row.State == GameRowState.Done ? Strings.Get("GameRowNothingToDo") : "");
        if (row.NeedsRestart)
            parts.Add(Strings.Get("GameRowNeedsRestart"));
        return string.Join("; ", parts.Where(p => p != ""));
    }

    /// <summary>Everything about the games themselves that the admin should know, one line each.</summary>
    public static List<string> Notes(GameJobView view)
    {
        var notes = new List<string>();
        foreach (var item in view.Items)
        {
            if (view.Kind == GameJobKind.InstallHelpers && item.State == GameItemState.Preparing)
                notes.Add(Strings.Format("GameHelpersDownloadingFormat", $"{item.Percent:P0}"));
            else if (item.IsScanning)
                notes.Add(Strings.Format("GameItemScanningFormat", GameRoots.Label(item.Name)));
            else if (item.State == GameItemState.Failed)
                notes.Add(view.Kind == GameJobKind.InstallHelpers ? Problem(item.Problem, item.Detail) : $"{GameRoots.Label(item.Name)}: {Problem(item.Problem, item.Detail)}");
            else if (item.State == GameItemState.LeftOut)
                notes.Add(Strings.Format("GameItemLeftOutFormat", GameRoots.Label(item.Name)));
        }

        if (view.Items.Where(i => i.Scan is { Checked: false }).Select(i => GameRoots.Label(i.Name)).ToList() is { Count: > 0 } notChecked)
            notes.Add(Strings.Format("GameNotScannedFormat", string.Join(", ", notChecked)));
        return notes;
    }

    /// <summary>The short text on the PC's card, or "" when it is not working for the job right now.</summary>
    public static string Card(GameJobView? view, int pcId)
    {
        if (view is not { IsRunning: true } || view.Rows.FirstOrDefault(r => r.PcId == pcId) is not { } row)
            return "";

        return row.State switch
        {
            GameRowState.Copying => $"🎮 ⬇ {row.Percent:P0}",
            GameRowState.Installing => $"🎮 ⚙ {row.Percent:P0}",
            GameRowState.Preparing => "🎮 …",
            _ => row.IsSending ? "🎮 ⬆" : "",
        };
    }
}
