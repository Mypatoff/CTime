using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using ClubControl.Server.Data;
using ClubControl.Shared;
using ClubControl.Shared.Games;

namespace ClubControl.Server.Services.Games;

public interface IGameHelperFiles
{
    /// <summary>Makes sure the server has all installers. <paramref name="progress"/> gets a number from 0 to 1.</summary>
    Task<List<GameHelperFile>> GetAsync(Action<double> progress, CancellationToken stop);
}

/// <summary>
/// The Visual C++ and DirectX installers. The server downloads them once from Microsoft (about 200 MB) and the PCs get them
/// from here, so the club's internet is not used once per PC.
/// </summary>
public sealed class GameHelperFiles : IGameHelperFiles
{
    private static string Folder => Path.Combine(DbPaths.DataDirectory, "GameHelpers");

    /// <summary>The file a PC asks for, or null. Only names from the list are looked up, so a PC cannot ask for anything else.</summary>
    public static string? PathOf(string name)
    {
        var known = GameHelpers.All.FirstOrDefault(helper => helper.FileName.Equals(name, StringComparison.OrdinalIgnoreCase));
        var path = known is null ? null : Path.Combine(Folder, known.FileName);
        return File.Exists(path) ? path : null;
    }

    public async Task<List<GameHelperFile>> GetAsync(Action<double> progress, CancellationToken stop)
    {
        Directory.CreateDirectory(Folder);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };

        var files = new List<GameHelperFile>();
        foreach (var helper in GameHelpers.All)
        {
            progress((double)files.Count / GameHelpers.All.Count);
            var path = Path.Combine(Folder, helper.FileName);
            var sha256 = File.Exists(path) ? await CheckAsync(helper, path, stop) : null;
            if (sha256 is null)
            {
                await DownloadAsync(http, helper, path + ".part", stop);
                sha256 = await CheckAsync(helper, path + ".part", stop)
                    ?? throw new InvalidDataException($"{helper.Name}: the downloaded file is not a genuine Microsoft file.");
                File.Move(path + ".part", path, overwrite: true);
            }

            files.Add(new GameHelperFile(helper.Id, helper.FileName, sha256));
        }

        return files;
    }

    private static async Task DownloadAsync(HttpClient http, GameHelper helper, string to, CancellationToken stop)
    {
        try
        {
            await using var from = await http.GetStreamAsync(helper.Url, stop);
            await using var target = new FileStream(to, FileMode.Create);
            await from.CopyToAsync(target, stop);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is TaskCanceledException && !stop.IsCancellationRequested))
        {
            throw new IOException($"{helper.Name}: {ex.Message}", ex);
        }
    }

    /// <summary>The file's checksum when it is the one we know, or another one that Microsoft signed (they sign old files anew now and then).</summary>
    private static async Task<string?> CheckAsync(GameHelper helper, string path, CancellationToken stop)
    {
        string sha256;
        await using (var file = File.OpenRead(path))
            sha256 = Convert.ToHexString(await SHA256.HashDataAsync(file, stop));

        return sha256.Equals(helper.Sha256, StringComparison.OrdinalIgnoreCase) || await IsSignedByMicrosoftAsync(path, stop) ? sha256 : null;
    }

    private static async Task<bool> IsSignedByMicrosoftAsync(string path, CancellationToken stop)
    {
        var script = $"$s = Get-AuthenticodeSignature -LiteralPath '{path.Replace("'", "''")}'; " +
                     "if ($s.Status -eq 'Valid' -and $s.SignerCertificate.Subject -like '*O=Microsoft Corporation*') { exit 0 } else { exit 1 }";
        try
        {
            using var process = Process.Start(new ProcessStartInfo("powershell.exe",
                $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {ClientTaskRepair.ToEncodedCommand(script)}")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (process is null)
                return false;

            await process.WaitForExitAsync(stop);
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            ServerLog.Error("GameHelperFiles.IsSignedByMicrosoft", ex);
            return false;
        }
    }
}
