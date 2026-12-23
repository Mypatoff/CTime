namespace ClubControl.Shared.Games;

/// <summary>One PC copies one game from another.</summary>
public readonly record struct GameTransfer(int From, int To, string Game);

/// <summary>
/// Decides who copies from whom next. Every PC that has a game complete helps to send it, one receiver at a time, so the number
/// of PCs that have it doubles every round: 20 PCs need 5 rounds instead of 19.
/// </summary>
public static class GameSendPlan
{
    /// <param name="missing">What still has to be copied: PC and game.</param>
    /// <param name="owners">For every game the PCs that have it complete.</param>
    /// <param name="freeToReceive">PCs that are locked and not working on anything.</param>
    /// <param name="freeToSend">PCs that are locked and not sending. They may be receiving another game: a network cable carries both.</param>
    /// <param name="avoid">Pairs that could not reach each other.</param>
    public static List<GameTransfer> Next(
        IReadOnlyCollection<(int Pc, string Game)> missing,
        IReadOnlyDictionary<string, HashSet<int>> owners,
        IReadOnlySet<int> freeToReceive,
        IReadOnlySet<int> freeToSend,
        IReadOnlySet<(int From, int To)> avoid)
    {
        var result = new List<GameTransfer>();
        var receiving = new HashSet<int>();
        var sending = new HashSet<int>();

        // The game the fewest PCs have comes first: the sooner a second PC has it, the sooner two can send it. Among PCs with the
        // same need the one that still misses the most games goes first, so that they all finish at about the same time.
        var openPerPc = missing.GroupBy(m => m.Pc).ToDictionary(g => g.Key, g => g.Count());
        var order = missing
            .Where(m => freeToReceive.Contains(m.Pc) && owners.ContainsKey(m.Game))
            .OrderBy(m => owners[m.Game].Count)
            .ThenByDescending(m => openPerPc[m.Pc])
            .ThenBy(m => m.Pc);

        foreach (var (pc, game) in order)
        {
            if (receiving.Contains(pc))
                continue;

            // Prefer the sender with the fewest games: the first PC has them all and is the only choice for the rare ones.
            var from = owners[game]
                .Where(owner => owner != pc && freeToSend.Contains(owner) && !sending.Contains(owner) && !avoid.Contains((owner, pc)))
                .OrderBy(owner => owners.Values.Count(set => set.Contains(owner)))
                .ThenBy(owner => owner)
                .Cast<int?>()
                .FirstOrDefault();
            if (from is not { } sender)
                continue;

            receiving.Add(pc);
            sending.Add(sender);
            result.Add(new GameTransfer(sender, pc, game));
        }

        return result;
    }
}
