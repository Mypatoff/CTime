using System.Text.RegularExpressions;

namespace ClubControl.Shared;

/// <summary>
/// What the web window of the game screen may open (SPEC 7d). Launchers log in through a browser, and browsers are closed on these
/// PCs, so their page opens in that window instead. Which pages belong to it afterwards decides <see cref="WebVisit"/>.
/// Pure logic, unit-tested.
/// </summary>
public static partial class WebWindowRules
{
    /// <summary>
    /// The logins behind buttons like "Continue with Google", allowed on every visit. With paths, only these parts of the site: the
    /// rest of Steam or Facebook is full of links to other places.
    /// </summary>
    private static readonly (string Host, string[] Paths)[] Logins =
    {
        ("steamcommunity.com", ["/openid", "/login"]),
        ("store.steampowered.com", ["/login"]),
        ("login.steampowered.com", []),
        ("accounts.google.com", []), // and its other countries, see IsLogin
        ("accounts.youtube.com", ["/accounts"]),
        ("appleid.apple.com", []),
        ("idmsa.apple.com", []),
        ("account.apple.com", ["/auth", "/sign-in"]),
        // Microsoft and Xbox
        ("login.live.com", []),
        ("signup.live.com", []),
        ("account.live.com", []),
        ("login.microsoftonline.com", []),
        ("login.microsoft.com", []),
        ("sisu.xboxlive.com", []),
        ("user.auth.xboxlive.com", []),
        // Facebook puts a version in front ("/v19.0/dialog/oauth"), see IsLogin
        ("www.facebook.com", FacebookLogin),
        ("m.facebook.com", FacebookLogin),
        ("discord.com", ["/oauth2", "/login", "/register"]),
        ("id.twitch.tv", []),
        ("www.twitch.tv", ["/login"]),
        ("x.com", XLogin),
        ("twitter.com", XLogin),
        ("api.x.com", ["/oauth"]),
        ("api.twitter.com", ["/oauth"]),
        // Game companies whose account also works somewhere else
        ("www.epicgames.com", ["/id"]),
        ("accounts.ea.com", []),
        ("signin.ea.com", []),
        ("connect.ubisoft.com", []),
        ("account.battle.net", []),
        ("oauth.battle.net", []),
        ("auth.riotgames.com", []),
        ("authenticate.riotgames.com", []),
        ("xsso.riotgames.com", []),
        ("signin.rockstargames.com", []),
        ("my.account.sony.com", []),
        ("ca.account.sony.com", []),
        ("id.sonyentertainmentnetwork.com", []),
        ("auth.api.sonyentertainmentnetwork.com", []),
        ("accounts.nintendo.com", []),
        ("id.vk.com", []), ("oauth.vk.com", []), ("login.vk.com", []),
        ("id.vk.ru", []), ("oauth.vk.ru", []), ("login.vk.ru", []),
        ("passport.yandex.ru", []), ("oauth.yandex.ru", []),
        ("passport.yandex.com", []), ("oauth.yandex.com", []),
        ("account.mail.ru", []), ("auth.mail.ru", []), ("oauth.mail.ru", []), ("o2.mail.ru", []), ("connect.mail.ru", []),
        ("oauth.telegram.org", []),
    };

    private static string[] FacebookLogin => ["/login", "/login.php", "/dialog", "/checkpoint", "/privacy/consent", "/two_step_verification", "/two_factor"];
    private static string[] XLogin => ["/login", "/oauth", "/i/oauth2", "/i/flow/login"];

    /// <summary>One company with several sites: a login that begins on one of them goes on at another.</summary>
    private static readonly string[][] Companies =
    {
        ["battle.net", "blizzard.com"],
        ["riotgames.com", "leagueoflegends.com", "playvalorant.com"],
        ["epicgames.com", "fortnite.com", "unrealengine.com"],
        ["ea.com", "origin.com"],
        ["ubisoft.com", "ubi.com"],
        ["steampowered.com", "steamcommunity.com"],
        ["live.com", "microsoft.com", "microsoftonline.com", "xbox.com", "xboxlive.com", "minecraft.net", "mojang.com"],
        ["playstation.com", "sony.com", "sonyentertainmentnetwork.com"],
        ["gaijin.net", "warthunder.com"],
        ["discord.com", "discord.gg"],
        ["my.games", "vkplay.ru"],
    };

    /// <summary>
    /// Search engines and portals. No program needs them, but Windows opens one for F1 and "Get help", and from there everything
    /// can be found. The names without their ending, because they have one for every country. Their logins (above) still work.
    /// </summary>
    private static readonly HashSet<string> NeverOpened = new(StringComparer.OrdinalIgnoreCase)
    {
        "google", "bing", "yandex", "ya", "duckduckgo", "yahoo", "baidu", "msn", "ecosia", "startpage", "mail", "rambler", "dzen",
    };

    /// <summary>May a page that a program opens be shown? Then this is what belongs to it.</summary>
    public static bool CanOpen(string? address) => WebVisit.To(address) is not null;

