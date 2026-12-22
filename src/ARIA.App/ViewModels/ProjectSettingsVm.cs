namespace Aria.App.ViewModels;

using Aria.App.ViewModels.Settings;
using Aria.Core.Commands;
using Aria.Core.Model;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

public sealed partial class ProjectSettingsVm : ObservableObject
{
    public enum EnabledChoice
    {
        Global,
        On,
        Off,
    }

    public enum NumberingModeChoice
    {
        Global,
        All,
        TracksOnly,
        Off,
    }

    private readonly Action<Command> _submit;
    private readonly ProjectId _projectId;
    private readonly bool _autoApply;
    private bool _suppressAutoSubmit;
    private bool _ownDefaultEndAction;
    private int _defaultEndActionIndex = 3;
    private EnabledChoice _smoothingEnabledChoice = EnabledChoice.Global;
    private bool _ownManualCrossfade;
    private double _manualCrossfadeMs = Smoothing.Default.ManualCrossfade.TotalMilliseconds;
    private bool _ownAutoCrossfade;
    private double _autoCrossfadeMs = Smoothing.Default.AutoCrossfade.TotalMilliseconds;
    private bool _ownStartFade;
    private double _startFadeMs = Smoothing.Default.StartFade.TotalMilliseconds;
    private bool _ownStopFade;
    private double _stopFadeMs = Smoothing.Default.StopFade.TotalMilliseconds;
    private bool _ownSeekFade;
    private double _seekFadeMs = Smoothing.Default.SeekFade.TotalMilliseconds;
    private bool _ownMarkerFade;
    private double _markerFadeMs = Smoothing.Default.MarkerFade.TotalMilliseconds;
    private EnabledChoice _normalizeEnabledChoice = EnabledChoice.Global;
    private bool _ownNormalizeTargetLufs;
    private double _normalizeTargetLufs = -16.0;
    private bool _ownEq;
    private bool _ownGainOffsetDb;
    private double _gainOffsetDb;
    private NumberingModeChoice _numberingChoice = NumberingModeChoice.Global;

    public ProjectSettingsVm(Action<Command> submit, ProjectId projectId, ProjectSettings? initial, string projectName = "", bool autoApply = false)
    {
        _submit = submit;
        _projectId = projectId;
        _autoApply = autoApply;
        if (autoApply)
        {
            PropertyChanged += (_, e) =>
            {
                if (!_suppressAutoSubmit && e.PropertyName is not (null or "" or nameof(ProjectName)))
                {
                    _suppressAutoSubmit = true;
                    try
                    {
                        _submit(new SetProjectSettings(_projectId, Build()));
                    }
                    finally
                    {
                        _suppressAutoSubmit = false;
                    }
                }
            };
        }
        ProjectName = projectName;
        var settings = initial ?? ProjectSettings.Empty;
        _ownDefaultEndAction = settings.DefaultEndAction is not null;
        _defaultEndActionIndex = (settings.DefaultEndAction ?? EndAction.Advance) switch
        {
            EndAction.Pause => 0,
            EndAction.Stop => 1,
            EndAction.Replay => 2,
            _ => 3,
        };
        _smoothingEnabledChoice = settings.SmoothingEnabled switch
        {
            true => EnabledChoice.On,
            false => EnabledChoice.Off,
            _ => EnabledChoice.Global,
        };
        (_ownManualCrossfade, _manualCrossfadeMs) = Seed(settings.ManualCrossfade, Smoothing.Default.ManualCrossfade);
        (_ownAutoCrossfade, _autoCrossfadeMs) = Seed(settings.AutoCrossfade, Smoothing.Default.AutoCrossfade);
        (_ownStartFade, _startFadeMs) = Seed(settings.StartFade, Smoothing.Default.StartFade);
        (_ownStopFade, _stopFadeMs) = Seed(settings.StopFade, Smoothing.Default.StopFade);
        (_ownSeekFade, _seekFadeMs) = Seed(settings.SeekFade, Smoothing.Default.SeekFade);
        (_ownMarkerFade, _markerFadeMs) = Seed(settings.MarkerFade, Smoothing.Default.MarkerFade);
        _normalizeEnabledChoice = settings.NormalizeEnabled switch
        {
            true => EnabledChoice.On,
            false => EnabledChoice.Off,
            _ => EnabledChoice.Global,
        };
        _ownNormalizeTargetLufs = settings.NormalizeTargetLufs is not null;
        _normalizeTargetLufs = settings.NormalizeTargetLufs ?? -16.0;
        _ownEq = settings.Eq is not null;
        var eq = settings.Eq ?? AudioEq.Flat;
        EqBands = [.. eq.Bands.Select(b => new AudioSectionVm.EqBandVm(b.FrequencyHz, b.GainDb, () => SubmitCurrent(), b.Q))];
        _ownGainOffsetDb = settings.GainOffsetDb is not null;
        _gainOffsetDb = settings.GainOffsetDb ?? 0;
        _numberingChoice = settings.Numbering switch
        {
            NumberingMode.All => NumberingModeChoice.All,
            NumberingMode.TracksOnly => NumberingModeChoice.TracksOnly,
            NumberingMode.Off => NumberingModeChoice.Off,
            _ => NumberingModeChoice.Global,
        };
    }

