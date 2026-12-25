using EveryPlayer.Interop;
using Xunit;

namespace EveryPlayer.Tests;

public class TaskbarTests
{
    private static Native.RECT Strip(int left, int right) => new(left, 1368, right, 1440);

    [Fact]
    public void Bar_steps_left_of_a_strip_that_leaves_a_space_before_the_notification_area()
    {
        // Measured on a real taskbar: notification area at 2197, a 450 px strip that ends at 2047.
        Assert.Equal(1597 - 6 - 450, TaskbarLocator.StepAside(1741, 450, 6, 0, [Strip(1597, 2047)]));
    }

    [Fact]
    public void Bar_stays_when_nothing_is_in_the_way()
    {
        Assert.Equal(1741, TaskbarLocator.StepAside(1741, 450, 6, 0, []));
        Assert.Equal(1741, TaskbarLocator.StepAside(1741, 450, 6, 0, [Strip(1000, 1741), Strip(2191, 2197)]));
    }

    [Fact]
    public void Bar_steps_over_several_strips_in_any_order()
    {
        Assert.Equal(1100 - 6 - 450, TaskbarLocator.StepAside(1741, 450, 6, 0, [Strip(1100, 1200), Strip(1597, 2047)]));
    }

    [Fact]
    public void Bar_keeps_its_place_when_there_is_no_room_on_the_left()
    {
        Assert.Equal(400, TaskbarLocator.StepAside(400, 450, 6, 0, [Strip(300, 600)]));
    }
}
