using ClubControl.Shared;

namespace ClubControl.Tests;

/// <summary>What the web window of the game screen opens: the page a program asked for, its login, and no way out from there.</summary>
public class WebWindowRulesTests
{
    private static WebVisit Visit(string page) => WebVisit.To(page) ?? throw new ArgumentException($"{page} does not open");

    // ---- which pages a program may open ----

    [Theory]
    [InlineData("https://accounts.faceit.com/login?redirect=https%3A%2F%2Fexample.com", "faceit.com")]
    [InlineData("HTTPS://WWW.FACEIT.COM/", "faceit.com")]
    [InlineData("https://www.epicgames.com/id/login?lang=en", "epicgames.com")]
    [InlineData("https://auth.riotgames.com/authorize?client_id=1", "riotgames.com")]
    [InlineData("https://discord.com/login", "discord.com")]
    [InlineData("https://login.game.co.uk/", "game.co.uk")]
    [InlineData("https://accounts.google.com/o/oauth2/v2/auth?client_id=1", "accounts.google.com")]
    [InlineData("https://accounts.google.co.uz/signin", "accounts.google.co.uz")]
    [InlineData("https://passport.yandex.ru/auth", "passport.yandex.ru")]
    [InlineData("http://127.0.0.1:51234/start", "127.0.0.1")]
    [InlineData("http://localhost:8080/", "localhost")]
    public void A_page_of_any_program_opens(string page, string name) => Assert.Equal(name, Visit(page).Name);

