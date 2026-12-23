using ClubControl.Shared;

namespace ClubControl.Tests;

public class GameScreenFilesTests
{
    private const string Shell = @"C:\Program Files\ClubControl\Client\ClubControl.Shell.exe";

    [Fact]
    public void The_shell_value_is_quoted_and_recognised()
    {
        Assert.Equal("\"" + Shell + "\"", ShellCommand.ValueFor(Shell));
        Assert.True(ShellCommand.IsOurs(ShellCommand.ValueFor(Shell).ToUpperInvariant(), Shell));
        Assert.False(ShellCommand.IsOurs(null, Shell));
        Assert.False(ShellCommand.IsOurs("\"D:\\Old\\ClubControl.Shell.exe\"", Shell)); // moved install: written again
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("explorer.exe", false)]
    [InlineData("\"D:\\Old\\ClubControl.Shell.exe\"", false)]
    [InlineData(@"C:\OtherKiosk\kiosk.exe", true)]
    public void Only_another_programs_shell_is_foreign(string? value, bool expected) =>
        Assert.Equal(expected, ShellCommand.IsForeign(value));

    [Theory]
    [InlineData("\"C:\\Program Files\\Audio\\panel.exe\" -tray", @"C:\Program Files\Audio\panel.exe", "-tray")]
    [InlineData(@"C:\Program Files\Audio\panel.exe -tray", @"C:\Program Files\Audio\panel.exe", "-tray")]
    [InlineData(@"C:\Program Files\Audio\panel -tray", @"C:\Program Files\Audio\panel", "-tray")]
    [InlineData(@"C:\Program Files\Audio\panel.exe", @"C:\Program Files\Audio\panel.exe", "")]
    [InlineData("rundll32.exe sound.dll,Start", "rundll32.exe", "sound.dll,Start")]
    [InlineData("\"C:\\broken.exe", @"C:\broken.exe", "")]
    public void A_startup_command_is_split_into_program_and_arguments(string line, string file, string arguments) =>
        Assert.Equal((file, arguments), ShellCommand.Split(line, path => path == @"C:\Program Files\Audio\panel.exe"));

    [Fact]
    public void Programs_switched_off_in_Task_Manager_stay_off()
    {
        Assert.True(ShellCommand.IsStartupEnabled(null));
        Assert.True(ShellCommand.IsStartupEnabled(new byte[] { 2, 0, 0 }));
        Assert.True(ShellCommand.IsStartupEnabled(new byte[] { 6 }));
        Assert.False(ShellCommand.IsStartupEnabled(new byte[] { 3, 0, 0 }));
    }

    [Fact]
    public void The_desktop_is_followed_until_staff_save_a_choice()
    {
        Assert.False(new GameScreenConfig().IsChosenByStaff);

        var fromDesktop = GameScreenConfig.Parse(new GameScreenConfig { Games = { @"C:\a.lnk" }, GamesFromDesktop = true }.ToJson());
        Assert.False(fromDesktop.IsChosenByStaff);

        // Also a list saved by the first test version, which did not know GamesFromDesktop.
        Assert.True(GameScreenConfig.Parse("{\"Games\":[\"C:\\\\a.lnk\"]}").IsChosenByStaff);
    }

    [Fact]
    public void The_config_survives_its_file_and_a_damaged_file_gives_an_empty_one()
    {
        var config = new GameScreenConfig { Games = { @"C:\Users\Public\Desktop\Стим.lnk" }, BlockedProgramsCsv = "discord", ClubName = "Клуб", Language = LockScreenLanguage.Uzbek };

        var read = GameScreenConfig.Parse(config.ToJson());

        Assert.Equal(config.Games, read.Games);
        Assert.Equal(("discord", "Клуб", LockScreenLanguage.Uzbek), (read.BlockedProgramsCsv, read.ClubName, read.Language));
        Assert.Empty(GameScreenConfig.Parse("{ half a fi").Games);
        Assert.Empty(GameScreenConfig.Parse("{\"Games\":null,\"ClubName\":null}").Games);
        Assert.Empty(GameScreenConfig.Parse(null).Games);
    }

