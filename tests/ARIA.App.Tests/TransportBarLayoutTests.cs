namespace Aria.App.Tests;

using Aria.App.Views;
using Avalonia;
using Avalonia.Controls;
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
    public async Task Deck_ControlsAndWave_StayInsideHeader_AtDefaultAndMinSize()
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
                var header = window.FindControl<PlaybackHeader>("PlaybackHeader");
                Assert.NotNull(header);
                var headerRect = ToRect(header, window);
                Assert.True(headerRect.Height > 100, $"deck height {headerRect.Height}");

                foreach (var name in new[] { "DeckTitle", "PlayPauseButton", "StopButton", "NextButton", "WaveformStrip", "ElapsedText", "DurationText", "DeckRemainingText" })
                {
                    var control = header.GetVisualDescendants().OfType<Control>().First(c => c.Name == name);
                    var rect = ToRect(control, header);
                    Assert.True(rect.Top >= -0.5, $"{name} above deck at {width}x{height}: {rect}");
                    Assert.True(rect.Bottom <= headerRect.Height + 0.5, $"{name} overflows deck at {width}x{height}: {rect}");
                    Assert.True(rect.Left >= -0.5, $"{name} left of deck at {width}x{height}: {rect}");
                    Assert.True(rect.Right <= headerRect.Width + 0.5, $"{name} right of deck at {width}x{height}: {rect}");
                }

                var buttons = new[] { "PlayPauseButton", "StopButton", "NextButton" }
                    .Select(name => ToRect(header.GetVisualDescendants().OfType<Control>().First(c => c.Name == name), header))
                    .ToArray();
                var wave = ToRect(header.GetVisualDescendants().OfType<Control>().First(c => c.Name == "WaveformStrip"), header);
                Assert.True(buttons[0].Right <= wave.Left + 0.5, $"transport overlaps wave at {width}x{height}");
                window.Close();
                return 0;
            }, CancellationToken.None);
        }
    }

    [Fact]
    public async Task Footer_MetersAndControls_FitInsideBar_AtDefaultAndMinSize()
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
                var barRect = ToRect(bar, window);
                Assert.InRange(barRect.Height, 60.0, 76.0);

                foreach (var name in new[] { "LufsValue", "LufsBar", "LevelLeftBar", "LevelRightBar", "MuteButton", "PanicButton" })
                {
                    var control = bar.GetVisualDescendants().OfType<Control>().First(c => c.Name == name);
                    var rect = ToRect(control, bar);
                    Assert.True(rect.Top >= -0.5, $"{name} above footer at {width}x{height}: {rect}");
                    Assert.True(rect.Bottom <= barRect.Height + 0.5, $"{name} overflows footer at {width}x{height}: {rect}");
                    Assert.True(rect.Left >= -0.5, $"{name} left of footer at {width}x{height}: {rect}");
                    Assert.True(rect.Right <= barRect.Width + 0.5, $"{name} right of footer at {width}x{height}: {rect}");
                }

                var panic = ToRect(bar.GetVisualDescendants().OfType<Control>().First(c => c.Name == "PanicButton"), bar);
                var meter = ToRect(bar.GetVisualDescendants().OfType<Control>().First(c => c.Name == "LufsBar"), bar);
                Assert.True(panic.Left > meter.Right, $"PANIC overlaps meters at {width}x{height}");
                window.Close();
                return 0;
            }, CancellationToken.None);
        }
    }

    private static Rect ToRect(Control control, Control relativeTo) =>
        new(control.TranslatePoint(new Point(0, 0), relativeTo) ?? new Point(0, 0), control.Bounds.Size);
}
