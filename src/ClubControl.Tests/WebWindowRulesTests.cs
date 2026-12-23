using ClubControl.Shared;

namespace ClubControl.Tests;

/// <summary>What the web window of the game screen opens: FACEIT and its logins, and no way out from there.</summary>
public class WebWindowRulesTests
{
    [Theory]
    [InlineData("https://www.faceit.com/en/cs2")]
    [InlineData("https://faceit.com")]
    [InlineData("https://accounts.faceit.com/login?redirect=https%3A%2F%2Fexample.com")]
    [InlineData("HTTPS://WWW.FACEIT.COM/")]
    [InlineData("https://steamcommunity.com/openid/login?openid.mode=checkid_setup")]
    [InlineData("https://steamcommunity.com/openid")]
    [InlineData("https://login.steampowered.com/jwt/finalizelogin")]
    [InlineData("https://accounts.google.com/o/oauth2/v2/auth?client_id=1")]
    public void FACEIT_and_its_logins_open(string address)
    {
        Assert.True(WebWindowRules.IsPage(address));
        Assert.True(WebWindowRules.MayGoTo(address));
    }

    [Theory]
    [InlineData("https://www.google.com/search?q=faceit.com")]
    [InlineData("https://mail.google.com/")]
    [InlineData("https://www.youtube.com/")]
    [InlineData("https://faceit.com.example.org/")]
    [InlineData("https://notfaceit.com/")]
    [InlineData("https://example.org/https://www.faceit.com/")]
    [InlineData("https://www.faceit.com@example.org/")]
    [InlineData("https://user@www.faceit.com/")]
    [InlineData("https://www.faceit.com:8443/")]
    [InlineData("https://fаceit.com/")] // the "а" is a Cyrillic letter
    [InlineData("http://www.faceit.com/")]
    [InlineData("https://steamcommunity.com/id/somebody")]
    [InlineData("https://steamcommunity.com/openid/../id/somebody")]
    [InlineData("https://steamcommunity.com/openidx")]
    [InlineData("https://steamcommunity.com/linkfilter/?u=https%3A%2F%2Fexample.org")]
    [InlineData("https://store.steampowered.com/app/730")]
    [InlineData("file:///C:/Windows/System32/cmd.exe")]
    [InlineData("edge://settings")]
    [InlineData("ms-settings:network")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,hello")]
    [InlineData("view-source:https://www.faceit.com/")]
    [InlineData("search-ms:query=x")]
    [InlineData("https://")]
    [InlineData("nonsense")]
    public void Nothing_else_opens(string address)
    {
        Assert.False(WebWindowRules.IsPage(address));
        Assert.False(WebWindowRules.MayGoTo(address));
    }

    [Theory]
    [InlineData("http://127.0.0.1:51234/callback?code=1")]
    [InlineData("http://localhost:8080/")]
    [InlineData("about:blank")]
    public void A_login_can_go_back_to_a_program_on_this_PC_but_no_browser_is_replaced_for_that(string address)
    {
        Assert.True(WebWindowRules.MayGoTo(address));
        Assert.False(WebWindowRules.IsPage(address));
    }

    [Theory]
    [InlineData("faceit://login?token=1", true)]
    [InlineData("faceit-client:auth", true)]
    [InlineData("steam://connect/1.2.3.4:27015/password", true)]
    [InlineData("steam://run/730//+connect%201.2.3.4:27015", true)]
    [InlineData("steam://rungameid/730", true)]
    [InlineData("steam://openurl/https://example.org", false)]
    [InlineData("steam://open/console", false)]
    [InlineData("steam://install/730", false)]
    [InlineData("discord://something", false)]
    [InlineData("ms-settings:", false)]
    [InlineData("https://www.faceit.com/", false)]
    [InlineData("https://connect/", false)]
    [InlineData("https://run/", false)]
    [InlineData(null, false)]
    public void Only_FACEIT_and_starting_a_game_in_Steam_are_program_links(string? address, bool expected) =>
        Assert.Equal(expected, WebWindowRules.IsProgramLink(address));

    [Theory]
    [InlineData(@"""C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"" --single-argument https://accounts.faceit.com/login?a=1&b=2", "https://accounts.faceit.com/login?a=1&b=2")]
    [InlineData(@"""C:\Program Files\Google\Chrome\Application\chrome.exe"" -- ""https://www.faceit.com/en""", "https://www.faceit.com/en")]
    [InlineData(@"""C:\Program Files\Mozilla Firefox\firefox.exe"" -osint -url ""https://www.faceit.com/en""", "https://www.faceit.com/en")]
    [InlineData(@"msedge.exe --app=https://www.faceit.com/", "https://www.faceit.com/")]
    [InlineData(@"msedge.exe https://example.org/ https://www.faceit.com/", null)]
    [InlineData(@"msedge.exe https://example.org/?to=https://www.faceit.com/", null)]
    [InlineData(@"msedge.exe http://example.org/ https://www.faceit.com/", null)]
    [InlineData(@"msedge.exe --type=crashpad-handler --url=https://clients2.google.com/cr/report", null)]
    [InlineData(@"""C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"" --no-startup-window", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_page_a_browser_was_started_for(string? commandLine, string? expected) =>
        Assert.Equal(expected, WebWindowRules.PageIn(commandLine));

    [Theory]
    [InlineData("https://example.org/login?token=secret", "https://example.org")]
    [InlineData("ms-settings:network", "ms-settings:")]
    [InlineData("nonsense", "?")]
    public void The_log_never_gets_the_whole_address(string address, string expected) =>
        Assert.Equal(expected, WebWindowRules.PlaceOf(address));
}
