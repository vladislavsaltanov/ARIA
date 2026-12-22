namespace Aria.App.ViewModels;

using System.Threading;
using Aria.App.Services;
using Aria.App.ViewModels.Settings;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Playback;
using Aria.Core.Runtime;
using Aria.Core.State;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

public sealed partial class SettingsViewModel : ObservableObject, IDisposable
{
    private readonly ICommandBus _bus;
    private readonly ClientId _client = new("desktop-settings");
    private readonly AppSettingsStore _settingsStore;
    private readonly IDisposable _subscription;
    private readonly SynchronizationContext? _sync;
    private long _seq;

    private int _uiScalePercent;

    public int UiScalePercent => _uiScalePercent;

    public event Action<int>? UiScaleChanged;

    public void SetUiScale(int percent)
    {
        var normalized = AppSettings.NormalizeUiScale(percent);
        if (_uiScalePercent == normalized)
        {
            return;
        }
        _uiScalePercent = normalized;
        SaveSettings(SnapshotSettings() with { UiScalePercent = normalized });
        UiScaleChanged?.Invoke(normalized);
    }

    public HotkeysSectionVm Hotkeys { get; }

    public EngineSectionVm Engine { get; }

    public PlaybackSectionVm Playback { get; }

    public RowFormatSectionVm RowFormat { get; }

    public ClockSectionVm Clock { get; }

    public AudioSectionVm Audio { get; }

    public MonitorsSectionVm Monitors { get; }

    public LogSectionVm Logging { get; }

    public SettingsViewModel(
        ICommandBus bus,
        HotkeyService hotkeys,
        string hotkeysPath,
        AppSettingsStore settingsStore,
        Action<AppSettings>? rowSettingsApplied = null,
        SynchronizationContext? sync = null,
        AudioOutputService? outputs = null,
        string? logPath = null,
        Action<AppSettings>? loggingApplied = null,
        IMonitorControl? monitorControl = null)
    {
        _bus = bus;
        _settingsStore = settingsStore;
        _sync = sync;
        Hotkeys = new HotkeysSectionVm(hotkeys, hotkeysPath);
        Engine = new EngineSectionVm(Submit, SnapshotSettings, SaveSettings);
        Clock = new ClockSectionVm(Submit);
        Audio = new AudioSectionVm(
            Submit,
            () => _bus.Snapshot().Show.ActiveId,
            outputs,
            sync,
            projectSettings: () =>
            {
                var snapshot = _bus.Snapshot();
                return snapshot.Show.Projects.FirstOrDefault(p => p.Id == snapshot.Show.ActiveId)?.Settings;
            },
            globalNormalizeEnabled: () => _bus.Snapshot().Mixer.EffectiveGlobal.NormalizeEnabled);
        Monitors = new MonitorsSectionVm(monitorControl ?? NullMonitorControl.Instance, sync);
        _subscription = bus.Subscribe(Apply);
        var settings = settingsStore.Load();
        _uiScalePercent = AppSettings.NormalizeUiScale(settings.UiScalePercent);
        Logging = new LogSectionVm(SnapshotSettings, SaveSettings, settings.LogLevel, settings.LogEnabled, logPath ?? string.Empty, loggingApplied);
        RowFormat = new RowFormatSectionVm(SnapshotSettings, SaveSettings, rowSettingsApplied, settings.UseFileName, settings.RowFormat, Submit, () => _bus.Snapshot().Mixer.EffectiveGlobal);
        Playback = new PlaybackSectionVm(Submit, SnapshotSettings, SaveSettings, settings.DefaultEndAction, settings.MeterSmoothing, rowSettingsApplied, settings.TooltipsEnabled);
        Engine.ApplyMixer(bus.Snapshot().Mixer);
        Audio.ApplyMixer(bus.Snapshot().Mixer);
        RowFormat.ApplyMixer(bus.Snapshot().Mixer);
        Engine.ApplySmoothing(settings.Smoothing);
        if (bus.Snapshot().Mixer.Smoothing != settings.Smoothing)
        {
            Submit(new SetSmoothing(settings.Smoothing));
        }
        OnPropertyChanged(nameof(Playback.DefaultEndActionIndex));
        Submit(new SetDefaultEndAction(settings.DefaultEndAction));
    }


    public void Dispose()
    {
        Audio.Dispose();
        Monitors.Dispose();
        _subscription.Dispose();
    }

    private void Submit(Command command) => _bus.Submit(_client, Interlocked.Increment(ref _seq), command);

    public AppSettings SnapshotSettings()
    {
        var stored = _settingsStore.Load();
        return stored with
        {
            UseFileName = RowFormat.UseFileName,
            RowFormat = RowFormat.RowFormat,
            Smoothing = Engine.CurrentSmoothing(),
            DefaultEndAction = Playback.CurrentEndAction,
        };
    }

    public void SaveSettings(AppSettings settings) => _settingsStore.Save(settings);

    private void Apply(StateEvent e)
    {
        if (e is MixerDelta delta)
        {
            Post(() => Engine.ApplyMixer(delta.State));
            Post(() => Audio.ApplyMixer(delta.State));
            Post(() => RowFormat.ApplyMixer(delta.State));
        }
        else if (e is ShowDelta)
        {
            Post(() => Audio.OnShow());
        }
    }

    private void Post(Action work)
    {
        if (_sync is { } sync)
        {
            sync.Post(_ => work(), null);
        }
        else
        {
            work();
        }
    }

}