    [Fact]
    public void The_game_list_has_each_name_once_sorted_and_without_uninstallers()
    {
        var games = GameEntries.Build(
            new[] { @"C:\Users\Public\Desktop\Steam.lnk", @"C:\Users\club\Desktop\notes.txt" },
            new[] { @"C:\Start\Steam\steam.lnk", @"C:\Start\CS\CS 1.6.lnk", @"C:\Start\CS\Uninstall CS.lnk", @"C:\Start\Dota 2.url" });

        Assert.Equal(new[] { "CS 1.6", "Dota 2", "Steam" }, games.Select(g => g.Name));
        Assert.True(games[2].OnDesktop);
    }

    [Theory]
    [InlineData("[InternetShortcut]\r\nURL=steam://rungameid/730\r\nIconIndex=0", "steam://rungameid/730", false)]
    [InlineData("[InternetShortcut]\nurl=https://example.com", "https://example.com", true)]
    [InlineData("[InternetShortcut]", null, true)]
    public void Internet_shortcuts_to_web_pages_are_told_from_game_links(string text, string? url, bool opensBrowser)
    {
        Assert.Equal(url, GameEntries.UrlOf(text));
        Assert.Equal(opensBrowser, GameEntries.OpensBrowser(url));
    }

    [Fact]
    public void Games_start_with_normal_rights_normal_priority_and_no_time_limit()
    {
        var script = NormalRightsTask.BuildScript(@"C:\Club's\ClubControl.Shell.exe");

        Assert.Contains("-RunLevel Limited", script);
        Assert.Contains("-Priority 5", script);
        Assert.Contains("-ExecutionTimeLimit ([TimeSpan]::Zero)", script);
        Assert.Contains(@"-Execute 'C:\Club''s\ClubControl.Shell.exe'", script);
        Assert.True(script.IndexOf("Register-ScheduledTask") < script.IndexOf("Start-ScheduledTask"));
    }

    [Fact]
    public void An_update_ends_the_game_screen_before_files_are_replaced_and_again_before_a_rollback()
    {
        var script = ClientUpdateScript.Build(1, @"C:\new", @"C:\x", @"C:\app", "ClubControl.Client.exe", @"C:\bak", @"C:\ok.flag",
            singleInstanceMutexName: "M", companionProcess: "ClubControl.Shell");

        const string endIt = "taskkill.exe /F /IM 'ClubControl.Shell.exe'";
        var end = script.IndexOf(endIt);
        Assert.InRange(end, script.IndexOf("$guard.WaitOne(0)"), script.IndexOf(@"robocopy 'C:\new' 'C:\app'"));
        Assert.InRange(script.LastIndexOf(endIt), script.IndexOf("function Restore-OldBuild"), script.IndexOf(@"robocopy 'C:\bak' 'C:\app'"));
    }

    [Fact]
    public void The_server_update_does_not_touch_the_game_screen() =>
        Assert.DoesNotContain("ClubControl.Shell",
            ClientUpdateScript.Build(1, @"C:\new", @"C:\x", @"C:\app", "ClubControl.Server.exe", @"C:\bak", @"C:\ok.flag"));

    // ---- the folder a game is started in ----

    [Theory]
    [InlineData(@"C:\Games\CS", @"C:\Games\CS\hl.exe", @"C:\Games\CS")]            // the shortcut says it
    [InlineData(@"C:\Games\CS", @"C:\Games\CS\bin\start.exe", @"C:\Games\CS")]    // and may know better than the program's folder
    [InlineData("\"C:\\Games\\CS\"", @"C:\Games\CS\hl.exe", @"C:\Games\CS")]
    [InlineData("", @"C:\Games\CS\hl.exe", @"C:\Games\CS")]                       // empty: was the game screen's own folder
    [InlineData(null, @"C:\Games\CS\hl.exe", @"C:\Games\CS")]
    [InlineData(@"D:\Gone", @"C:\Games\CS\hl.exe", @"C:\Games\CS")]
    [InlineData("", @"C:\hl.exe", @"C:\")]
    [InlineData(null, null, "")]                                                  // a Steam link
    public void StartFolder_IsStartInOrTheFolderOfTheProgram(string? startIn, string? program, string expected)
    {
        Assert.Equal(expected, GameEntries.StartFolder(startIn, program, folder => folder == @"C:\Games\CS"));
    }
}
