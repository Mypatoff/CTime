using System.Diagnostics;
using ClubControl.Shared;

namespace ClubControl.Server.Tests;

/// <summary>Runs real scripts the way the game screen does. It is tested here, because these tests run on Windows.</summary>
public sealed class ScriptFileTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ctime-script").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("CS16", "start.bat", "")]
    [InlineData("Counter Strike 1.6", "start game.bat", "-game cstrike")]
    [InlineData("Games (x86) & more", "play (new).cmd", "-game cstrike \"+map de dust\"")]
    public void A_script_runs_with_its_arguments_in_its_folder_and_without_a_window(string folder, string name, string arguments)
    {
        var game = Directory.CreateDirectory(Path.Combine(_root, folder)).FullName;
        var script = Path.Combine(game, name);
        File.WriteAllText(script, "@echo off\r\n>result.txt echo [%*]\r\n");

        var start = ScriptFile.StartInfo(script, arguments, game);
        Assert.True(start.CreateNoWindow);
        using var process = Process.Start(start)!;

        Assert.True(process.WaitForExit(20_000));
        Assert.Equal($"[{arguments}]", File.ReadAllText(Path.Combine(game, "result.txt")).Replace(" ]", "]").Trim());
    }
}
