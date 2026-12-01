using System.Drawing;
using OddSnap.Helpers;
using Xunit;

namespace OddSnap.Tests;

public class HeldRegionLayoutTests
{
    [Theory]
    [InlineData(0, 0, 1920, 1080)]
    [InlineData(0, 0, 1366, 768)]
    [InlineData(1920, 0, 1280, 720)]
    [InlineData(0, 1080, 1024, 600)]
    public void FullScreenSelection_PanelsStayVisibleAndDoNotOverlap(int x, int y, int width, int height)
    {
        var monitor = new Rectangle(x, y, width, height);
        var layout = HeldRegionLayout.Calculate(monitor, monitor, 11, 7, 72, 120, 56);
        Assert.Equal(11, layout.Tools.Length);
        Assert.Equal(7, layout.Actions.Length);
        foreach (var button in layout.Tools.Concat(layout.Actions))
            Assert.True(monitor.Contains(button));
        foreach (var tool in layout.Tools)
            foreach (var action in layout.Actions)
                Assert.False(tool.IntersectsWith(action));
    }

    [Fact]
    public void RegionInMiddle_PanelsFollowRegion()
    {
        var monitor = new Rectangle(0, 0, 1920, 1080);
        var region = new Rectangle(300, 100, 800, 400);
        var layout = HeldRegionLayout.Calculate(monitor, region, 11, 7, 72, 120, 56);
        Assert.True(layout.Tools[0].Left > region.Right);
        Assert.True(layout.Actions[0].Top > region.Bottom);
    }
}
