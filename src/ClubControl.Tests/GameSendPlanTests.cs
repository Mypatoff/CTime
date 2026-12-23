using ClubControl.Shared.Games;

namespace ClubControl.Tests;

public class GameSendPlanTests
{
    private static readonly HashSet<(int, int)> NoProblems = new();

    /// <summary>Every transfer takes one round; returns how many rounds until everybody has everything.</summary>
    private static int Rounds(int pcs, string[] games, Func<int, int, bool>? isBusy = null)
    {
        var owners = games.ToDictionary(g => g, _ => new HashSet<int> { 0 });
        for (var round = 1; round < 500; round++)
        {
            var free = Enumerable.Range(0, pcs).Where(pc => isBusy?.Invoke(round, pc) != true).ToHashSet();
            var missing = Enumerable.Range(0, pcs).SelectMany(pc => games.Where(g => !owners[g].Contains(pc)).Select(g => (pc, g))).ToList();

            var next = GameSendPlan.Next(missing, owners, free, free, NoProblems);

            Assert.Equal(next.Count, next.Select(t => t.From).Distinct().Count());
            Assert.Equal(next.Count, next.Select(t => t.To).Distinct().Count());
            Assert.All(next, t => Assert.True(owners[t.Game].Contains(t.From) && !owners[t.Game].Contains(t.To) && free.Contains(t.From) && free.Contains(t.To)));
            foreach (var transfer in next)
                owners[transfer.Game].Add(transfer.To);
            if (owners.Values.All(set => set.Count == pcs))
                return round;
        }

        return int.MaxValue;
    }

    [Fact]
    public void Finished_PCs_help_so_the_number_doubles_every_round()
    {
        Assert.Equal(1, Rounds(2, ["Dota"]));
        Assert.Equal(5, Rounds(20, ["Dota"]));
        Assert.Equal(5, Rounds(30, ["Dota"]));
    }

    [Fact]
    public void Several_games_go_on_side_by_side()
    {
        // One after the other would be 5 x 5 rounds, and 19 is the least possible when everything comes from the first PC alone.
        Assert.InRange(Rounds(20, ["A", "B", "C", "D", "E"]), 5, 12);
    }

    [Fact]
    public void Players_who_come_and_go_only_slow_it_down()
    {
        var random = new Random(7);
        Assert.InRange(Rounds(20, ["A", "B", "C"], (_, _) => random.Next(3) == 0), 5, 40);
    }

    [Fact]
    public void Nothing_happens_while_the_only_PC_with_the_game_is_in_use()
    {
        var owners = new Dictionary<string, HashSet<int>> { ["Dota"] = [1] };
        Assert.Empty(GameSendPlan.Next([(2, "Dota")], owners, new HashSet<int> { 2 }, new HashSet<int> { 2 }, NoProblems));
        Assert.Empty(GameSendPlan.Next([(2, "Other")], owners, new HashSet<int> { 1, 2 }, new HashSet<int> { 1, 2 }, NoProblems)); // not prepared yet
    }

    [Fact]
    public void Two_PCs_that_cannot_reach_each_other_use_a_third()
    {
        var owners = new Dictionary<string, HashSet<int>> { ["Dota"] = [1, 3] };
        var free = new HashSet<int> { 1, 2, 3 };
        Assert.Equal([new GameTransfer(3, 2, "Dota")], GameSendPlan.Next([(2, "Dota")], owners, free, free, new HashSet<(int, int)> { (1, 2) }));
    }
}
