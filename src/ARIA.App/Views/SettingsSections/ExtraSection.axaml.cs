namespace Aria.App.Views.SettingsSections;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Avalonia.VisualTree;

public partial class ExtraSection : UserControl
{
    private readonly Aria.Audio.SpectrumAnalyzer _analyzer = new(4096, 96);
    private readonly Aria.Audio.InputDiagnostics _diagnostics = new();
    private readonly float[] _captureBuffer = new float[4096];
    private bool _assistantEnabled;
    private readonly DispatcherTimer _spectroTimer;
    private Aria.Audio.InputCapture? _capture;
    private Func<Aria.Remote.Monitor.MonitorInputFrame?>? _monitorProvider;
    private bool _monitorSource = true;
    private bool _monitorStreamSeen;
    private bool _attached;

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
        _spectroTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _spectroTimer.Tick += (_, _) => OnSpectroTick();
        AttachedToVisualTree += (_, _) =>
        {
            _attached = true;
            _monitorProvider = this.GetVisualAncestors().OfType<SettingsDialog>().FirstOrDefault()?.MonitorFrameProvider;
            RefreshInputDevices();
            _spectroTimer.Start();
            if (!_monitorSource)
            {
                StartCapture();
            }
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _attached = false;
            _spectroTimer.Stop();
            StopCapture();
        };
    }

    private void RefreshInputDevices()
    {
        var devices = Aria.Audio.InputDevices.List();
        InputDeviceCombo.ItemsSource = devices;
        if (devices.Count > 0)
        {
            var defaultIndex = devices.ToList().FindIndex(device => device.IsDefault);
            InputDeviceCombo.SelectedIndex = defaultIndex >= 0 ? defaultIndex : 0;
        }
        else
        {
            InputStatusText.Text = "нет входных устройств";
        }
    }

    private void OnInputDeviceChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_attached && !_monitorSource)
        {
            StartCapture();
        }
    }

    private void StartCapture()
    {
        StopCapture();
        Spectro.Clear();
        if (InputDeviceCombo.SelectedItem is not Aria.Audio.InputDevice device)
        {
            SetInputStatus("нет входа", light: false);
            InputLevelText.Text = "—";
            return;
        }
        try
        {
            _capture = new Aria.Audio.InputCapture(device, 48000, 1);
            _capture.Start();
            SetInputStatus("нет сигнала", light: false);
        }
        catch
        {
            _capture = null;
            SetInputStatus("нет доступа к входу", light: false);
            InputLevelText.Text = "—";
        }
    }

    private void StopCapture()
    {
        if (_capture is not null)
        {
            _capture.Dispose();
            _capture = null;
        }
    }

    private void OnSpectroTick()
    {
        if (_monitorSource)
        {
            OnMonitorSpectroTick();
            return;
        }
        if (_capture is null)
        {
            return;
        }
        var total = 0;
        var frames = 0;
        var db = -100.0;
        float[]? lastSpectrum = null;
        double lastPeak = 0;
        while ((frames = _capture.Read(_captureBuffer)) > 0)
        {
            total += frames;
            var spectrum = _analyzer.Analyze(_captureBuffer, _capture.Channels, frames, _capture.SampleRate);
            Spectro.PushFrame(spectrum);
            lastSpectrum = spectrum;
            double sum = 0;
            double peak = 0;
            var count = frames * _capture.Channels;
            for (var i = 0; i < count; i++)
            {
                var sample = _captureBuffer[i];
                sum += sample * sample;
                var magnitude = Math.Abs(sample);
                if (magnitude > peak)
                {
                    peak = magnitude;
                }
            }
            lastPeak = peak;
            var rms = Math.Sqrt(sum / Math.Max(1, count));
            db = rms <= 1e-6 ? -100.0 : 20.0 * Math.Log10(rms);
            if (total > 48000)
            {
                break;
            }
        }
        if (total <= 0)
        {
            if (_assistantEnabled)
            {
                SetAssistantStatus("нет потока", light: false);
            }
            return;
        }
        InputLevelText.Text = $"{db:0.0} дБ";
        SetInputStatus(db > -55.0 ? "сигнал есть" : "тишина", light: db > -55.0);
        if (_assistantEnabled && lastSpectrum is not null)
        {
            UpdateAssistant(lastSpectrum, lastPeak);
        }
    }

    private void OnAssistantToggle(object? sender, RoutedEventArgs e)
    {
        _assistantEnabled = AssistantToggle.IsChecked == true;
        _diagnostics.Reset();
        AssistantAlertsHost.Children.Clear();
        AssistantIdleHint.IsVisible = true;
        AssistantIdleHint.Text = _assistantEnabled
            ? "Сигнал в норме — гул, звон, заводка и перегруз не обнаружены."
            : "Включите наблюдение — алерты появятся, когда входной спектр покажет гул, звон, заводку или перегруз.";
        if (_assistantEnabled)
        {
            SetAssistantStatus(_capture is null ? "нет потока" : "наблюдает", light: _capture is not null);
        }
        else
        {
            SetAssistantStatus("выключен", light: false);
            NotifyHeader(null);
        }
    }

    private void NotifyHeader(string? label)
    {
        this.GetVisualAncestors().OfType<SettingsDialog>().FirstOrDefault()?.ShowAssistantWarning(label);
    }

    private void UpdateAssistant(float[] spectrum, double peakAmplitude)
    {
        var alerts = _diagnostics.Analyze(spectrum, peakAmplitude);
        SetAssistantStatus(alerts.Count > 0 ? $"алертов: {alerts.Count}" : "наблюдает", light: alerts.Count == 0);
        AssistantAlertsHost.Children.Clear();
        foreach (var alert in alerts)
        {
            var severe = alert.Kind is Aria.Audio.InputAlertKind.Howling or Aria.Audio.InputAlertKind.Clipping;
            AssistantAlertsHost.Children.Add(new Border
            {
                Background = this.FindBrush(severe ? "BrushFaultedSoft" : "BrushSignalSoft"),
                BorderBrush = this.FindBrush(severe ? "BrushFaultLine" : "BrushSignalLine"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(12, 8),
                Child = new StackPanel
                {
                    Spacing = 3,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = alert.Title,
                            FontSize = 12.5,
                            FontWeight = FontWeight.SemiBold,
                            Foreground = this.FindBrush(severe ? "BrushFaulted" : "BrushSignalBright"),
                        },
                        new TextBlock
                        {
                            Text = alert.Detail,
                            FontFamily = this.FindResource("MonoFont") as FontFamily ?? FontFamily.Default,
                            FontSize = 11.5,
                            Foreground = this.FindBrush("BrushFg2"),
                        },
                    },
                },
            });
        }
        AssistantIdleHint.IsVisible = alerts.Count == 0;
        AssistantIdleHint.Text = alerts.Count == 0
            ? "Сигнал в норме — гул, звон, заводка и перегруз не обнаружены."
            : string.Empty;
        NotifyHeader(alerts.Count == 0 ? null : string.Join(" · ", alerts.Select(alert => alert.Title)));
    }

    private void SetAssistantStatus(string text, bool light)
    {
        AssistantStatusText.Text = text;
        AssistantStatusDot.Fill = light ? this.FindBrush("BrushOk") : this.FindBrush("BrushFaint");
    }

    private void OnMonitorSpectroTick()
    {
        var frame = _monitorProvider?.Invoke();
        if (frame is not null && frame.Bands.Length >= 8
            && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - frame.ReceivedAtUnixMs <= 500)
        {
            _monitorStreamSeen = true;
            Spectro.PushFrame(frame.Bands);
            InputLevelText.Text = $"{frame.LevelDb:0.0} дБ";
            SetInputStatus("поток идёт", light: true);
            if (_assistantEnabled)
            {
                UpdateAssistant(frame.Bands, frame.PeakAmplitude);
            }
            return;
        }
        InputLevelText.Text = "—";
        SetInputStatus(_monitorStreamSeen ? "поток не поступает" : "ожидание потока ARIA Monitor", light: false);
    }

    private void SetInputStatus(string text, bool light)
    {
        InputStatusText.Text = text;
        InputStatusDot.Fill = light ? this.FindBrush("BrushOk") : this.FindBrush("BrushFaint");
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
        _monitorSource = monitor;
        SourceMonitorButton.Classes.Set("active", monitor);
        SourceDeviceButton.Classes.Set("active", !monitor);
        MonitorSourceFields.IsVisible = monitor;
        DeviceSourceFields.IsVisible = !monitor;
        if (monitor)
        {
            StopCapture();
            Spectro.Clear();
            _monitorStreamSeen = false;
            InputLevelText.Text = "—";
            SetInputStatus("ожидание потока ARIA Monitor", light: false);
            _diagnostics.Reset();
            AssistantAlertsHost.Children.Clear();
            AssistantIdleHint.IsVisible = true;
            NotifyHeader(null);
            if (_assistantEnabled)
            {
                SetAssistantStatus("нет потока", light: false);
            }
            SourceNoteTop.Text = "Источник: микрофон ARIA Monitor. Выбирается в самом ARIA Monitor; сюда приходит только выбранный там поток. Спектрограмма показывает вход до эквалайзера и выхода в зал.";
            SourceNoteBottom.Text = "Источник: микрофон ARIA Monitor. Спектрограмма показывает то, что уже пришло в пульт, — до эквалайзера и выхода в зал.";
        }
        else
        {
            SourceNoteTop.Text = "Источник: вход этого устройства. Спектрограмма показывает вход до эквалайзера и выхода в зал.";
            SourceNoteBottom.Text = "Встроенный микрофон macOS может применять шумоподавление и голосовой фильтр (Voice Isolation) — для честной картины выберите линейный вход или отключите обработку в системе.";
            if (_attached)
            {
                StartCapture();
            }
        }
    }

    private IBrush FindBrush(string key) =>
        this.TryFindResource(key, out var value) && value is IBrush brush ? brush : Brushes.Gray;
}
