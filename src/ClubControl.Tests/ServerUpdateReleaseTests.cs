using System.IO.Compression;
using ClubControl.Shared;
using Xunit;

namespace ClubControl.Tests;

public class ServerUpdateReleaseTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ClubControl.ServerUpdateTests." + Guid.NewGuid().ToString("N"));

    public ServerUpdateReleaseTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private const string Sha = "b329e6f439423ed62ff7ac77725c7cbb54515f77";

    private static readonly string ReleaseJson = $$"""
        {
          "tag_name": "v0.2.2",
          "published_at": "2026-10-28T09:15:00Z",
          "body": "Built from commit {{Sha}}\n\n**Full Changelog**: https://example.test/v0.2.1...v0.2.2",
          "assets": [
            { "name": "ClubControl-Server-win-x64.zip", "browser_download_url": "https://example.test/server.zip", "size": 81543882 },
            { "name": "ClubControl-Client-win-x64.zip", "browser_download_url": "https://example.test/client.zip", "size": 67371020 },
            { "name": "SHA256SUMS.txt", "browser_download_url": "https://example.test/sums.txt", "size": 300 }
          ]
        }
        """;

    // ---- Parse ----

    [Fact]
    public void Parse_ReadsTheVersionTheDateAndTheAssets()
    {
        var release = ServerUpdateRelease.Parse(ReleaseJson);

        Assert.Equal(new Version(0, 2, 2), release.Version);
        Assert.Equal(Sha, release.CommitSha);
        Assert.Equal(new DateTime(2026, 10, 28, 9, 15, 0, DateTimeKind.Utc), release.PublishedUtc);
        Assert.Equal(3, release.Assets.Count);
        Assert.Equal("https://example.test/client.zip", release.Asset(ServerUpdateRelease.ClientZip)!.DownloadUrl);
        Assert.Equal(81543882, release.Asset(ServerUpdateRelease.ServerZip)!.Size);
        Assert.Null(release.Asset("missing.zip"));
        Assert.True(release.IsComplete);
    }

    [Theory]
    [InlineData("""{ "tag_name": "latest", "assets": [] }""")]
    [InlineData("""{ "assets": [] }""")]
    public void Parse_AReleaseWithoutAVersionTagHasNoVersionAndIsNotComplete(string json)
    {
        var release = ServerUpdateRelease.Parse(json);

        Assert.Null(release.Version);
        Assert.Equal("", release.CommitSha);
        Assert.False(release.IsComplete);
    }

    // ---- IsNewer / CanInstall ----

    [Theory]
    [InlineData("0.2.1+" + Sha, "0.2.2", true)]
    [InlineData("0.2.9", "0.2.10", true)] // numbers, not text
    [InlineData("0.2.2+" + Sha, "0.2.2", false)]
    [InlineData("0.2.3", "0.2.2", false)]
    [InlineData("", "0.2.2", false)] // an unknown installed version is not nagged about
    public void IsNewer_ComparesVersionNumbers(string installed, string latest, bool newer)
    {
        Assert.Equal(newer, ServerUpdateRelease.IsNewer(installed, Version.Parse(latest)));
    }

    [Theory]
    [InlineData("0.2.1+1111111111111111111111111111111111111111", true)]  // an older version
    [InlineData("0.2.2+" + Sha, true)]                                     // the same build: a repair
    [InlineData("0.2.2+1111111111111111111111111111111111111111", false)] // same number, not released yet
    [InlineData("0.2.2", false)]                                           // same number, commit unknown
    [InlineData("0.2.3+" + Sha, false)]                                    // a higher version
    public void CanInstall_OnlyANewerReleaseOrTheSameBuild(string installed, bool expected)
    {
        Assert.Equal(expected, ServerUpdateRelease.CanInstall(installed, ServerUpdateRelease.Parse(ReleaseJson)));
    }

    [Fact]
    public void CanInstall_AReleaseThatDoesNotSayItsCommit_IsOnlyInstalledWhenNewer()
    {
        var release = ServerUpdateRelease.Parse(ReleaseJson) with { CommitSha = "" };

        Assert.True(ServerUpdateRelease.CanInstall("0.2.1+" + Sha, release));
        Assert.False(ServerUpdateRelease.CanInstall("0.2.2+" + Sha, release));
    }

    [Fact]
    public void WithoutAReleaseVersion_NothingIsNewerOrInstallable()
    {
        var release = ServerUpdateRelease.Parse(ReleaseJson) with { Version = null };

        Assert.False(ServerUpdateRelease.IsNewer("0.2.1", null));
        Assert.False(ServerUpdateRelease.CanInstall("0.2.1+" + Sha, release));
    }

    // ---- checksums ----

    [Fact]
    public void ParseChecksums_ReadsTheSha256sumFormat()
    {
        var hashA = new string('a', 64);
        var hashB = new string('B', 64);
        var text = $"{hashA}  ClubControl-Server-win-x64.zip\r\n{hashB} *ClubControl-Client-win-x64.zip\r\n\r\nnot a line\r\n";

        var sums = ServerUpdateRelease.ParseChecksums(text);

        Assert.Equal(2, sums.Count);
        Assert.Equal(hashA, sums["ClubControl-Server-win-x64.zip"]);
        Assert.Equal(new string('b', 64), sums["ClubControl-Client-win-x64.zip"]); // lower-cased
    }

    [Fact]
    public async Task Sha256OfFile_MatchesTheKnownHashOfTheContent()
    {
        var path = Path.Combine(_root, "abc.txt");
        await File.WriteAllTextAsync(path, "abc");

        // SHA-256 of the three bytes "abc".
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", await ServerUpdateRelease.Sha256OfFileAsync(path));
    }

    // ---- zip check ----

    private string MakeZip(string name, params string[] entries)
    {
        var path = Path.Combine(_root, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var entry in entries)
            zip.CreateEntry(entry).Open().Dispose();
        return path;
    }

    [Fact]
    public void ZipContainsExe_AtTheTopLevel_IsAccepted()
    {
        Assert.True(ServerUpdateRelease.ZipContainsExe(MakeZip("a.zip", "App.exe", "App.dll"), "App.exe"));
    }

    [Fact]
    public void ZipContainsExe_InsideOneWrapperFolder_IsAccepted()
    {
        Assert.True(ServerUpdateRelease.ZipContainsExe(MakeZip("b.zip", "publish/App.exe", "publish/App.dll"), "App.exe"));
    }

    [Fact]
    public void ZipContainsExe_WithoutTheExeOrTooDeep_IsRejected()
    {
        Assert.False(ServerUpdateRelease.ZipContainsExe(MakeZip("c.zip", "readme.txt"), "App.exe"));
        Assert.False(ServerUpdateRelease.ZipContainsExe(MakeZip("d.zip", "one/two/App.exe"), "App.exe"));
        Assert.False(ServerUpdateRelease.ZipContainsExe(MakeZip("e.zip", "x/App.exe", "y/other.txt"), "App.exe"));
    }
}
