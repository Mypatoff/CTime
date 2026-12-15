using ClubControl.Shared;
using ClubControl.Shared.Dto;

namespace ClubControl.Tests;

public class ProcessListViewTests
{
    private static ProcessInfo App(string name, long mb) => new() { Name = name, HasWindow = true, MemoryBytes = mb * 1024 * 1024 };
    private static ProcessInfo Background(string name, long mb) => new() { Name = name, HasWindow = false, MemoryBytes = mb * 1024 * 1024 };

    [Fact]
    public void By_default_only_apps_are_listed_biggest_first()
    {
        var list = ProcessListView.ForDisplay(new[] { App("chrome", 300), Background("svchost", 900), App("cs2", 4000), App("steam", 300) }, includeBackground: false);

        Assert.Equal(new[] { "cs2", "chrome", "steam" }, list.Select(p => p.Name)); // same size: by name
    }

    [Fact]
    public void With_background_processes_the_apps_still_come_first()
    {
        var list = ProcessListView.ForDisplay(new[] { Background("svchost", 900), App("notepad", 10) }, includeBackground: true);

        Assert.Equal(new[] { "notepad", "svchost" }, list.Select(p => p.Name));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]                 // a few bytes still show as 1 MB, never 0 for a running process
    [InlineData(1024 * 1024, 1)]
    [InlineData(1024 * 1024 + 1, 2)]
    public void Memory_is_shown_in_whole_megabytes_rounded_up(long bytes, long megabytes)
    {
        Assert.Equal(megabytes, ProcessListView.MemoryMegabytes(bytes));
    }

    [Theory]
    [InlineData("svchost")]
    [InlineData("SVCHOST.exe")]
    [InlineData("explorer")]
    [InlineData("ClubControl.Client")]
    [InlineData("csrss")]
    [InlineData("")]
    [InlineData(null)]
    public void Windows_critical_processes_and_ClubControl_itself_cannot_be_ended(string? name)
    {
        Assert.True(ProcessNameList.IsProtected(name));
    }

    [Theory]
    [InlineData("cs2")]
    [InlineData("steam.exe")]
    [InlineData("Microsoft.Photos")] // a dot inside the name is not an extension
    [InlineData("chrome")]
    public void Games_and_ordinary_apps_can_be_ended(string name)
    {
        Assert.False(ProcessNameList.IsProtected(name));
    }
}
