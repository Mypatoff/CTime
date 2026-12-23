using System.Globalization;
using ClubControl.Server.Resources;
using ClubControl.Server.Services.Games;
using ClubControl.Shared.Games;

namespace ClubControl.Server.Tests;

/// <summary>The texts are looked up by the names of enum values, so a forgotten one would only be seen as "GameRowXyz" in the window.</summary>
public class GameTextsTests
{
    private static GameJobRow Row(GameRowState state, GameWorkProblem problem = GameWorkProblem.None, bool sending = false, double speed = 0,
        string detail = "", params string[] finished) =>
        new(7, 7, "", state, "Dota", 0.62, speed, finished.ToList(), problem, detail, sending, false);

    private static void In(string culture, Action check)
    {
        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        try { check(); }
        finally { CultureInfo.CurrentUICulture = before; }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    [InlineData("uz")]
    public void Every_state_and_every_problem_has_a_text(string culture) => In(culture, () =>
    {
        foreach (var state in Enum.GetValues<GameRowState>())
            Assert.DoesNotContain("GameRow", GameTexts.State(Row(state)));

        foreach (var problem in Enum.GetValues<GameWorkProblem>().Where(p => p != GameWorkProblem.None))
        {
            Assert.DoesNotContain("GameProblem", GameTexts.Problem(problem, "x"));
            Assert.DoesNotContain("GameRow", GameTexts.Problem(problem, ""));
            Assert.NotEqual("", GameTexts.Problem(problem, ""));
        }
    });

    [Fact]
    public void The_details_say_what_matters_and_nothing_else() => In("en", () =>
    {
        Assert.Equal("107 MB/s; sends to another PC", GameTexts.Detail(Row(GameRowState.Copying, sending: true, speed: 107 * 1024 * 1024)));
        Assert.Equal("Not enough free space on drive C: Dota 12 GB; ✔ CS", GameTexts.Detail(Row(GameRowState.Failed, GameWorkProblem.NotEnoughSpace, detail: "Dota 12 GB", finished: "CS")));
        Assert.Equal("nothing was missing", GameTexts.Detail(Row(GameRowState.Done)));
        Assert.Equal("", GameTexts.Detail(Row(GameRowState.Waiting)));
    });

    [Fact]
    public void The_card_shows_only_PCs_that_are_busy_with_a_running_job() => In("en", () =>
    {
        GameJobView View(GameJobRow row, bool running = true) => new(GameJobKind.SendGames, running, false, 0.5, new(), new() { row });

        Assert.Contains("62", GameTexts.Card(View(Row(GameRowState.Copying)), 7));
        Assert.Equal("", GameTexts.Card(View(Row(GameRowState.Copying)), 8));
        Assert.Equal("", GameTexts.Card(View(Row(GameRowState.Copying), running: false), 7));
        Assert.Equal("", GameTexts.Card(View(Row(GameRowState.Done)), 7));
        Assert.NotEqual("", GameTexts.Card(View(Row(GameRowState.Done, sending: true)), 7));
        Assert.Equal("", GameTexts.Card(null, 7));
    });
}
