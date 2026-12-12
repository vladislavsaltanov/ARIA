namespace Aria.App.Tests;

using Aria.App;
using Avalonia.Controls;
using Avalonia.Headless;

[Collection("headless")]
public sealed class ToolTipDismissHeadlessTests
{
    private readonly HeadlessUnitTestSession _session;

    public ToolTipDismissHeadlessTests(HeadlessSessionFixture fixture)
    {
        _session = fixture.Session;
    }

    [Fact]
    public async Task HideOpenTooltips_ClosesOpenTip()
    {
        await _session.Dispatch(() =>
        {
            var button = new Button { Content = "x" };
            ToolTip.SetTip(button, "подсказка");
            var window = new Window { Content = button, Width = 400, Height = 200 };
            window.Show();
            window.Activate();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            ToolTip.SetIsOpen(button, true);
            Assert.True(ToolTip.GetIsOpen(button));

            App.HideOpenTooltips(window);

            Assert.False(ToolTip.GetIsOpen(button));
            window.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task OpeningWhileWindowInactive_IsCancelled()
    {
        await _session.Dispatch(() =>
        {
            var button = new Button { Content = "x" };
            ToolTip.SetTip(button, "подсказка");
            var first = new Window { Content = button, Width = 400, Height = 200 };
            first.Show();
            var second = new Window { Width = 200, Height = 100 };
            second.Show();

            ToolTip.SetIsOpen(button, true);

            Assert.False(ToolTip.GetIsOpen(button));
            second.Close();
            first.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ToolTip_IsClickThrough()
    {
        await _session.Dispatch(() =>
        {
            var tip = new ToolTip { Content = "подсказка" };
            var window = new Window { Content = tip, Width = 400, Height = 200 };
            window.Show();

            Assert.False(tip.IsHitTestVisible);

            window.Close();
            return 0;
        }, CancellationToken.None);
    }
}