    /// <summary>
    /// The page in the command line of a browser that was just started ("msedge.exe --single-argument https://..."), or null when
    /// there is none or the window may not show it.
    /// </summary>
    public static string? PageIn(string? commandLine)
    {
        // The helper processes of a browser have addresses in their command line too, but nobody asked for those.
        if (commandLine is null || commandLine.Contains("--type=", StringComparison.OrdinalIgnoreCase))
            return null;

        var match = WebAddress().Match(commandLine);
        return match.Success ? WebVisit.To(match.Value)?.Page : null;
    }

    /// <summary>
    /// A desktop shortcut to this page stands on the game screen like a game. Only FACEIT: installers love to leave links to their own
    /// websites on the desktop.
    /// </summary>
    public static bool IsLikeAGame(string? address) =>
        IsWebAddress(address, out var uri) && uri.Scheme == Uri.UriSchemeHttps && SiteOf(uri.IdnHost) == "faceit.com" && CanOpen(address);

    /// <summary>
    /// A link that belongs to a program: how a login gets back to the launcher that asked for it ("com.epicgames.launcher://..."). The
    /// window also looks which program that is, so this only leaves out what is never one.
    /// </summary>
    public static bool IsProgramLink(string? address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || NotAProgram.Contains(uri.Scheme)
            || uri.Scheme.StartsWith("ms-", StringComparison.Ordinal) || uri.Scheme.StartsWith("microsoft", StringComparison.Ordinal))
            return false;

        // Starting a game or joining a server. Not steam://openurl and the like: those open any web page in Steam.
        return uri.Scheme != "steam" || uri.Host is "connect" or "run" or "rungameid" or "joinlobby";
    }

    private static readonly HashSet<string> NotAProgram = new()
    {
        "http", "https", "ws", "wss", "ftp", "file", "about", "data", "blob", "javascript", "vbscript", "view-source", "res", "mk", "jar",
        "edge", "chrome", "search", "search-ms", "shell", "mailto", "news", "nntp", "telnet", "ldap", "ssh",
    };

    public static bool IsEmptyPage(string? address) => string.IsNullOrEmpty(address) || address == "about:blank";

    /// <summary>A page that a program on this PC serves; a login often ends on one ("http://127.0.0.1:51234/callback").</summary>
    public static bool IsOnThisPc(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.IsLoopback && uri.UserInfo.Length == 0;

    /// <summary>For the log: who was refused, without the rest of the address, which can hold a login.</summary>
    public static string PlaceOf(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) ? uri.Host.Length > 0 ? $"{uri.Scheme}://{uri.Host}" : uri.Scheme + ":" : "?";

    // ---- for WebVisit ----

    /// <summary>
    /// An ordinary page on the internet. Not a number as address and not a name without a dot: that is the router or another PC of the club.
    /// </summary>
    internal static bool IsWebAddress(string? address, out Uri uri)
    {
        uri = null!;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var found) || found.Scheme is not ("http" or "https") || !found.IsDefaultPort
            || found.UserInfo.Length > 0 || found.HostNameType != UriHostNameType.Dns)
            return false;

        var host = found.IdnHost.TrimEnd('.');
        if (!host.Contains('.') || HomeNetwork.Any(end => host.EndsWith(end, StringComparison.OrdinalIgnoreCase)))
            return false;

        uri = found;
        return true;
    }

    private static readonly string[] HomeNetwork = [".local", ".lan", ".home", ".internal", ".localhost", ".localdomain", ".arpa"];

    internal static bool IsLogin(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttps)
            return false;

        var host = uri.IdnHost;
        if (GoogleLogin().IsMatch(host))
            return true;

        var path = FacebookVersion().Replace(uri.AbsolutePath, "/");
        return Logins.Any(login => host.Equals(login.Host, StringComparison.OrdinalIgnoreCase)
            && (login.Paths.Length == 0 || login.Paths.Any(start => IsUnder(path, start))));
    }

    internal static bool IsNeverOpened(string site) => NeverOpened.Contains(site.Split('.')[0]);

    /// <summary>"accounts.faceit.com" belongs to "faceit.com", "www.game.co.uk" to "game.co.uk".</summary>
    internal static string SiteOf(string host)
    {
        var parts = host.TrimEnd('.').ToLowerInvariant().Split('.');
        var length = parts.Length > 2 && parts[^1].Length == 2 && parts[^2] is "co" or "com" or "net" or "org" or "gov" or "edu" or "ac" ? 3 : 2;
        return string.Join('.', parts.TakeLast(length));
    }

    internal static IEnumerable<string> SameCompany(string site) => Companies.FirstOrDefault(company => company.Contains(site)) ?? [site];

    private static bool IsUnder(string path, string start) =>
        path.StartsWith(start, StringComparison.OrdinalIgnoreCase) && (path.Length == start.Length || path[start.Length] == '/');

    // An argument of its own, or Chrome's "--app=": other options with an address are for the browser itself.
    [GeneratedRegex("""(?<=^|[\s"]|--app=)https?://[^\s"]+""", RegexOptions.IgnoreCase)]
    private static partial Regex WebAddress();

    [GeneratedRegex(@"^accounts\.google\.(com|[a-z]{2}|com?\.[a-z]{2})$", RegexOptions.IgnoreCase)]
    private static partial Regex GoogleLogin();

    [GeneratedRegex(@"^/v\d+\.\d+/")]
    private static partial Regex FacebookVersion();
}