    [Theory]
    [InlineData("https://www.google.com/search?q=faceit.com")]
    [InlineData("https://mail.google.com/")]
    [InlineData("https://www.google.com.tr/")]
    [InlineData("https://www.bing.com/search?q=get+help")]
    [InlineData("https://yandex.ru/")]
    [InlineData("https://ya.ru/")]
    [InlineData("https://192.168.1.1/")] // the router
    [InlineData("http://192.168.1.10:5050/")]
    [InlineData("https://3232235777/")] // the same as one number
    [InlineData("https://[fe80::1]/")]
    [InlineData("http://router/")]
    [InlineData("http://server.local/")]
    [InlineData("https://www.faceit.com@example.org/")]
    [InlineData("https://user@www.faceit.com/")]
    [InlineData("https://www.faceit.com:8443/")]
    [InlineData("file:///C:/Windows/System32/cmd.exe")]
    [InlineData(@"\\server\games")]
    [InlineData("edge://settings")]
    [InlineData("ms-settings:network")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,hello")]
    [InlineData("view-source:https://www.faceit.com/")]
    [InlineData("about:blank")]
    [InlineData("https://")]
    [InlineData("nonsense")]
    [InlineData("")]
    [InlineData(null)]
    public void Search_the_clubs_own_network_and_Windows_do_not_open(string? page) => Assert.False(WebWindowRules.CanOpen(page));

    [Fact]
    public void A_page_without_encryption_opens_with_it() =>
        Assert.Equal("https://www.game.com/news?a=1", Visit("http://www.game.com/news?a=1").Page);

    // ---- where it may go from there ----

    [Theory]
    [InlineData("https://www.faceit.com/en/cs2")]
    [InlineData("https://cdn.accounts.faceit.com/")]
    [InlineData("http://www.faceit.com/")]
    [InlineData("https://steamcommunity.com/openid/login?openid.mode=checkid_setup")]
    [InlineData("https://login.steampowered.com/jwt/finalizelogin")]
    [InlineData("https://accounts.google.com/o/oauth2/v2/auth?client_id=1")]
    [InlineData("https://accounts.google.de/accounts/SetSID")]
    [InlineData("https://www.facebook.com/v19.0/dialog/oauth?client_id=1")]
    [InlineData("https://www.facebook.com/login.php?next=x")]
    [InlineData("https://login.live.com/oauth20_authorize.srf")]
    [InlineData("https://discord.com/oauth2/authorize?client_id=1")]
    [InlineData("https://id.vk.com/auth")]
    [InlineData("http://127.0.0.1:51234/callback?code=1")]
    [InlineData("about:blank")]
    [InlineData("com.epicgames.launcher://login?code=1")]
    public void A_visit_covers_the_site_and_the_usual_logins(string address) =>
        Assert.True(Visit("https://www.faceit.com/").MayGoTo(address));

    [Theory]
    [InlineData("https://www.google.com/search?q=faceit.com")]
    [InlineData("https://accounts.google.evil.com/")]
    [InlineData("https://accounts.google.com.example.org/")]
    [InlineData("http://accounts.google.com/")]
    [InlineData("https://www.youtube.com/")]
    [InlineData("https://faceit.com.example.org/")]
    [InlineData("https://notfaceit.com/")]
    [InlineData("https://example.org/https://www.faceit.com/")]
    [InlineData("https://fаceit.com/")] // the "а" is a Cyrillic letter
    [InlineData("https://steamcommunity.com/id/somebody")]
    [InlineData("https://steamcommunity.com/openid/../id/somebody")]
    [InlineData("https://steamcommunity.com/openidx")]
    [InlineData("https://steamcommunity.com/linkfilter/?u=https%3A%2F%2Fexample.org")]
    [InlineData("https://www.facebook.com/somebody")]
    [InlineData("https://www.facebook.com/v19.0/somebody")]
    [InlineData("https://discord.com/channels/1")]
    [InlineData("https://192.168.1.1/")]
    [InlineData("file:///C:/")]
    [InlineData("ms-settings:network")]
    [InlineData("microsoft-edge:https://example.org")]
    [InlineData("search-ms:query=x")]
    [InlineData("nonsense")]
    public void Everything_else_is_a_way_out_and_refused(string address) =>
        Assert.False(Visit("https://www.faceit.com/").MayGoTo(address));

    [Theory]
    [InlineData("https://account.battle.net/login", "https://www.blizzard.com/")]
    [InlineData("https://sisu.xboxlive.com/connect", "https://www.minecraft.net/")]
    [InlineData("https://www.epicgames.com/id/login", "https://www.fortnite.com/")]
    public void Sites_of_one_company_belong_together(string page, string other) => Assert.True(Visit(page).MayGoTo(other));

    [Fact]
    public void Another_country_with_the_same_ending_is_another_site()
    {
        Assert.False(Visit("https://login.game.co.uk/").MayGoTo("https://example.co.uk/"));
        Assert.False(Visit("https://game.com.tr/").MayGoTo("https://example.com.tr/"));
    }

    [Fact]
    public void Where_the_programs_page_leads_by_itself_belongs_to_it()
    {
        // The window opens the first page itself, which WebView2 reports like a click; a page that is passed on keeps its number.
        var visit = Visit("http://localhost:3000/login");
        Assert.True(visit.Allows("http://localhost:3000/login", 7, byPlayer: true));
        Assert.True(visit.Allows("https://go.short.link/abc", 7, byPlayer: true));
        Assert.True(visit.Allows("https://login.launcher.com/?a=1", 8, byPlayer: false)); // passed on by a script

        Assert.Equal("launcher.com", visit.Name);
        Assert.True(visit.Allows("https://www.launcher.com/register", 9, byPlayer: true));
        Assert.False(visit.Allows("https://www.youtube.com/", 10, byPlayer: true));
    }

    [Fact]
    public void After_the_first_click_nothing_is_added_any_more()
    {
        var visit = Visit("https://www.faceit.com/");
        Assert.True(visit.Allows("https://www.faceit.com/", 1, byPlayer: true));
        Assert.True(visit.Allows("https://www.faceit.com/leaving?to=example.org", 2, byPlayer: true));
        Assert.False(visit.Allows("https://example.org/", 2, byPlayer: true)); // passed on by the site
        Assert.False(visit.Allows("https://example.org/", 3, byPlayer: false)); // or by its script
    }

    [Fact]
    public void The_programs_page_cannot_lead_to_a_search_engine_or_the_router_either()
    {
        var visit = Visit("https://short.link/abc");
        Assert.True(visit.Allows("https://short.link/abc", 1, byPlayer: true));
        Assert.False(visit.Allows("https://www.google.com/search?q=x", 1, byPlayer: true));
        Assert.False(visit.Allows("http://192.168.1.1/", 1, byPlayer: true));
        Assert.True(visit.Allows("https://accounts.google.com/signin", 1, byPlayer: true));
        Assert.False(visit.MayGoTo("https://mail.google.com/"));
    }

    [Fact]
    public void A_page_that_leads_on_and_on_is_stopped()
    {
        var visit = Visit("https://ads0.com/");
        Assert.Contains(Enumerable.Range(1, 20), i => !visit.Allows($"https://ads{i}.com/", 1, byPlayer: false));
    }

    // ---- links to programs ----

    [Theory]
    [InlineData("faceit://login?token=1", true)]
    [InlineData("com.epicgames.launcher://x", true)]
    [InlineData("riotclient:auth", true)]
    [InlineData("discord://something", true)]
    [InlineData("steam://connect/1.2.3.4:27015/password", true)]
    [InlineData("steam://run/730//+connect%201.2.3.4:27015", true)]
    [InlineData("steam://rungameid/730", true)]
    [InlineData("steam://openurl/https://example.org", false)]
    [InlineData("steam://open/console", false)]
    [InlineData("steam://install/730", false)]
    [InlineData("ms-settings:", false)]
    [InlineData("ms-windows-store://home", false)]
    [InlineData("MICROSOFT-EDGE:https://example.org", false)]
    [InlineData("search-ms:query=x", false)]
    [InlineData("shell:startup", false)]
    [InlineData("file:///C:/", false)]
    [InlineData(@"C:\Windows\explorer.exe", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("https://www.faceit.com/", false)]
    [InlineData("https://connect/", false)]
    [InlineData(null, false)]
    public void Links_that_can_belong_to_a_program(string? address, bool expected) => Assert.Equal(expected, WebWindowRules.IsProgramLink(address));

    // ---- the browser that was started ----

    [Theory]
    [InlineData(@"""C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"" --single-argument https://accounts.faceit.com/login?a=1&b=2", "https://accounts.faceit.com/login?a=1&b=2")]
    [InlineData(@"""C:\Program Files\Google\Chrome\Application\chrome.exe"" -- ""https://www.epicgames.com/id/login""", "https://www.epicgames.com/id/login")]
    [InlineData(@"""C:\Program Files\Mozilla Firefox\firefox.exe"" -osint -url ""https://discord.com/login""", "https://discord.com/login")]
    [InlineData(@"msedge.exe --app=https://www.faceit.com/", "https://www.faceit.com/")]
    [InlineData(@"chrome.exe http://127.0.0.1:5000/start", "http://127.0.0.1:5000/start")]
    [InlineData(@"msedge.exe https://www.bing.com/search?q=help", null)]
    [InlineData(@"msedge.exe --type=crashpad-handler --url=https://clients2.google.com/cr/report", null)]
    [InlineData(@"chrome.exe --type=renderer https://www.faceit.com/", null)]
    [InlineData(@"msedge.exe --update-url=https://msedge.api.cdp.microsoft.com/", null)]
    [InlineData(@"msedge.exe --single-argument microsoft-edge:https://www.faceit.com/", null)]
    [InlineData(@"""C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"" --no-startup-window", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_page_a_browser_was_started_for(string? commandLine, string? expected) =>
        Assert.Equal(expected, WebWindowRules.PageIn(commandLine));

    [Theory]
    [InlineData("https://www.faceit.com/en", true)]
    [InlineData("https://faceit.com", true)]
    [InlineData("https://faceit.com.example.org/", false)]
    [InlineData("https://free-games.example.org/", false)]
    [InlineData("steam://rungameid/730", false)]
    [InlineData(null, false)]
    public void Only_a_shortcut_to_FACEIT_stands_among_the_games(string? address, bool expected) =>
        Assert.Equal(expected, WebWindowRules.IsLikeAGame(address));

    [Theory]
    [InlineData("https://example.org/login?token=secret", "https://example.org")]
    [InlineData("ms-settings:network", "ms-settings:")]
    [InlineData("nonsense", "?")]
    public void The_log_never_gets_the_whole_address(string address, string expected) =>
        Assert.Equal(expected, WebWindowRules.PlaceOf(address));
}
