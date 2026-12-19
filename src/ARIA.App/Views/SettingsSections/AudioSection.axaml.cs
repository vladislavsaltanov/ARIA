namespace Aria.App.Views.SettingsSections;

using Aria.App.ViewModels.Settings;
using Avalonia.Controls;

public partial class AudioSection : UserControl
{
    public AudioSection()
    {
        InitializeComponent();
    }

    private void OnEqSelectionChanged(object? sender, EqSelectionChangedEventArgs e)
    {
        if (DataContext is AudioSectionVm audio)
        {
            audio.SelectedEqIndex = e.Index;
        }
    }
}
