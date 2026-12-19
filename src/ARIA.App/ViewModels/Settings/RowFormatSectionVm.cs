namespace Aria.App.ViewModels.Settings;

using Aria.App.Services;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.State;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

public sealed partial class RowFormatSectionVm : ObservableObject
{
    private readonly Func<AppSettings> _snapshot;
    private readonly Action<AppSettings> _save;
    private readonly Action<AppSettings>? _applied;
    private readonly Action<Command>? _submit;
    private readonly Func<GlobalAudioSettings>? _globalSnapshot;
    private NumberingMode _numbering = NumberingMode.TracksOnly;

    [ObservableProperty]
    private bool useFileName;

    [ObservableProperty]
    private string rowFormat = AppSettings.Default.RowFormat;

    [ObservableProperty]
    private string rowSettingsStatus = string.Empty;

    public RowFormatSectionVm(
        Func<AppSettings> snapshot,
        Action<AppSettings> save,
        Action<AppSettings>? applied,
        bool useFileName,
        string rowFormat,
        Action<Command>? submit = null,
        Func<GlobalAudioSettings>? globalSnapshot = null)
    {
        _snapshot = snapshot;
        _save = save;
        _applied = applied;
        _submit = submit;
        _globalSnapshot = globalSnapshot;
        UseFileName = useFileName;
        RowFormat = rowFormat;
    }

    public string PreviewText => UseFileName ? "track-file.flac" : "Twenty One Pilots – Levitate";

    partial void OnUseFileNameChanged(bool value) => OnPropertyChanged(nameof(PreviewText));

    public NumberingMode Numbering
    {
        get => _numbering;
        set
        {
            if (SetProperty(ref _numbering, value))
            {
                OnPropertyChanged(nameof(NumberingIndex));
                _submit?.Invoke(new SetGlobalAudio((_globalSnapshot?.Invoke() ?? GlobalAudioSettings.Default) with { Numbering = value }));
            }
        }
    }

    public int NumberingIndex
    {
        get => (int)_numbering;
        set => Numbering = (NumberingMode)Math.Clamp(value, 0, 2);
    }

    public void ApplyMixer(MixerState state)
    {
        _numbering = state.EffectiveGlobal.Numbering;
        OnPropertyChanged(nameof(Numbering));
        OnPropertyChanged(nameof(NumberingIndex));
    }

    [RelayCommand]
    private void SaveRowSettings()
    {
        var current = _snapshot();
        var settings = current with
        {
            UseFileName = UseFileName,
            RowFormat = string.IsNullOrWhiteSpace(RowFormat) ? AppSettings.Default.RowFormat : RowFormat,
        };
        RowFormat = settings.RowFormat;
        _save(settings);
        _applied?.Invoke(settings);
        RowSettingsStatus = "формат строк сохранён";
    }
}
