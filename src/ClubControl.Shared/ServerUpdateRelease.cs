using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ClubControl.Shared;

public record ReleaseAsset(string Name, string DownloadUrl, long Size);

/// <summary>
/// The newest release: its version number (null if its tag is not one), the commit it was built from ("" if
/// it does not say), when it came out, and its files.
/// </summary>
public record ReleaseInfo(Version? Version, string CommitSha, DateTime PublishedUtc, IReadOnlyList<ReleaseAsset> Assets)
{
    public ReleaseAsset? Asset(string name) => Assets.FirstOrDefault(a => a.Name == name);

    /// <summary>Whether everything "Update server" downloads is there (files are still uploading just after a release).</summary>
    public bool IsComplete =>
        Asset(ServerUpdateRelease.ServerZip) is not null
        && Asset(ServerUpdateRelease.ClientZip) is not null
        && Asset(ServerUpdateRelease.ChecksumFile) is not null;
}

/// <summary>
/// The pure parts of "Update server": reading GitHub's description of the newest versioned release,
/// deciding whether it is newer than what is installed, and checking a download against the
/// published checksums. Kept in Shared (no network, no Windows) so the cross-platform tests cover it.
/// </summary>
public static class ServerUpdateRelease
{
    // GitHub's "releases/latest" is the newest release made from a vX.Y.Z tag. The rolling release that is
    // tagged "latest" (every push to main) is marked as a pre-release, so it is never the answer here.
    public const string ApiUrl = "https://api.github.com/repos/Mypatoff/CTime/releases/latest";
    public const string PageUrl = "https://github.com/Mypatoff/CTime/releases/latest";

    public const string ServerZip = "ClubControl-Server-win-x64.zip";
    public const string ClientZip = "ClubControl-Client-win-x64.zip";

    /// <summary>"hash  file name" lines (sha256sum format) for the files above, made by the Build workflow.</summary>
    public const string ChecksumFile = "SHA256SUMS.txt";

    /// <summary>
    /// A freshly started server writes this file once it is up (database upgraded, sessions restored).
    /// The update script waits for it to tell a healthy new build from one that starts and then dies.
    /// </summary>
    public static readonly string HealthMarkerPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ClubControl", "server-healthy.flag");

    /// <summary>
    /// Reads GitHub's JSON for one release. The tag, like "v0.2.2", is its version; the Build workflow writes
    /// "Built from commit ..." into its text.
    /// </summary>
    public static ReleaseInfo Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var tag = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() ?? "" : "";
        var version = tag.StartsWith('v') ? ParseVersion(tag[1..]) : null;

        var body = root.TryGetProperty("body", out var bodyElement) ? bodyElement.GetString() ?? "" : "";
        var sha = Regex.Match(body, "Built from commit ([0-9a-f]{40})\\b").Groups[1].Value;

        var published = root.TryGetProperty("published_at", out var publishedElement) && publishedElement.TryGetDateTime(out var date)
            ? date.ToUniversalTime()
            : DateTime.MinValue;

        var assets = new List<ReleaseAsset>();
        if (root.TryGetProperty("assets", out var assetsElement))
        {
            foreach (var asset in assetsElement.EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString();
                var url = asset.GetProperty("browser_download_url").GetString();
                if (name is not null && url is not null)
                {
                    assets.Add(new ReleaseAsset(name, url, asset.TryGetProperty("size", out var size) ? size.GetInt64() : 0));
                }
            }
        }

        return new ReleaseInfo(version, sha, published, assets);
    }

    /// <summary>The number in "0.2.1" or "0.2.1+f4545fa..." (as the assembly reports it); null if there is none.</summary>
    public static Version? ParseVersion(string text) =>
        Version.TryParse(text.Split('+', '-')[0], out var version) ? version : null;

    /// <summary>Whether the release has a higher version number than the installed build.</summary>
    public static bool IsNewer(string installedVersion, Version? latest) =>
        latest is not null && ParseVersion(installedVersion) is { } installed && latest > installed;

    /// <summary>
    /// Whether the release may be installed over this build: it is newer, or it is exactly the same build ("Update
    /// anyway", a repair). Never anything else: a build of main that is not released yet has the number of the last
    /// release but newer code, and maybe a newer database that the released server does not fit.
    /// </summary>
    public static bool CanInstall(string installedVersion, ReleaseInfo release) =>
        IsNewer(installedVersion, release.Version) || IsSameBuild(installedVersion, release);

    private static bool IsSameBuild(string installedVersion, ReleaseInfo release)
    {
        var plus = installedVersion.IndexOf('+');
        return plus >= 0
               && release.CommitSha != ""
               && release.Version is not null
               && release.Version == ParseVersion(installedVersion)
               && string.Equals(installedVersion[(plus + 1)..], release.CommitSha, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>File name -> lower-case SHA-256 from a "hash  name" (or "hash *name") listing.</summary>
    public static Dictionary<string, string> ParseChecksums(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            var space = line.IndexOf(' ');
            if (space != 64)
                continue;

            var name = line[(space + 1)..].TrimStart(' ', '*');
            if (name != "")
                result[name] = line[..64].ToLowerInvariant();
        }

        return result;
    }

    public static async Task<string> Sha256OfFileAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream)).ToLowerInvariant();
    }

    /// <summary>
    /// Whether a zip holds the given exe at its top level (or inside a single wrapper folder), the same
    /// rule <see cref="ClientUpdateScript.FindBuildFolder"/> applies to an extracted zip. Lets the client
    /// update file be checked without extracting 65 MB.
    /// </summary>
    public static bool ZipContainsExe(string zipPath, string exeName)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var topLevel = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).Where(n => n != "").ToList();

        if (topLevel.Contains(exeName))
            return true;

        var wrappers = topLevel.Select(n => n.Split('/')[0]).Distinct().ToList();
        return wrappers.Count == 1 && topLevel.Contains(wrappers[0] + "/" + exeName);
    }
}
