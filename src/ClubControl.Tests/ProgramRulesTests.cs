using ClubControl.Shared;

namespace ClubControl.Tests;

public class ProgramRulesTests
{
    private static readonly string[] UserFolders =
        { @"C:\Users\club\Downloads", @"C:\Users\club\Desktop", @"C:\Users\Public\Desktop", @"C:\Users\club\Documents", @"E:\" };

    private static ProgramRules Rules(string extra = "", params string[] chosen) => new(extra, UserFolders, chosen);

    [Theory]
    [InlineData("chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe")]
    [InlineData("msedge", null)]
    [InlineData("SystemSettings", @"C:\Windows\ImmersiveControlPanel\SystemSettings.exe")]
    [InlineData("Taskmgr", null)]
    [InlineData("browser", @"C:\Users\club\AppData\Local\Yandex\YandexBrowser\Application\browser.exe")]
    public void Browsers_and_Windows_settings_are_closed(string name, string? path) =>
        Assert.Equal(ProgramVerdict.BlockedName, Rules().Judge(name, path));

    [Theory]
    [InlineData("steam", @"C:\Program Files (x86)\Steam\steam.exe")]
    [InlineData("steamwebhelper", @"C:\Program Files (x86)\Steam\bin\cef\cef.win7x64\steamwebhelper.exe")]
    [InlineData("hl", @"D:\Games\CS 1.6\hl.exe")]
    [InlineData("browser", @"D:\Games\Some Game\browser.exe")]
    [InlineData("explorer", @"C:\Windows\explorer.exe")]
    [InlineData("powershell2", null)]
    [InlineData("msedgewebview2", @"C:\Program Files (x86)\Microsoft\EdgeWebView\Application\131.0.2903.70\msedgewebview2.exe")] // the web window needs it
    public void Games_and_Windows_itself_are_left_alone(string name, string? path) =>
        Assert.Equal(ProgramVerdict.Allowed, Rules().Judge(name, path));

    [Theory]
    [InlineData("setup", @"C:\Users\club\Downloads\Telegram Desktop\setup.exe")]
    [InlineData("cheat", @"c:/users/CLUB/desktop/cheat.exe")]
    [InlineData("autorun", @"E:\autorun.exe")]
    [InlineData("svchost", @"C:\Users\club\Downloads\svchost.exe")] // a virus with a Windows name
    public void Programs_from_the_players_folders_and_USB_sticks_are_closed(string name, string path) =>
        Assert.Equal(ProgramVerdict.BlockedFolder, Rules().Judge(name, path));

    [Fact]
    public void A_folder_whose_name_only_starts_the_same_is_not_a_user_folder() =>
        Assert.Equal(ProgramVerdict.Allowed, Rules().Judge("game", @"C:\Users\club\Desktop2\game.exe"));

    [Theory]
    [InlineData("cmd")]
    [InlineData("powershell")]
    [InlineData("msiexec")]
    public void Command_windows_are_closed_only_when_they_can_be_seen(string name) =>
        Assert.Equal(ProgramVerdict.BlockedWindow, Rules().Judge(name, null));

    [Theory]
    [InlineData("msedge", null, true)]
    [InlineData("browser", @"C:\Users\p\AppData\Local\Yandex\YandexBrowser\Application\browser.exe", true)]
    [InlineData("browser", @"D:\Games\Some Game\browser.exe", false)]
    [InlineData("regedit", null, false)]
    [InlineData("mshta", null, false)] // its web page is a script
    public void Only_the_page_of_a_real_browser_is_shown(string name, string? path, bool expected) => Assert.Equal(expected, ProgramRules.IsBrowser(name, path));

    [Fact]
    public void Extra_names_from_the_settings_are_closed_but_never_a_part_of_Windows()
    {
        var rules = Rules("discord.exe, winlogon.exe");

        Assert.Equal(ProgramVerdict.BlockedName, rules.Judge("Discord", @"C:\Users\club\AppData\Local\Discord\Discord.exe"));
        Assert.Equal(ProgramVerdict.Allowed, rules.Judge("winlogon", null));
    }

    [Fact]
    public void A_chosen_game_in_a_folder_on_the_desktop_runs_with_everything_in_its_folder()
    {
        var rules = Rules("", @"C:\Users\club\Desktop\CS 1.6\hl.exe");

        Assert.Equal(ProgramVerdict.Allowed, rules.Judge("hl", @"C:\Users\club\Desktop\CS 1.6\hl.exe"));
        Assert.Equal(ProgramVerdict.Allowed, rules.Judge("updater", @"C:\Users\club\Desktop\CS 1.6\bin\updater.exe"));
        Assert.Equal(ProgramVerdict.BlockedFolder, rules.Judge("other", @"C:\Users\club\Desktop\other.exe"));
    }

    [Theory]
    [InlineData(@"C:\Users\club\Desktop\game.exe")] // directly on the desktop
    [InlineData(@"C:\Users\club\game.exe")]         // above Downloads and the desktop
    [InlineData(@"E:\game.exe")]                    // the USB stick itself
    public void A_chosen_game_never_opens_a_whole_player_folder(string game)
    {
        var rules = Rules("", game);

        Assert.Equal(ProgramVerdict.Allowed, rules.Judge("game", game));
        Assert.Equal(ProgramVerdict.BlockedFolder, rules.Judge("virus", @"C:\Users\club\Downloads\virus.exe"));
        Assert.Equal(ProgramVerdict.BlockedFolder, rules.Judge("virus", @"E:\virus.exe"));
    }

    [Fact]
    public void Choosing_a_browser_does_not_allow_it() =>
        Assert.Equal(ProgramVerdict.BlockedName, Rules("", @"C:\Apps\chrome.exe").Judge("chrome", @"C:\Apps\chrome.exe"));

    [Theory]
    [InlineData(@"C:\Program Files (x86)\Steam\steam.exe", true)]
    [InlineData(@"C:\Games\CS 1.6\start.bat", true)]
    [InlineData(@"C:\Apps\chrome.exe", false)]
    [InlineData(@"C:\Windows\System32\cmd.exe", false)]
    [InlineData(@"C:\Windows\explorer.exe", false)]
    public void Only_programs_that_may_run_can_be_chosen(string path, bool expected) =>
        Assert.Equal(expected, Rules().CanBeChosen(path));

    [Theory]
    [InlineData(@"C:\Program Files (x86)\Steam\steam.exe", true)]
    [InlineData(@"D:\Games\CS 1.6\hl.exe", true)]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", false)]
    [InlineData(@"C:\Games\CS 1.6\start.bat", true)]
    [InlineData(@"C:\Users\club\Desktop\start.bat", false)]
    [InlineData(@"C:\Windows\System32\winrm.cmd", false)]
    [InlineData(@"C:\Windows\explorer.exe", false)]
    [InlineData(@"C:\Windows\System32\notepad.exe", false)]
    [InlineData(@"C:\Users\club\Downloads\virus.exe", false)]    // a player made a shortcut to a download
    [InlineData(@"C:\Users\club\Desktop\CS 1.6\hl.exe", false)] // only staff can allow that one
    [InlineData(@"E:\game.exe", false)]
    public void Only_installed_programs_get_on_the_game_screen_by_themselves(string path, bool expected) =>
        Assert.Equal(expected, Rules().CanShowByItself(path, @"C:\Windows"));
}
