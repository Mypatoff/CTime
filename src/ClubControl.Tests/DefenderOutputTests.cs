using ClubControl.Shared.Games;

namespace ClubControl.Tests;

public class DefenderOutputTests
{
    [Fact]
    public void A_clean_folder_was_checked_and_has_no_threats()
    {
        var result = DefenderOutput.Read("Scan starting...\r\nScan finished.\r\nScanning C:\\Games\\Dota found no threats.\r\n");

        Assert.True(result.Checked);
        Assert.Empty(result.Threats);
    }

    [Fact]
    public void Every_threat_is_named_once()
    {
        var result = DefenderOutput.Read("""
            Scan starting...
            Scan finished.
            Scanning C:\Games\GTA found 3 threats.

            <===========================LIST OF DETECTED THREATS==========================>
            ----------------------------- Threat information ------------------------------
            Threat                  : HackTool:Win32/Keygen
            Resources               : 1 total
                file                : C:\Games\GTA\keygen.exe
            -------------------------------------------------------------------------------
            Threat                  : HackTool:Win32/Keygen
            Threat                  : Trojan:Win32/Wacatac.B!ml
            """);

        Assert.True(result.Checked);
        Assert.Equal(new[] { "HackTool:Win32/Keygen", "Trojan:Win32/Wacatac.B!ml" }, result.Threats);
    }

    [Theory]
    [InlineData("")]
    [InlineData("CmdTool: Failed with hr = 0x800106ba. Check C:\\Temp\\MpCmdRun.log for more information")]
    public void Anything_else_counts_as_not_checked(string output)
    {
        var result = DefenderOutput.Read(output);

        Assert.False(result.Checked);
        Assert.Empty(result.Threats);
    }
}
