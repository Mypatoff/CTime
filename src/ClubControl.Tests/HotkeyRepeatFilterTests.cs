using ClubControl.Shared;

namespace ClubControl.Tests;

public class HotkeyRepeatFilterTests
{
    [Fact]
    public void The_first_press_counts()
    {
        Assert.True(new HotkeyRepeatFilter().IsNewPress(0));
        Assert.True(new HotkeyRepeatFilter().IsNewPress(5_000_000));
    }

    [Fact]
    public void A_key_that_is_held_down_is_one_press_however_long_it_is_held()
    {
        var filter = new HotkeyRepeatFilter();
        Assert.True(filter.IsNewPress(10_000));

        // Windows' slowest setting: the first repeat after 1 second, then about 30 a second. Held for 10 seconds.
        for (var time = 11_000; time <= 20_000; time += 33)
            Assert.False(filter.IsNewPress(time));
    }

    [Fact]
    public void Pressing_again_later_is_a_new_press()
    {
        var filter = new HotkeyRepeatFilter();
        filter.IsNewPress(10_000);

        Assert.True(filter.IsNewPress(10_000 + HotkeyRepeatFilter.SamePressMilliseconds));
    }
}
