namespace Aria.App.Views;

using Aria.App.Services;
using Aria.App.ViewModels;
using Avalonia.Controls;

public partial class TransportBar : UserControl
{
    private HotkeyService? _hotkeys;

    public TransportBar()
    {
        InitializeComponent();
    }

    public void ApplyGestures(HotkeyService hotkeys)
    {
        _hotkeys = hotkeys;
        ApplyTips();
    }

    private void ApplyTips()
    {
        if (_hotkeys is null)
        {
            return;
        }
        ToolTip.SetTip(MuteButton, "Мьют — только мышь");
        ToolTip.SetTip(PanicButton, HotkeyLabels.Tip(HotkeyLabels.Label("panic"), _hotkeys.GestureFor("panic")));
    }
}
