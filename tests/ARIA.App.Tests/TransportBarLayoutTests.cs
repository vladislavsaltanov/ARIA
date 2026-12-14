namespace Aria.App.Tests;

using Aria.App.Views;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.VisualTree;

[Collection("headless")]
public sealed class TransportBarLayoutTests
{
    private readonly HeadlessUnitTestSession _session;

    public TransportBarLayoutTests(HeadlessSessionFixture fixture)
    {
        _session = fixture.Session;
    }

    [Fact]
    public async Task ProgressStrip_StaysAbove_TrackNameRow()
    {
        var stripHeight = 0.0;
        var stripBottom = double.MaxValue;
        var nameTop = double.MinValue;
        await _session.Dispatch(() =>
        {
            var window = new MainWindow(null);
            window.Show();
            window.Measure(new Size(1440, 900));
            window.Arrange(new Rect(0, 0, 1440, 900));
            var bar = window.FindControl<TransportBar>("TransportBar");
            Assert.NotNull(bar);
            var grid = bar.GetVisualDescendants().OfType<Grid>()
                .First(g => g.RowDefinitions.Count == 3 && g.Parent is Border);
            var strip = grid.Children.OfType<ProgressBar>().First(p => Grid.GetRow(p) == 0);
            var names = grid.Children.OfType<StackPanel>().First(p => Grid.GetRow(p) == 1);
            var stripRect = ToBarRect(strip, bar);
            var namesRect = ToBarRect(names, bar);
            stripHeight = stripRect.Height;
            stripBottom = stripRect.Bottom;
            nameTop = namesRect.Top;
            window.Close();
            return 0;
        }, CancellationToken.None);

        Assert.True(stripHeight > 0);
        Assert.True(stripBottom <= nameTop);
    }

    [Fact]
    public async Task TransportBar_ClustersShareHeight_AndNothingOverflows_AtDefaultAndMinSize()
    {
        foreach (var (width, height) in new[] { (1440.0, 900.0), (1100.0, 700.0) })
        {
            await _session.Dispatch(() =>
            {
                var window = new MainWindow(null);
                window.Show();
                window.Width = width;
                window.Height = height;
                window.Measure(new Size(width, height));
                window.Arrange(new Rect(0, 0, width, height));
                window.UpdateLayout();
                var bar = window.FindControl<TransportBar>("TransportBar");
                Assert.NotNull(bar);
                var barRect = ToBarRect(bar, window);

                var clusters = bar.GetVisualDescendants().OfType<Border>()
                    .Where(b => b.Classes.Contains("cluster") && b.IsVisible).ToList();
                Assert.NotEmpty(clusters);
                var clusterHeights = clusters.Select(c => c.Bounds.Height).ToList();
                Assert.All(clusterHeights, h => Assert.InRange(h, 44.0, 60.0));
                Assert.All(clusterHeights, h => Assert.Equal(clusterHeights[0], h, 3));

                var meters = bar.FindControl<Border>("MetersCluster");
                Assert.NotNull(meters);
                foreach (var child in meters.GetVisualDescendants().OfType<Control>())
                {
                    var rect = ToBarRect(child, bar);
                    if (rect.Height <= 0 || rect.Width <= 0)
                    {
                        continue;
                    }
                    Assert.True(rect.Top >= -0.5, $"meters child above bar at {width}x{height}: {rect}");
                    Assert.True(rect.Bottom <= barRect.Height + 0.5, $"meters child overflows bar at {width}x{height}: {rect} > {barRect.Height}");
                }

                var grid = bar.GetVisualDescendants().OfType<Grid>()
                    .First(g => g.RowDefinitions.Count == 3 && g.Parent is Border);
                var names = grid.Children.OfType<StackPanel>().First(p => Grid.GetRow(p) == 1);
                var controls = grid.Children.OfType<Grid>().First(g => Grid.GetRow(g) == 2);
                var namesRect = ToBarRect(names, bar);
                var controlsRect = ToBarRect(controls, bar);
                Assert.True(namesRect.Bottom <= controlsRect.Top + 0.5, $"header overlaps controls at {width}x{height}: {namesRect.Bottom} > {controlsRect.Top}");

                foreach (var button in new[] { "PlayPauseButton", "StopButton", "NextButton", "MuteButton", "LockIcon", "SettingsButton", "PanicButton" })
                {
                    var control = bar.GetVisualDescendants().OfType<Button>().First(b => b.Name == button);
                    var rect = ToBarRect(control, bar);
                    Assert.True(rect.Bottom <= barRect.Height + 0.5, $"{button} overflows bar at {width}x{height}: {rect.Bottom} > {barRect.Height}");
                }

                window.Close();
                return 0;
            }, CancellationToken.None);
        }
    }

    private static Rect ToBarRect(Control control, Control bar) =>
        new(control.TranslatePoint(new Point(0, 0), bar) ?? new Point(0, 0), control.Bounds.Size);
}