    public string ProjectName { get; }

    public IReadOnlyList<AudioSectionVm.EqBandVm> EqBands { get; }

    public bool OwnDefaultEndAction
    {
        get => _ownDefaultEndAction;
        set => SetProperty(ref _ownDefaultEndAction, value);
    }

    public int DefaultEndActionIndex
    {
        get => _defaultEndActionIndex;
        set => SetProperty(ref _defaultEndActionIndex, Math.Clamp(value, 0, 3));
    }

    public EnabledChoice SmoothingEnabledChoice
    {
        get => _smoothingEnabledChoice;
        set
        {
            if (SetProperty(ref _smoothingEnabledChoice, value))
            {
                OnPropertyChanged(nameof(SmoothingEnabledChoiceIndex));
            }
        }
    }

    public int SmoothingEnabledChoiceIndex
    {
        get => (int)_smoothingEnabledChoice;
        set => SmoothingEnabledChoice = (EnabledChoice)Math.Clamp(value, 0, 2);
    }

    public bool OwnManualCrossfade
    {
        get => _ownManualCrossfade;
        set => SetProperty(ref _ownManualCrossfade, value);
    }

    public double ManualCrossfadeMs
    {
        get => _manualCrossfadeMs;
        set => SetProperty(ref _manualCrossfadeMs, Math.Clamp(value, 0, 5000));
    }

    public bool OwnAutoCrossfade
    {
        get => _ownAutoCrossfade;
        set => SetProperty(ref _ownAutoCrossfade, value);
    }

    public double AutoCrossfadeMs
    {
        get => _autoCrossfadeMs;
        set => SetProperty(ref _autoCrossfadeMs, Math.Clamp(value, 0, 5000));
    }

    public bool OwnStartFade
    {
        get => _ownStartFade;
        set => SetProperty(ref _ownStartFade, value);
    }

    public double StartFadeMs
    {
        get => _startFadeMs;
        set => SetProperty(ref _startFadeMs, Math.Clamp(value, 0, 5000));
    }

    public bool OwnStopFade
    {
        get => _ownStopFade;
        set => SetProperty(ref _ownStopFade, value);
    }

    public double StopFadeMs
    {
        get => _stopFadeMs;
        set => SetProperty(ref _stopFadeMs, Math.Clamp(value, 0, 5000));
    }

    public bool OwnSeekFade
    {
        get => _ownSeekFade;
        set => SetProperty(ref _ownSeekFade, value);
    }

    public double SeekFadeMs
    {
        get => _seekFadeMs;
        set => SetProperty(ref _seekFadeMs, Math.Clamp(value, 0, 5000));
    }

    public bool OwnMarkerFade
    {
        get => _ownMarkerFade;
        set => SetProperty(ref _ownMarkerFade, value);
    }

    public double MarkerFadeMs
    {
        get => _markerFadeMs;
        set => SetProperty(ref _markerFadeMs, Math.Clamp(value, 0, 5000));
    }

    public EnabledChoice NormalizeEnabledChoice
    {
        get => _normalizeEnabledChoice;
        set
        {
            if (SetProperty(ref _normalizeEnabledChoice, value))
            {
                OnPropertyChanged(nameof(NormalizeEnabledChoiceIndex));
            }
        }
    }

