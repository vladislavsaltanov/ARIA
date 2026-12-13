namespace Aria.App.Tests;

using Aria.App.ViewModels;
using Aria.App.Views;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;

[Collection("headless")]
public sealed class DialogButtonAlignmentHeadlessTests
{
    private readonly HeadlessUnitTestSession _session;

    public DialogButtonAlignmentHeadlessTests(HeadlessSessionFixture fixture)
    {
        _session = fixture.Session;
    }

    [Fact]
    public async Task InfoDialog_OkButton_ContentIsVerticallyCentered()
    {
        await _session.Dispatch(async () =>
        {
            using var bus = new Core.Runtime.CommandBus(new Core.Runtime.ShowController(new StubEngine()), Core.Runtime.BusMode.Inline);
            using var vm = new ProjectsViewModel(bus);
            var center = new ProjectCenter { DataContext = vm };
            var window = new Window { Content = center, Width = 1200, Height = 800 };
            window.Show();

            await vm.ImportDocumentAsync("not json");
            await Task.Delay(100);

            var desktop = Assert.IsAssignableFrom<IClassicDesktopStyleApplicationLifetime>(
                Application.Current!.ApplicationLifetime);
            var dialog = desktop.Windows.First(w => w != window);
            var ok = dialog.GetVisualDescendants().OfType<Button>()
                .First(b => b.Content?.ToString() == "OK");
            Assert.Equal(VerticalAlignment.Center, ok.VerticalContentAlignment);

            ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(100);

            window.Close();
        }, CancellationToken.None);
    }
}
