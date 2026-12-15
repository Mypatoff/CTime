using System.Collections.Generic;
using System.Linq;
using ClubControl.Shared.Dto;

namespace ClubControl.Shared;

/// <summary>What the admin panel's "Processes" window lists, and in which order. Pure, so it is unit-tested.</summary>
public static class ProcessListView
{
    /// <summary>
    /// The apps (processes with a window: games, launchers, browsers) are what the admin looks for, so by default only they
    /// are listed; the background processes only with <paramref name="includeBackground"/>. Biggest first (a game uses
    /// the most memory), then by name.
    /// </summary>
    public static List<ProcessInfo> ForDisplay(IEnumerable<ProcessInfo> processes, bool includeBackground) =>
        processes
            .Where(p => includeBackground || p.HasWindow)
            .OrderByDescending(p => p.HasWindow)
            .ThenByDescending(p => p.MemoryBytes)
            .ThenBy(p => p.Name, System.StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Memory in whole megabytes, as shown in the list.</summary>
    public static long MemoryMegabytes(long bytes) => bytes <= 0 ? 0 : (bytes + 1024 * 1024 - 1) / (1024 * 1024);
}
