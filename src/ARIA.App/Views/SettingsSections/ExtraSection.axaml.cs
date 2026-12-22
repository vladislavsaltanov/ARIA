namespace Aria.App.Views.SettingsSections;

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.VisualTree;

public partial class ExtraSection : UserControl
{
    private static readonly IBrush OffBrush = new ImmutableSolidColorBrush(Color.Parse("#5A5C5D"));
    private static readonly IBrush OnBrush = new ImmutableSolidColorBrush(Color.Parse("#FFBC52"));
    private static readonly IBrush OnTextBrush = new ImmutableSolidColorBrush(Color.Parse("#FFBC52"));
    private static readonly IBrush OffTextBrush = new ImmutableSolidColorBrush(Color.Parse("#8A8C8D"));

    public ExtraSection()
    {
        InitializeComponent();
        NoiseLevelSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty)
            {
                NoiseLevelText.Text = $"{NoiseLevelSlider.Value:0.0} дБ";
                ApplyGenerators();
            }
        };
        ToneLevelSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty)
            {
                ToneLevelText.Text = $"{ToneLevelSlider.Value:0.0} дБ";
                ApplyGenerators();
            }
        };
        ToneFreqSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty)
            {
                var hz = 20 * Math.Pow(1000, Math.Clamp(ToneFreqSlider.Value, 0, 1000) / 1000.0);
                ToneFreqText.Text = $"{Math.Round(hz):N0} Гц".Replace(",", " ");
                ApplyGenerators();
            }
        };
    }

    private void OnGeneratorSettingChanged(object? sender, SelectionChangedEventArgs e) => ApplyGenerators();

    private void ApplyGenerators()
    {
        var dialog = this.GetVisualAncestors().OfType<SettingsDialog>().FirstOrDefault();
        if (dialog is null)
        {
            return;
        }
        var hz = 20 * Math.Pow(1000, Math.Clamp(ToneFreqSlider.Value, 0, 1000) / 1000.0);
        var kind = NoiseKindCombo.SelectedIndex switch
        {
            1 => Aria.Core.Playback.NoiseKind.Pink,
            2 => Aria.Core.Playback.NoiseKind.Brown,
            _ => Aria.Core.Playback.NoiseKind.White,
        };
        dialog.ApplyGenerator(new Aria.Core.Playback.GeneratorSettings(
            NoiseToggle.IsChecked == true,
            kind,
            NoiseLevelSlider.Value,
            ToneToggle.IsChecked == true,
            hz,
            ToneLevelSlider.Value));
    }

    private void OnNoiseClick(object? sender, RoutedEventArgs e)
    {
        if (NoiseToggle.IsChecked == true)
        {
            ClampLevel(NoiseLevelSlider);
        }
        UpdateGeneratorHeader();
    }

    private void OnToneClick(object? sender, RoutedEventArgs e)
    {
        if (ToneToggle.IsChecked == true)
        {
            ClampLevel(ToneLevelSlider);
        }
        UpdateGeneratorHeader();
    }

    private static void ClampLevel(Slider slider)
    {
        if (slider.Value > -24)
        {
            slider.Value = -24;
        }
    }

    private void UpdateGeneratorHeader()
    {
        var noise = NoiseToggle.IsChecked == true;
        var tone = ToneToggle.IsChecked == true;
        NoiseStateDot.Fill = noise ? OnBrush : OffBrush;
        NoiseStateText.Foreground = noise ? OnTextBrush : OffTextBrush;
        NoiseStateText.Text = noise ? "идёт в выход" : "остановлен";
        ToneStateDot.Fill = tone ? OnBrush : OffBrush;
        ToneStateText.Foreground = tone ? OnTextBrush : OffTextBrush;
        ToneStateText.Text = tone ? "идёт в выход" : "остановлен";
        var label = (noise, tone) switch
        {
            (true, true) => "ШУМ + ТОН",
            (true, false) => "ШУМ",
            (false, true) => "ТОН",
            _ => null,
        };
        var dialog = this.GetVisualAncestors().OfType<SettingsDialog>().FirstOrDefault();
        dialog?.ShowGeneratorWarning(label, StopGenerators);
        ApplyGenerators();
    }

    public void ForceStopGenerators() => StopGenerators();

    private void StopGenerators()
    {
        NoiseToggle.IsChecked = false;
        ToneToggle.IsChecked = false;
        UpdateGeneratorHeader();
    }

    private void OnSourceMonitorClick(object? sender, RoutedEventArgs e) => SelectSource(monitor: true);

    private void OnSourceDeviceClick(object? sender, RoutedEventArgs e) => SelectSource(monitor: false);

    private void SelectSource(bool monitor)
    {
        SourceMonitorButton.Classes.Set("active", monitor);
        SourceDeviceButton.Classes.Set("active", !monitor);
        MonitorSourceFields.IsVisible = monitor;
        DeviceSourceFields.IsVisible = !monitor;
    }
}
