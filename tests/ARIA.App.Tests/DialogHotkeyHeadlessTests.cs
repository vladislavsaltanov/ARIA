namespace Aria.App.Tests;

using Aria.App.Services;
using Aria.App.Views;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;

[Collection("headless")]
public sealed class DialogHotkeyHeadlessTests
{
    private readonly HeadlessUnitTestSession _session;

    public DialogHotkeyHeadlessTests(HeadlessSessionFixture fixture)
    {
        _session = fixture.Session;
    }

    [Fact]
    public async Task PanicHotkey_InOwnedDialog_DispatchesPanic()
    {
        await _session.Dispatch(() =>
        {
            var actions = new List<string>();
            var hotkeys = new HotkeyService(HotkeyConfig.Default, actions.Add);
            var main = new MainWindow(hotkeys);
            main.Show();
            var button = new Button { Content = "Удалить" };
            var dialog = new Window { Title = "Подтверждение", Content = button };
            App.AttachDialogHotkeys(dialog, main);
            dialog.Show(main);
            button.Focus();

            var args = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.P,
                KeyModifiers = KeyModifiers.Control | KeyModifiers.Shift,
                Source = button,
            };
            button.RaiseEvent(args);

            Assert.True(args.Handled);
            Assert.Equal("panic", Assert.Single(actions));

            dialog.Close();
            main.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task OtherHotkey_InOwnedDialog_IsNotDispatched()
    {
        await _session.Dispatch(() =>
        {
            var actions = new List<string>();
            var hotkeys = new HotkeyService(HotkeyConfig.Default, actions.Add);
            var main = new MainWindow(hotkeys);
            main.Show();
            var button = new Button { Content = "Удалить" };
            var dialog = new Window { Title = "Подтверждение", Content = button };
            App.AttachDialogHotkeys(dialog, main);
            dialog.Show(main);
            button.Focus();

            var args = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.T,
                KeyModifiers = KeyModifiers.Control,
                Source = button,
            };
            button.RaiseEvent(args);

            Assert.False(args.Handled);
            Assert.Empty(actions);

            dialog.Close();
            main.Close();
            return 0;
        }, CancellationToken.None);
    }
}
