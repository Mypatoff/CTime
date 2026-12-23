using System.Diagnostics;
using ClubControl.Client.Native;
using ClubControl.Shared;

namespace ClubControl.Server.Tests;

/// <summary>A part of the client that only Windows can answer. It is tested here, because these tests run on Windows.</summary>
public class ProcessCommandLineTests
{
    [Fact]
    public void The_client_sees_which_page_a_browser_was_started_for()
    {
        const string page = "https://accounts.faceit.com/login?a=1&b=%D0%B0";

        // Not a browser, but a program that is on every PC: it ignores what comes after "rem" and then waits for its input.
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/k rem --single-argument {page}")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
        })!;
        try
        {
            var commandLine = ProcessCommandLine.Of(process.Id);

            Assert.EndsWith("--single-argument " + page, commandLine);
            Assert.Equal(page, WebWindowRules.PageIn(commandLine));
        }
        finally
        {
            if (!process.HasExited)
                process.Kill();
        }
    }

    [Fact]
    public void A_program_that_is_not_there_has_none() => Assert.Null(ProcessCommandLine.Of(int.MaxValue - 3));
}