    public int NormalizeEnabledChoiceIndex
    {
        get => (int)_normalizeEnabledChoice;
        set => NormalizeEnabledChoice = (EnabledChoice)Math.Clamp(value, 0, 2);
    }

    public bool OwnNormalizeTargetLufs
    {
        get => _ownNormalizeTargetLufs;
        set => SetProperty(ref _ownNormalizeTargetLufs, value);
    }

    public double NormalizeTargetLufs
    {
        get => _normalizeTargetLufs;
        set => SetProperty(ref _normalizeTargetLufs, Math.Clamp(value, -36.0, -6.0));
    }

    public bool OwnEq
    {
        get => _ownEq;
        set => SetProperty(ref _ownEq, value);
    }

    public bool OwnGainOffsetDb
    {
        get => _ownGainOffsetDb;
        set => SetProperty(ref _ownGainOffsetDb, value);
    }

    public double GainOffsetDb
    {
        get => _gainOffsetDb;
        set => SetProperty(ref _gainOffsetDb, Math.Clamp(value, -60.0, 12.0));
    }

    public NumberingModeChoice NumberingChoice
    {
        get => _numberingChoice;
        set
        {
            if (SetProperty(ref _numberingChoice, value))
            {
                OnPropertyChanged(nameof(NumberingChoiceIndex));
            }
        }
    }

    public int NumberingChoiceIndex
    {
        get => (int)_numberingChoice;
        set => NumberingChoice = (NumberingModeChoice)Math.Clamp(value, 0, 3);
    }

    public ProjectSettings Build() => new(
        DefaultEndAction: _ownDefaultEndAction ? DefaultEndActionFromIndex(_defaultEndActionIndex) : null,
        SmoothingEnabled: _smoothingEnabledChoice switch
        {
            EnabledChoice.On => true,
            EnabledChoice.Off => false,
            _ => null,
        },
        ManualCrossfade: _ownManualCrossfade ? TimeSpan.FromMilliseconds(_manualCrossfadeMs) : null,
        AutoCrossfade: _ownAutoCrossfade ? TimeSpan.FromMilliseconds(_autoCrossfadeMs) : null,
        StartFade: _ownStartFade ? TimeSpan.FromMilliseconds(_startFadeMs) : null,
        StopFade: _ownStopFade ? TimeSpan.FromMilliseconds(_stopFadeMs) : null,
        SeekFade: _ownSeekFade ? TimeSpan.FromMilliseconds(_seekFadeMs) : null,
        MarkerFade: _ownMarkerFade ? TimeSpan.FromMilliseconds(_markerFadeMs) : null,
        NormalizeEnabled: _normalizeEnabledChoice switch
        {
            EnabledChoice.On => true,
            EnabledChoice.Off => false,
            _ => null,
        },
        NormalizeTargetLufs: _ownNormalizeTargetLufs ? _normalizeTargetLufs : null,
        Eq: _ownEq ? new AudioEq([.. EqBands.Select(b => new EqBand(b.FrequencyHz, (float)b.GainDb, b.Q))]) : null,
        GainOffsetDb: _ownGainOffsetDb ? _gainOffsetDb : null,
        Numbering: _numberingChoice switch
        {
            NumberingModeChoice.All => NumberingMode.All,
            NumberingModeChoice.TracksOnly => NumberingMode.TracksOnly,
            NumberingModeChoice.Off => NumberingMode.Off,
            _ => null,
        });

    private void SubmitCurrent()
    {
        if (_autoApply && !_suppressAutoSubmit)
        {
            _submit(new SetProjectSettings(_projectId, Build()));
        }
    }

    [RelayCommand]
    private void Save() => _submit(new SetProjectSettings(_projectId, Build()));

    private static (bool Own, double Ms) Seed(TimeSpan? value, TimeSpan fallback) =>
        value is { } duration ? (true, duration.TotalMilliseconds) : (false, fallback.TotalMilliseconds);

    private static EndAction DefaultEndActionFromIndex(int index) => index switch
    {
        0 => EndAction.Pause,
        1 => EndAction.Stop,
        2 => EndAction.Replay,
        _ => EndAction.Advance,
    };
}
