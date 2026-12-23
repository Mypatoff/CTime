namespace ClubControl.Shared;

/// <summary>
/// One page that a program opened, and what the web window may show from there on: the site of that page (and other sites of the same
/// company) and the usual logins. A link to any other site is refused, so the window never becomes a browser.
/// Pure logic, unit-tested.
/// </summary>
public sealed class WebVisit
{
    private const int MostStops = 5;

    private readonly HashSet<string> _sites = new();
    private ulong? _first;
    private bool _playerWentOn;
    private int _stops;

    /// <summary>The page to begin with.</summary>
    public string Page { get; }

    /// <summary>What the player is told belongs to it: "faceit.com".</summary>
    public string Name { get; private set; }

    private WebVisit(Uri page)
    {
        Page = page.AbsoluteUri;
        Name = page.Host;
    }

    /// <summary>Null when a program may not open this page.</summary>
    public static WebVisit? To(string? address)
    {
        // Some programs start with a page of their own on this PC, which then goes on to the login.
        if (WebWindowRules.IsOnThisPc(address))
            return new WebVisit(new Uri(address!));

        if (!WebWindowRules.IsWebAddress(address, out var uri))
            return null;

        var visit = new WebVisit(uri.Scheme == Uri.UriSchemeHttp ? new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri : uri);
        return visit.TryAdd(visit.Page) ? visit : null;
    }

    /// <summary>
    /// May the window go to this address? To be asked for every page change of the first window, because it also follows where the
    /// program's page leads by itself: programs open short links and pages that only pass on to the login.
    /// </summary>
    /// <param name="navigation">WebView2's number: a page that is passed on keeps it.</param>
    /// <param name="byPlayer">After a click. WebView2 says so for pages the window opens itself too.</param>
    public bool Allows(string? address, ulong navigation, bool byPlayer)
    {
        _first ??= navigation;
        if (byPlayer && navigation != _first)
            _playerWentOn = true; // from now on nothing is added any more

        return MayGoTo(address) || (!_playerWentOn && _stops++ < MostStops && TryAdd(address));
    }

    /// <summary>
    /// The site itself, the logins, and the ways a login goes back to the program that asked for it: an empty page in between, a page
    /// of a program on this PC, or a link that belongs to a program.
    /// </summary>
    public bool MayGoTo(string? address)
    {
        if (WebWindowRules.IsEmptyPage(address) || WebWindowRules.IsOnThisPc(address) || WebWindowRules.IsProgramLink(address))
            return true;

        return WebWindowRules.IsWebAddress(address, out var uri) && (WebWindowRules.IsLogin(uri) || _sites.Contains(WebWindowRules.SiteOf(uri.IdnHost)));
    }

    private bool TryAdd(string? address)
    {
        if (!WebWindowRules.IsWebAddress(address, out var uri))
            return false;

        var site = WebWindowRules.SiteOf(uri.IdnHost);
        if (WebWindowRules.IsNeverOpened(site))
            return WebWindowRules.IsLogin(uri); // only the login, not the rest of Google

        _sites.UnionWith(WebWindowRules.SameCompany(site));
        Name = site;
        return true;
    }
}
