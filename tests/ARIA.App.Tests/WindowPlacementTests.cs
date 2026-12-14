namespace Aria.App.Tests;

using Aria.App.Services;
using Avalonia;

public sealed class WindowPlacementTests
{
    [Fact]
    public void Compute_UsesThreeQuartersAndCentersOnPrimaryScreen()
    {
        var (width, height, position) = WindowPlacement.Compute(
            new PixelRect(0, 0, 1920, 1055), 1.0, 1100, 700, 0.72);

        Assert.Equal(1382.4, width, 3);
        Assert.Equal(759.6, height, 3);
        Assert.Equal(new PixelPoint(269, 148), position);
    }

    [Fact]
    public void Compute_AccountsForDpiScaling()
    {
        var (width, height, position) = WindowPlacement.Compute(
            new PixelRect(0, 0, 3840, 2100), 2.0, 1100, 700, 0.72);

        Assert.Equal(1382.4, width, 3);
        Assert.Equal(756.0, height, 3);
        Assert.Equal(new PixelPoint(538, 294), position);
    }

    [Fact]
    public void Compute_CentersWithinOffsetWorkingArea()
    {
        var (_, _, position) = WindowPlacement.Compute(
            new PixelRect(1920, 40, 1920, 1000), 1.0, 1100, 700, 0.72);

        Assert.Equal(new PixelPoint(2189, 180), position);
    }

    [Fact]
    public void Compute_ClampsToWorkingAreaWhenMinimumDoesNotFit()
    {
        var (width, height, position) = WindowPlacement.Compute(
            new PixelRect(0, 0, 1024, 600), 1.0, 1100, 700, 0.72);

        Assert.Equal(1024.0, width, 3);
        Assert.Equal(600.0, height, 3);
        Assert.Equal(new PixelPoint(0, 0), position);
    }

    [Fact]
    public void Compute_ClampsFractionToSupportedRange()
    {
        var tiny = WindowPlacement.Compute(new PixelRect(0, 0, 1000, 800), 1.0, 0, 0, 0.01);
        var full = WindowPlacement.Compute(new PixelRect(0, 0, 1000, 800), 1.0, 0, 0, 5.0);

        Assert.Equal(100.0, tiny.Width, 3);
        Assert.Equal(1000.0, full.Width, 3);
        Assert.Equal(800.0, full.Height, 3);
    }
}
