using System.Text.RegularExpressions;

namespace ClubControl.Shared;

/// <summary>
/// What the web window of the game screen may open (SPEC 7d): FACEIT and the logins FACEIT offers, nothing else. Pure logic,
/// unit-tested. The client uses it to recognise a browser that was started for FACEIT, the window itself for every page.
/// </summary>
public static partial class WebWindowRules
{
    /// <summary>A site with its subdomains when the name starts with a dot. With paths, only these parts of it.</summary>
    private static readonly (string Host, string[] Paths)[] Sites =
    {
        (".faceit.com", []),
        // "Sign in through Steam". Not the rest of Steam: profiles are full of links to other places.
        ("steamcommunity.com", ["/openid", "/login"]),
        ("store.steampowered.com", ["/login"]),
        ("login.steampowered.com", []),
        // "Continue with Google": the login goes through some of these on its way.
        ("accounts.google.com", []),
        ("accounts.google.co.uz", []),
        ("accounts.google.ru", []),
        ("accounts.youtube.com", ["/accounts"]),
        ("appleid.apple.com", []),
    };

    /// <summary>A web page the window may show, and for which a browser that was started is replaced by the window.</summary>
    public static bool IsPage(string? address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length > 0)
            return false;

        return Sites.Any(site => IsHost(uri.IdnHost, site.Host) && (site.Paths.Length == 0 || site.Paths.Any(path => IsUnder(uri.AbsolutePath, path))));
    }

    /// <summary>
    /// Also the ways a login goes back to the program that asked for it: an empty page in between, a page of a program on this PC,
    /// or a link that belongs to a program.
    /// </summary>
    public static bool MayGoTo(string? address) =>
        IsPage(address) || IsEmptyPage(address) || IsProgramLink(address)
        || (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);

    public static bool IsEmptyPage(string? address) => string.IsNullOrEmpty(address) || address == "about:blank";

    /// <summary>Links that start a program: FACEIT's own, and Steam's for starting a game or joining a server.</summary>
    public static bool IsProgramLink(string? address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri))
            return false;

        // Not steam://openurl and the like: those open any web page in Steam.
        return uri.Scheme.StartsWith("faceit", StringComparison.Ordinal)
            || (uri.Scheme == "steam" && uri.Host is "connect" or "run" or "rungameid" or "joinlobby");
    }

    /// <summary>
    /// The page in the command line of a browser that was just started ("msedge.exe --single-argument https://..."), or null when
    /// there is none or the window may not show it.
    /// </summary>
    public static string? PageIn(string? commandLine)
    {
        var match = WebAddress().Match(commandLine ?? "");
        return match.Success && IsPage(match.Value) ? new Uri(match.Value).AbsoluteUri : null;
    }

    /// <summary>For the log: who was refused, without the rest of the address, which can hold a login.</summary>
    public static string PlaceOf(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) ? uri.Host.Length > 0 ? $"{uri.Scheme}://{uri.Host}" : uri.Scheme + ":" : "?";

    private static bool IsHost(string host, string site) => site[0] == '.'
        ? host.Equals(site[1..], StringComparison.OrdinalIgnoreCase) || host.EndsWith(site, StringComparison.OrdinalIgnoreCase)
        : host.Equals(site, StringComparison.OrdinalIgnoreCase);

    private static bool IsUnder(string path, string start) =>
        path.StartsWith(start, StringComparison.OrdinalIgnoreCase) && (path.Length == start.Length || path[start.Length] == '/');

    [GeneratedRegex("""(?<=^|[\s"=])https?://[^\s"]+""", RegexOptions.IgnoreCase)]
    private static partial Regex WebAddress();
}
