namespace Aria.App.ViewModels.Settings;

using Aria.App.Services;
using Aria.Audio;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.State;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

public sealed partial class AudioSectionVm : ObservableObject
{
    private readonly Action<Command> _submit;
    private bool _limiterEnabled = LimiterSettings.Default.Enabled;
    private double _limiterThresholdDb = LimiterSettings.Default.ThresholdDb;
    private double _limiterReleaseMs = LimiterSettings.Default.ReleaseMs;
    private double _pan;
    private double _hpfHz;
    private bool _mono;
    private double _normalizeTargetLufs = -16.0;
    private bool _normalizeEnabled;
    private NumberingMode _numbering = NumberingMode.TracksOnly;
    private double _zoneGreenDb = -15.0;
    private double _zoneYellowDb = -9.0;
    private double _zoneRedDb = -5.0;
    private double _previewGainDb;
    private bool _previewMuted;
    private readonly Func<ProjectId?>? _activeProject;
    private readonly Func<ProjectSettings?>? _projectSettings;
    private readonly Func<bool>? _globalNormalizeEnabled;
    private readonly AudioOutputService? _outputs;
    private readonly SynchronizationContext? _sync;
    private bool _measuringProject;
    private string _normalizeProjectStatus = "Не измерялся";

    public AudioSectionVm(Action<Command> submit, Func<ProjectId?>? activeProject = null, AudioOutputService? outputs = null, SynchronizationContext? sync = null, Func<ProjectSettings?>? projectSettings = null, Func<bool>? globalNormalizeEnabled = null)
    {
        _submit = submit;
        _sync = sync;
        _activeProject = activeProject;
        _projectSettings = projectSettings;
        _globalNormalizeEnabled = globalNormalizeEnabled;
        _outputs = outputs;
        EqBands = [.. AudioEq.DefaultFrequencies.Select(f => new EqBandVm(f, 0, OnEqBandChanged))];
        foreach (var band in EqBands)
        {
            band.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(EqBandVm.Label) or nameof(EqBandVm.FrequencyHz))
                {
                    OnPropertyChanged(nameof(EqReadoutPoint));
                    OnPropertyChanged(nameof(EqReadoutGain));
                }
            };
        }
        if (_outputs is not null)
        {
            _outputs.Changed += OnOutputsChanged;
        }
    }

    public void Dispose()
    {
        if (_outputs is not null)
        {
            _outputs.Changed -= OnOutputsChanged;
        }
    }

    public IReadOnlyList<OutputDevice> Outputs => _outputs?.Devices ?? [];

    public string SelectedOutputId
    {
        get => _outputs?.SelectedId ?? string.Empty;
        set
        {
            if (_outputs?.Select(value) == true)
            {
                OnPropertyChanged();
                OnPropertyChanged(nameof(OutputStatus));
            }
        }
    }

    public string OutputStatus => _outputs?.Status ?? string.Empty;

    public string SelectedPreviewOutputId
    {
        get => _outputs?.SelectedPreviewId ?? string.Empty;
        set
        {
            if (_outputs?.SelectPreview(value) == true)
            {
                OnPropertyChanged();
                OnPropertyChanged(nameof(PreviewOutputStatus));
            }
        }
    }

    public string PreviewOutputStatus => _outputs?.PreviewStatus ?? string.Empty;

    private void OnOutputsChanged()
    {
        if (_sync is { } sync && SynchronizationContext.Current != sync)
        {
            sync.Post(_ => RaiseOutputsChanged(), null);
            return;
        }
        RaiseOutputsChanged();
    }

    private void RaiseOutputsChanged()
    {
        OnPropertyChanged(nameof(Outputs));
        OnPropertyChanged(nameof(SelectedOutputId));
        OnPropertyChanged(nameof(OutputStatus));
        OnPropertyChanged(nameof(SelectedPreviewOutputId));
        OnPropertyChanged(nameof(PreviewOutputStatus));
    }

    public string NormalizeProjectStatus
    {
        get => _normalizeProjectStatus;
        private set => SetProperty(ref _normalizeProjectStatus, value);
    }

    private bool GlobalNormalizeEnabled => _globalNormalizeEnabled?.Invoke() ?? _normalizeEnabled;

    [RelayCommand]
    private void MeasureProject()
    {
        if (_activeProject?.Invoke() is not { } id)
        {
            return;
        }
        _measuringProject = true;
        NormalizeProjectStatus = "Замер выполняется…";
        if (_projectSettings is not null)
        {
            var current = _projectSettings.Invoke();
            var effective = current?.NormalizeEnabled ?? GlobalNormalizeEnabled;
            if (!effective)
            {
                _submit(new SetProjectSettings(id, (current ?? ProjectSettings.Empty) with { NormalizeEnabled = true }));
            }
        }
        _submit(new NormalizeProject(id));
    }

    public void OnShow()
    {
        OnPropertyChanged(nameof(HasActiveProject));
        if (!_measuringProject)
        {
            return;
        }
        _measuringProject = false;
        NormalizeProjectStatus = GlobalNormalizeEnabled
            ? "Готово"
            : "Готово: замер сделан, в воспроизведении включится с глобальным переключателем в разделе «Звук»";
    }

    public IReadOnlyList<EqBandVm> EqBands { get; }

    private int _selectedEqIndex = -1;

    public int SelectedEqIndex
    {
        get => _selectedEqIndex;
        set
        {
            if (SetProperty(ref _selectedEqIndex, value))
            {
                OnPropertyChanged(nameof(HasEqSelection));
                OnPropertyChanged(nameof(EqReadoutPoint));
                OnPropertyChanged(nameof(EqReadoutGain));
            }
        }
    }

    public bool HasEqSelection => _selectedEqIndex >= 0;

    public string EqReadoutPoint => _selectedEqIndex >= 0 && _selectedEqIndex < EqBands.Count
        ? EqBands[_selectedEqIndex].Label
        : "Точка не выбрана";

    public string EqReadoutGain => _selectedEqIndex >= 0 && _selectedEqIndex < EqBands.Count
        ? $"{EqBands[_selectedEqIndex].GainDb:0.0} дБ"
        : string.Empty;

    private void OnEqBandChanged()
    {
        SubmitGlobal();
        OnPropertyChanged(nameof(EqReadoutGain));
    }

    [RelayCommand]
    private void ResetEq()
    {
        foreach (var band in EqBands)
        {
            band.GainDb = 0;
        }
    }

    public bool LimiterEnabled
    {
        get => _limiterEnabled;
        set
        {
            if (SetProperty(ref _limiterEnabled, value))
            {
                SubmitGlobal();
            }
        }
    }

    public double LimiterThresholdDb
    {
        get => _limiterThresholdDb;
        set
        {
            if (SetProperty(ref _limiterThresholdDb, Math.Clamp(value, -24.0, 0.0)))
            {
                SubmitGlobal();
            }
        }
    }

    public double LimiterReleaseMs
    {
        get => _limiterReleaseMs;
        set
        {
            if (SetProperty(ref _limiterReleaseMs, Math.Clamp(value, 10.0, 1000.0)))
            {
                SubmitGlobal();
            }
        }
    }

    public double Pan
    {
        get => _pan;
        set
        {
            if (SetProperty(ref _pan, Math.Clamp(value, -1.0, 1.0)))
            {
                SubmitGlobal();
            }
        }
    }

    public double HpfHz
    {
        get => _hpfHz;
        set
        {
            if (SetProperty(ref _hpfHz, Math.Clamp(value, 0.0, 400.0)))
            {
                SubmitGlobal();
            }
        }
    }

    public bool Mono
    {
        get => _mono;
        set
        {
            if (SetProperty(ref _mono, value))
            {
                SubmitGlobal();
            }
        }
    }

    public bool NormalizeEnabled
    {
        get => _normalizeEnabled;
        set
        {
            if (SetProperty(ref _normalizeEnabled, value))
            {
                SubmitGlobal();
            }
        }
    }

    public double NormalizeTargetLufs
    {
        get => _normalizeTargetLufs;
        set
        {
            if (SetProperty(ref _normalizeTargetLufs, Math.Clamp(value, -36.0, -6.0)))
            {
                SubmitGlobal();
            }
        }
    }

    public double ZoneGreenDb
    {
        get => _zoneGreenDb;
        set
        {
            var next = Math.Clamp(value, -60.0, Math.Min(0.0, _zoneYellowDb - 1.0));
            if (SetProperty(ref _zoneGreenDb, next))
            {
                OnPropertyChanged(nameof(ZoneYellowDb));
                OnPropertyChanged(nameof(ZoneRedDb));
                SubmitGlobal();
            }
        }
    }

    public double ZoneYellowDb
    {
        get => _zoneYellowDb;
        set
        {
            var lower = _zoneGreenDb + 1.0;
            var upper = _zoneRedDb - 1.0;
            var next = upper >= lower ? Math.Clamp(value, lower, upper) : lower;
            if (SetProperty(ref _zoneYellowDb, next))
            {
                OnPropertyChanged(nameof(ZoneGreenDb));
                OnPropertyChanged(nameof(ZoneRedDb));
                SubmitGlobal();
            }
        }
    }

    public double ZoneRedDb
    {
        get => _zoneRedDb;
        set
        {
            var next = Math.Clamp(value, Math.Min(0.0, _zoneYellowDb + 1.0), 0.0);
            if (SetProperty(ref _zoneRedDb, next))
            {
                OnPropertyChanged(nameof(ZoneGreenDb));
                OnPropertyChanged(nameof(ZoneYellowDb));
                SubmitGlobal();
            }
        }
    }

    public bool HasActiveProject => _activeProject?.Invoke() is not null;

    public void RefreshActiveProject() => OnPropertyChanged(nameof(HasActiveProject));

    public double PreviewGainDb
    {
        get => _previewGainDb;
        set
        {
            if (SetProperty(ref _previewGainDb, Math.Clamp(value, -80.0, 12.0)))
            {
                _submit(new SetPreviewGain(_previewGainDb));
            }
        }
    }

    public bool PreviewMuted
    {
        get => _previewMuted;
        set
        {
            if (SetProperty(ref _previewMuted, value))
            {
                _submit(new SetPreviewMuted(value));
            }
        }
    }

    public GlobalAudioSettings CurrentGlobal() => new(
        _pan,
        _mono,
        _hpfHz,
        new AudioEq([.. EqBands.Select(b => new EqBand(b.FrequencyHz, (float)b.GainDb, 1))]),
        new LimiterSettings(_limiterEnabled, _limiterThresholdDb, _limiterReleaseMs),
        _normalizeTargetLufs,
        new LufsMeterZones(_zoneGreenDb, _zoneYellowDb, _zoneRedDb),
        _normalizeEnabled,
        _numbering);

    public void ApplyMixer(MixerState state)
    {
        var global = state.EffectiveGlobal;
        _pan = global.Pan;
        _mono = global.Mono;
        _hpfHz = global.HpfHz;
        _limiterEnabled = global.Limiter.Enabled;
        _limiterThresholdDb = global.Limiter.ThresholdDb;
        _limiterReleaseMs = global.Limiter.ReleaseMs;
        _normalizeTargetLufs = global.NormalizeTargetLufs;
        _normalizeEnabled = global.NormalizeEnabled;
        _numbering = global.Numbering;
        _zoneGreenDb = global.EffectiveZones.GreenDb;
        _zoneYellowDb = global.EffectiveZones.YellowDb;
        _zoneRedDb = global.EffectiveZones.RedDb;
        for (var i = 0; i < EqBands.Count && i < global.Eq.Bands.Length; i++)
        {
            EqBands[i].SetSilently(global.Eq.Bands[i].GainDb, global.Eq.Bands[i].FrequencyHz);
        }
        OnPropertyChanged(nameof(Pan));
        OnPropertyChanged(nameof(Mono));
        OnPropertyChanged(nameof(HpfHz));
        OnPropertyChanged(nameof(LimiterEnabled));
        OnPropertyChanged(nameof(LimiterThresholdDb));
        OnPropertyChanged(nameof(LimiterReleaseMs));
        OnPropertyChanged(nameof(NormalizeTargetLufs));
        OnPropertyChanged(nameof(NormalizeEnabled));
        OnPropertyChanged(nameof(ZoneGreenDb));
        OnPropertyChanged(nameof(ZoneYellowDb));
        OnPropertyChanged(nameof(ZoneRedDb));
    }

    private void SubmitGlobal() => _submit(new SetGlobalAudio(CurrentGlobal()));

    public static string BandLabel(int index, float frequency) => index switch
    {
        3 => "1 кГц",
        4 => "2,5 кГц",
        5 => "6,3 кГц",
        6 => "12 кГц",
        _ => frequency.ToString("0"),
    };

    public sealed partial class EqBandVm : ObservableObject
    {
        private readonly Action _changed;
        private double _gainDb;
        private float _frequencyHz;
        private float _q;

        public EqBandVm(float frequencyHz, double gainDb, Action changed, float q = 1)
        {
            _frequencyHz = frequencyHz;
            _q = q;
            _gainDb = gainDb;
            _changed = changed;
        }

        public string Label => FormatFrequency(_frequencyHz);

        public float FrequencyHz
        {
            get => _frequencyHz;
            set
            {
                var clamped = (float)Math.Clamp(value, 20.0f, 20000.0f);
                if (SetProperty(ref _frequencyHz, clamped))
                {
                    OnPropertyChanged(nameof(Label));
                    _changed();
                }
            }
        }

        public float Q
        {
            get => _q;
            set => SetProperty(ref _q, Math.Clamp(value, 0.1f, 10f));
        }

        public double GainDb
        {
            get => _gainDb;
            set
            {
                var clamped = Math.Clamp(value, -15.0, 15.0);
                if (SetProperty(ref _gainDb, clamped))
                {
                    _changed();
                }
            }
        }

        public void SetSilently(double gainDb, float frequencyHz)
        {
            if (Math.Abs(_gainDb - gainDb) > 1e-9)
            {
                _gainDb = gainDb;
                OnPropertyChanged(nameof(GainDb));
            }
            if (Math.Abs(_frequencyHz - frequencyHz) > 1e-3)
            {
                _frequencyHz = frequencyHz;
                OnPropertyChanged(nameof(FrequencyHz));
                OnPropertyChanged(nameof(Label));
            }
        }

        public static string FormatFrequency(float frequencyHz)
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
            return frequencyHz >= 1000f
                ? $"{(frequencyHz / 1000f).ToString("0.##", culture)} кГц"
                : $"{frequencyHz.ToString("0.#", culture)} Гц";
        }
    }
}
