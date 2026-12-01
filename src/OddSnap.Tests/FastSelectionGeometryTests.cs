using System.Drawing;
using OddSnap.Capture;
using Xunit;

namespace OddSnap.Tests;

public class FastSelectionGeometryTests
{
    [Fact]
    public void BorderInvalidationDoesNotIncludeLargeUnchangedInterior()
    {
        var selection = new Rectangle(100, 100, 1600, 900);
        var strips = FastSelectionGeometry.BorderStrips(selection);
        Assert.Equal(4, strips.Length);
        Assert.All(strips, strip => Assert.False(strip.Contains(900, 550)));
        Assert.True(strips.Any(s => s.Contains(selection.Left, selection.Top)));
        Assert.True(strips.Any(s => s.Contains(selection.Right - 1, selection.Bottom - 1)));
        Assert.True(strips.Sum(s => (long)s.Width * s.Height) < (long)selection.Width * selection.Height / 20);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1919, 1079)]
    [InlineData(1919, 0)]
    [InlineData(0, 1079)]
    public void SizeReadoutStaysOnScreen(int x, int y)
    {
        var screen = new Rectangle(0, 0, 1920, 1080);
        Assert.True(screen.Contains(FastSelectionGeometry.ReadoutBounds(new Rectangle(0, 0, 200, 200), new Point(x, y), screen)));
    }

    [Fact]
    public void DifferenceExcludesIntersectionAndCoversRemainingPixels()
    {
        var outer = new Rectangle(0, 0, 100, 100);
        var inner = new Rectangle(20, 20, 60, 60);
        var strips = FastSelectionGeometry.Difference(outer, inner);
        Assert.Equal(6400, strips.Sum(s => s.Width * s.Height));
        Assert.All(strips, s => Assert.False(s.IntersectsWith(inner)));
        for (int i = 0; i < strips.Length; i++)
            for (int j = i + 1; j < strips.Length; j++)
                Assert.False(strips[i].IntersectsWith(strips[j]));
    }

    [Fact]
    public void NativeFrozenSurfacePreservesRgbEvenWithTransparentAlpha()
    {
        using var source = new Bitmap(8, 8, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        source.SetPixel(3, 5, Color.FromArgb(0, 123, 45, 67));
        using var frozen = new FrozenCaptureSurface(source);
        using var target = new Bitmap(8, 8, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(target))
            Assert.True(frozen.TryPaint(g, new Rectangle(0, 0, 8, 8)));
        var pixel = target.GetPixel(3, 5);
        Assert.Equal(123, pixel.R);
        Assert.Equal(45, pixel.G);
        Assert.Equal(67, pixel.B);
    }
}
