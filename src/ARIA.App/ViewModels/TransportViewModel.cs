namespace Aria.App.ViewModels;

using System.Collections.Immutable;
using System.Globalization;
using Aria.App.Services;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Playback;
using Aria.Core.Runtime;
using Aria.Core.State;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

public sealed partial class TransportViewModel : ObservableObject, IDisposable
{
    private const double VolumeMinDb = -80.0;
    private const double VolumeMaxDb = 12.0;
    private static readonly TimeSpan DefaultRejectNoticeTtl = TimeSpan.FromSeconds(4);
    private static SolidColorBrush CreateFgBrush() => new(Color.Parse("#EEEEEC"));
    private readonly SolidColorBrush _brushFg = CreateFgBrush();
    private static SolidColorBrush CreateDimBrush() => new(Color.Parse("#8A8C8D"));
    private readonly SolidColorBrush _brushDim = CreateDimBrush();
    private static SolidColorBrush CreateFaultedBrush() => new(Color.Parse("#FF6161"));
    private readonly SolidColorBrush _brushFaulted = CreateFaultedBrush();
    private static SolidColorBrush CreateOkBrush() => new(Color.Parse("#7BCB8C"));
    private readonly SolidColorBrush _brushOk = CreateOkBrush();
    private static SolidColorBrush CreateWarmBrush() => new(Color.Parse("#F2A93B"));
    private readonly SolidColorBrush _brushWarm = CreateWarmBrush();

    private readonly ICommandBus _bus;
    private readonly ClientId _client = new("desktop-transport");
    private readonly Func<ImmutableArray<Track>>? _trackSource;
    private AppSettings _rowSettings = AppSettings.Default;
    private TransportState? _lastTransport;
    private ShowState? _lastShow;
    private DeckContent? _lastNext;
    private QueueItem? _queueFirst;
    private readonly SynchronizationContext? _sync;
    private readonly IDisposable _subscription;
    private readonly IDisposable? _monitorSubscription;
    private readonly MeterMonitor? _meters;
    private long _seq;
    private double _masterGainDb;
    private double _volumePercent = DbToPercent(0.0);
    private bool _playing;
    private double _lastLufs = double.NaN;
    private float _lastPeakLeft;
    private float _lastPeakRight;
    private long _lastMeterStamp;
    private double _shownLufsLevel;
    private double _shownLeft;
    private double _shownRight;
    private MeterSmoothing _meterSmoothing;
    private LufsMeterZones _zones = LufsMeterZones.Default;
    private string _trackElapsedText = "--:--";
    private string _timeOfDayText = "--:--:--";
    private readonly TimeSpan _rejectNoticeTtl;
    private CancellationTokenSource? _rejectNoticeCts;

    [ObservableProperty]
    private string rejectNotice = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusLabel))]
    [NotifyPropertyChangedFor(nameof(IsPaused))]
    private string statusText = "STOP";

    public string DeckTitleText => HasCurrent ? DisplayName : "Нет трека в эфире";

    public bool IsPaused => StatusText == "PAUSE";

    public string StatusLabel => StatusText switch
    {
        "PLAY" => "В ЭФИРЕ",
        "PAUSE" => "ПАУЗА",
        "PANIC" => "ПАНИКА",
        _ => "СТОП",
    };

    public string ElapsedText => _trackElapsedText;

    public string DurationText => CurrentDuration > TimeSpan.Zero ? Format(CurrentDuration) : "--:--";

    public string TrackTimeText => $"{ElapsedText} / {DurationText}";

    public string WallClockText => _timeOfDayText;

    [ObservableProperty]
    private string trackIndexText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IdleHint))]
    private string nextTitle = "—";

    [ObservableProperty]
    private string nextDurationText = string.Empty;

    [ObservableProperty]
    private bool nextIsQueue;

    [ObservableProperty]
    private bool hasNext;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeckTitleText))]
    private string displayName = "—";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemainingText))]
    private string remaining = "--:--";

    public bool HasCurrent => CurrentTrackId is not null;

    public string RemainingText => Remaining == "--:--" ? Remaining : "−" + Remaining;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IdleHint))]
    private string nextLine = "—";

    public string IdleHint => NextTitle == "—"
        ? "Добавьте трек в плейлист или перетащите файл"
        : $"Нажмите ▶ — начнётся «{NextTitle}»";

    [ObservableProperty]
    private bool panicked;

    [ObservableProperty]
    private bool locked;

    [ObservableProperty]
    private bool isPlaying;

    [ObservableProperty]
    private bool muted;

    [ObservableProperty]
    private string lufsText = "—";

    [ObservableProperty]
    private double lufsLevel;

    [ObservableProperty]
    private bool lufsHot;

    [ObservableProperty]
    private IBrush lufsBarBrush = CreateFgBrush();

    [ObservableProperty]
    private double levelLeft;

    [ObservableProperty]
    private double levelRight;

    [ObservableProperty]
    private bool levelHot;

    [ObservableProperty]
    private IBrush levelBarBrush = CreateFgBrush();

    [ObservableProperty]
    private IBrush lockBrush = CreateDimBrush();

    [ObservableProperty]
    private string showClockText = "00:00:00";

    [ObservableProperty]
    private bool clockRunning;

    [ObservableProperty]
    private string timerSubText = "--:--:-- · --:--";

    [ObservableProperty]
    private double positionFraction;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrent))]
    [NotifyPropertyChangedFor(nameof(DeckTitleText))]
    private TrackId? currentTrackId;

    [ObservableProperty]
    private EntryId? currentEntryId;

    [ObservableProperty]
    private TimeSpan currentDuration;

    [ObservableProperty]
    private ImmutableArray<Marker> markers = [];

    [ObservableProperty]
    private double defaultMarkerFadeMs = Smoothing.Default.MarkerFade.TotalMilliseconds;

    public TransportViewModel(
        ICommandBus bus,
        PlaybackMonitor? monitor = null,
        SynchronizationContext? sync = null,
        MeterMonitor? meters = null,
        Func<ImmutableArray<Track>>? trackSource = null,
        AppSettings? rowSettings = null,
        TimeSpan? rejectNoticeTtl = null)
    {
        _bus = bus;
        _trackSource = trackSource;
        _rowSettings = rowSettings ?? AppSettings.Default;
        _meterSmoothing = _rowSettings.EffectiveMeterSmoothing;
        _rejectNoticeTtl = rejectNoticeTtl ?? DefaultRejectNoticeTtl;
        _sync = sync;
        _subscription = bus.Subscribe(ApplyEvent);
        if (monitor is not null)
        {
            _monitorSubscription = new MonitorSubscription(monitor, OnPosition, () => Post(() =>
            {
                Remaining = "--:--";
                _trackElapsedText = "--:--";
                PositionFraction = 0;
                OnPropertyChanged(nameof(ElapsedText));
                OnPropertyChanged(nameof(TrackTimeText));
                RefreshTimerSubText();
            }));
        }
        if (meters is not null)
        {
            _meters = meters;
            meters.Changed += OnLufs;
        }
        var snapshot = bus.Snapshot();
        _queueFirst = snapshot.Queue.Items.FirstOrDefault();
        _masterGainDb = snapshot.Mixer.MasterGainDb;
        _volumePercent = DbToPercent(_masterGainDb);
        Apply(snapshot.Transport);
        ApplyShow(snapshot.Show);
        ApplyMixer(snapshot.Mixer);
        RefreshWallClock();
    }

    public double VolumePercent
    {
        get => _volumePercent;
        set
        {
            if (Math.Abs(value - 100.0) <= 2.0)
            {
                value = 100.0;
            }
            if (SetProperty(ref _volumePercent, value))
            {
                OnPropertyChanged(nameof(VolumePercentText));
                Submit(new SetMasterGain(PercentToDb(value)));
            }
        }
    }

    public string VolumeDbText =>
        string.Create(CultureInfo.InvariantCulture, $"Громкость — {_masterGainDb:F1} дБ");

    public string VolumeDbShortText =>
        string.Create(CultureInfo.InvariantCulture, $"{_masterGainDb:F1} дБ").Replace('-', '−');

    public string VolumePercentText => $"{_volumePercent:F0}%";

    [RelayCommand]
    private void Play() => Submit(new Play());

    [RelayCommand]
    private void Pause() => Submit(new Pause());

    [RelayCommand]
    private void Stop() => Submit(new Stop());

    [RelayCommand]
    private void Next() => Submit(new Next());

    [RelayCommand]
    private void Replay() => Submit(new Replay());

    [RelayCommand]
    private void Panic() => Submit(new Panic());

    [RelayCommand]
    private void TogglePlayPause() => Submit(_playing ? new Pause() : new Play());

    [RelayCommand]
    private void ToggleMute() => Submit(new SetMuted(!Muted));

    [RelayCommand]
    private void StartClock() => Submit(new StartShowClock());

    [RelayCommand]
    private void PauseClock() => Submit(new PauseShowClock());

    [RelayCommand]
    private void ResetClock() => Submit(new ResetShowClock());

    [RelayCommand]
    public void ToggleLock() => Submit(new SetLocked(!Locked));

    public void RefreshWallClock()
    {
        _timeOfDayText = DateTime.Now.ToString("HH:mm:ss");
        OnPropertyChanged(nameof(WallClockText));
        RefreshTimerSubText();
    }

    public void Dispose()
    {
        _rejectNoticeCts?.Cancel();
        _rejectNoticeCts?.Dispose();
        _rejectNoticeCts = null;
        _subscription.Dispose();
        _monitorSubscription?.Dispose();
        if (_meters is not null)
        {
            _meters.Changed -= OnLufs;
        }
    }

    private void Submit(Command command) => _bus.Submit(_client, Interlocked.Increment(ref _seq), command);

    public void SeekToFilePosition(TimeSpan filePosition) => Submit(new SeekTo(filePosition));

    public void PlaceMarker(TimeSpan position, string name) =>
        SubmitMarkers(Sorted(EffectiveMarkers.Add(new Marker(name, position, MarkerAction.None))));

    public void RenameMarker(Marker marker, string name) =>
        SubmitMarkers(Sorted(Replace(marker, marker with { Name = name })));

    public void SetMarkerAction(Marker marker, MarkerAction action) =>
        SubmitMarkers(Replace(marker, marker with { Action = action }));

    public void SetMarkerFade(Marker marker, TimeSpan? fade)
    {
        var markers = EffectiveMarkers;
        var index = markers.IndexOf(marker);
        if (index < 0)
        {
            for (var candidate = 0; candidate < markers.Length; candidate++)
            {
                if (markers[candidate].Position == marker.Position)
                {
                    index = candidate;
                    break;
                }
            }
        }
        if (index < 0)
        {
            return;
        }
        SubmitMarkers(markers.SetItem(index, markers[index] with { Fade = fade }));
    }

    public void MoveMarker(Marker marker, TimeSpan position) =>
        SubmitMarkers(Sorted(Replace(marker, marker with { Position = position })));

    public void RemoveMarker(Marker marker)
    {
        var index = EffectiveMarkers.IndexOf(marker);
        SubmitMarkers(index < 0 ? EffectiveMarkers : EffectiveMarkers.RemoveAt(index));
    }

    private ImmutableArray<Marker> EffectiveMarkers => Markers.IsDefaultOrEmpty ? [] : Markers;

    private ImmutableArray<Marker> Replace(Marker marker, Marker updated)
    {
        var index = EffectiveMarkers.IndexOf(marker);
        return index < 0 ? EffectiveMarkers : EffectiveMarkers.SetItem(index, updated);
    }

    private static ImmutableArray<Marker> Sorted(ImmutableArray<Marker> markers) =>
        [.. markers.OrderBy(marker => marker.Position)];

    private void SubmitMarkers(ImmutableArray<Marker> markers)
    {
        if (CurrentEntryId is { } entry)
        {
            Submit(new SetEntryMarkers(entry, markers));
        }
        else if (CurrentTrackId is { } track)
        {
            Submit(new SetTrackMarkers(track, markers));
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

    private void ApplyEvent(StateEvent e)
    {
        switch (e)
        {
            case QueueDelta queue:
                Post(() =>
                {
                    _queueFirst = queue.State.Items.FirstOrDefault();
                    RefreshNextQueueTag();
                });
                break;
            case TransportDelta delta:
                Post(() => Apply(delta.State));
                break;
            case ShowDelta show:
                Post(() => ApplyShow(show.State));
                break;
            case MixerDelta mixer:
                Post(() => ApplyMixer(mixer.State));
                break;
            case Rejected rejected:
                Post(() => ApplyRejected(rejected));
                break;
        }
    }

    private void ApplyRejected(Rejected rejected)
    {
        if (!rejected.Client.Value.StartsWith("desktop", StringComparison.Ordinal)
            && rejected.Client.Value != "app")
        {
            return;
        }
        RejectNotice = RejectNoticeText(rejected.Reason);
        _rejectNoticeCts?.Cancel();
        _rejectNoticeCts?.Dispose();
        var cts = new CancellationTokenSource();
        _rejectNoticeCts = cts;
        _ = ClearRejectNoticeAfterDelayAsync(cts);
    }

    private async Task ClearRejectNoticeAfterDelayAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(_rejectNoticeTtl, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        Post(() =>
        {
            if (!cts.IsCancellationRequested && ReferenceEquals(_rejectNoticeCts, cts))
            {
                RejectNotice = string.Empty;
            }
        });
    }

    internal static string RejectNoticeText(string reason) => reason switch
    {
        "locked" => "Управление заблокировано — снимите блокировку",
        "panicked" => "После PANIC нажмите Play",
        "superseded-by-panic" => "Команда отменена: сработал PANIC",
        "internal-error" => "Внутренняя ошибка команды — смотрите лог",
        "nothing-to-play" => "Нечего играть: плейлист пуст",
        "not-playing" => "Сейчас ничего не играет",
        "nothing-to-seek" => "Нечего перематывать",
        _ => "Команда отклонена",
    };

    public void UpdateRowSettings(AppSettings settings)
    {
        _rowSettings = settings;
        _meterSmoothing = settings.EffectiveMeterSmoothing;
        if (_lastTransport is { } state)
        {
            Apply(state);
        }
    }

    private void Apply(TransportState state)
    {
        _lastTransport = state;
        StatusText = state.Status switch
        {
            TransportStatus.Playing => "PLAY",
            TransportStatus.Paused => "PAUSE",
            TransportStatus.Panicked => "PANIC",
            _ => "STOP",
        };
        DisplayName = state.Current is null ? "—" : Truncate(TrackDisplay(state.Current));
        CurrentTrackId = state.Current?.TrackId;
        CurrentEntryId = state.Current?.EntryId;
        CurrentDuration = state.Current?.Duration ?? TimeSpan.Zero;
        OnPropertyChanged(nameof(DurationText));
        OnPropertyChanged(nameof(TrackTimeText));
        var currentMarkers = state.Current?.Markers ?? default;
        Markers = currentMarkers.IsDefaultOrEmpty ? [] : currentMarkers;
        NextLine = state.Next is null ? "—" : Truncate($"Далее: {TrackDisplay(state.Next)}");
        _lastNext = state.Next;
        NextTitle = state.Next is null ? "—" : Truncate(TrackDisplay(state.Next));
        NextDurationText = state.Next is null ? string.Empty : Format(state.Next.Duration);
        HasNext = state.Next is not null;
        RefreshNextQueueTag();
        RefreshTrackIndex();
        Panicked = state.Status == TransportStatus.Panicked;
        _playing = state.Status == TransportStatus.Playing;
        IsPlaying = _playing;
        RefreshLufs();
    }

    private void ApplyShow(ShowState state)
    {
        _lastShow = state;
        Locked = state.Locked;
        LockBrush = state.Locked ? _brushFg : _brushDim;
        ShowClockText = FormatClock(state.Clock.Elapsed);
        ClockRunning = state.Clock.Running;
        RefreshTrackIndex();
    }

    private void RefreshNextQueueTag()
    {
        NextIsQueue = _queueFirst is { } first
            && _lastNext is { } next
            && (first.EntryId is { } entryId ? next.EntryId == entryId : first.TrackId == next.TrackId);
    }

    private void RefreshTrackIndex()
    {
        if (_lastShow is null || (CurrentEntryId is null && CurrentTrackId is null))
        {
            TrackIndexText = string.Empty;
            return;
        }
        var project = _lastShow.Projects.FirstOrDefault(p => p.Id == _lastShow.ActiveId)
            ?? _lastShow.Projects.FirstOrDefault();
        if (project is null)
        {
            TrackIndexText = string.Empty;
            return;
        }
        var trackEntries = project.Entries.Where(entry => entry.Content is TrackContent).ToList();
        var index = CurrentEntryId is { } entryId
            ? trackEntries.FindIndex(entry => entry.Id == entryId)
            : -1;
        if (index < 0 && CurrentTrackId is { } trackId)
        {
            index = trackEntries.FindIndex(entry => entry.Content is TrackContent content && content.TrackId == trackId);
        }
        TrackIndexText = index >= 0
            ? $"ТРЕК {index + 1:00} / {trackEntries.Count:00}"
            : string.Empty;
    }

    private void ApplyMixer(MixerState state)
    {
        _zones = state.EffectiveGlobal.EffectiveZones;
        DefaultMarkerFadeMs = state.Smoothing.MarkerFade.TotalMilliseconds;
        RefreshLufs();
        _masterGainDb = state.MasterGainDb;
        _volumePercent = DbToPercent(state.MasterGainDb);
        OnPropertyChanged(nameof(VolumePercent));
        OnPropertyChanged(nameof(VolumeDbText));
        OnPropertyChanged(nameof(VolumeDbShortText));
        OnPropertyChanged(nameof(VolumePercentText));
        Muted = state.Muted;
    }

    private void OnPosition(PositionSnapshot snapshot) => Post(() =>
    {
        Remaining = Format(snapshot.Remaining);
        _trackElapsedText = Format(snapshot.FilePosition);
        OnPropertyChanged(nameof(ElapsedText));
        OnPropertyChanged(nameof(TrackTimeText));
        var total = (snapshot.Deck.CueOut ?? snapshot.Deck.Duration).TotalSeconds;
        PositionFraction = total > 0 ? Math.Clamp(snapshot.FilePosition.TotalSeconds / total, 0.0, 1.0) : 0.0;
        RefreshTimerSubText();
    });

    private void OnLufs(LufsSnapshot snapshot) => Post(() =>
    {
        var now = Environment.TickCount64;
        var elapsed = _lastMeterStamp == 0 ? 33.0 : Math.Min(now - _lastMeterStamp, 1000);
        _lastMeterStamp = now;
        _lastLufs = snapshot.MomentaryLufs;
        _lastPeakLeft = snapshot.PeakLeft;
        _lastPeakRight = snapshot.PeakRight;
        RefreshLufs(elapsed);
    });

    internal static double SmoothLevel(double shown, double target, double elapsedMs, int releaseMs, bool enabled)
    {
        if (!enabled || releaseMs <= 0 || target >= shown)
        {
            return target;
        }
        var gain = 1.0 - Math.Exp(-elapsedMs / releaseMs);
        return shown + ((target - shown) * gain);
    }

    private void RefreshLufs(double elapsedMs = 0)
    {
        if (Panicked)
        {
            LufsText = "—";
            LufsLevel = 0;
            LufsHot = false;
            LufsBarBrush = _brushFg;
            LevelLeft = 0;
            LevelRight = 0;
            LevelHot = false;
            LevelBarBrush = _brushFg;
            _shownLufsLevel = 0;
            _shownLeft = 0;
            _shownRight = 0;
            return;
        }
        if (double.IsNaN(_lastLufs))
        {
            LufsText = "—";
            LufsLevel = 0;
            LufsHot = false;
            LufsBarBrush = _brushFg;
            LevelLeft = 0;
            LevelRight = 0;
            LevelHot = false;
            LevelBarBrush = _brushFg;
            _shownLufsLevel = 0;
            _shownLeft = 0;
            _shownRight = 0;
            return;
        }
        var atFloor = _lastLufs <= -69.9;
        LufsText = atFloor ? "—" : _lastLufs.ToString("F1", CultureInfo.InvariantCulture);
        _shownLufsLevel = SmoothLevel(_shownLufsLevel, atFloor ? 0 : Math.Clamp((_lastLufs + 60.0) / 60.0, 0.0, 1.0), elapsedMs, _meterSmoothing.ReleaseMs, _meterSmoothing.Enabled);
        LufsLevel = _shownLufsLevel;
        LufsBarBrush = ZoneBrush(_lastLufs, _zones);
        LufsHot = ReferenceEquals(LufsBarBrush, _brushFaulted);
        _shownLeft = SmoothLevel(_shownLeft, Math.Clamp(_lastPeakLeft, 0.0, 1.0), elapsedMs, _meterSmoothing.ReleaseMs, _meterSmoothing.Enabled);
        _shownRight = SmoothLevel(_shownRight, Math.Clamp(_lastPeakRight, 0.0, 1.0), elapsedMs, _meterSmoothing.ReleaseMs, _meterSmoothing.Enabled);
        LevelLeft = _shownLeft;
        LevelRight = _shownRight;
        LevelHot = _lastPeakLeft >= 1.0f || _lastPeakRight >= 1.0f;
        LevelBarBrush = LevelHot ? _brushFaulted : _brushFg;
    }

    private SolidColorBrush ZoneBrush(double lufs, LufsMeterZones zones)
    {
        if (lufs < zones.GreenDb)
        {
            return _brushFg;
        }
        if (lufs < zones.YellowDb)
        {
            return _brushOk;
        }
        if (lufs < zones.RedDb)
        {
            return _brushWarm;
        }
        return _brushFaulted;
    }

    private void RefreshTimerSubText() => TimerSubText = $"{_timeOfDayText} · {_trackElapsedText}";

    private static double PercentToDb(double percent)
    {
        var fraction = Math.Clamp(percent, 0.0, 125.0) / 100.0;
        if (fraction <= 0.0)
        {
            return VolumeMinDb;
        }
        return Math.Clamp(40.0 * Math.Log10(fraction), VolumeMinDb, VolumeMaxDb);
    }

    private static double DbToPercent(double gainDb)
    {
        if (gainDb <= VolumeMinDb)
        {
            return 0.0;
        }
        return Math.Clamp(Math.Pow(10.0, gainDb / 40.0) * 100.0, 0.0, 125.0);
    }

    private sealed class MonitorSubscription : IDisposable
    {
        private readonly PlaybackMonitor _monitor;

        private readonly Action<PositionSnapshot> _handler;

        private readonly Action _cleared;

        public MonitorSubscription(PlaybackMonitor monitor, Action<PositionSnapshot> handler, Action cleared)
        {
            _monitor = monitor;
            _handler = handler;
            _cleared = cleared;
            monitor.Changed += handler;
            monitor.Cleared += _cleared;
        }

        public void Dispose()
        {
            _monitor.Changed -= _handler;
            _monitor.Cleared -= _cleared;
        }
    }

    private const int MaxNameLength = 100;

    private static string Truncate(string value) =>
        value.Length <= MaxNameLength ? value : value[..MaxNameLength] + "…";

    private string TrackDisplay(DeckContent deck)
    {
        var name = deck.DisplayName;
        if (_rowSettings.UseFileName && _trackSource?.Invoke() is { } tracks)
        {
            foreach (var track in tracks)
            {
                if (track.Id == deck.TrackId)
                {
                    name = Path.GetFileName(track.FilePath);
                    break;
                }
            }
        }
        return string.IsNullOrEmpty(name) ? "—" : name;
    }

    private static string Format(TimeSpan value)
    {
        var total = (int)Math.Ceiling(value.TotalSeconds);
        if (total < 0)
        {
            total = 0;
        }
        return total >= 3600
            ? $"{total / 3600}:{total % 3600 / 60:00}:{total % 60:00}"
            : $"{total / 60:00}:{total % 60:00}";
    }

    private static string FormatClock(TimeSpan value)
    {
        if (value < TimeSpan.Zero)
        {
            value = TimeSpan.Zero;
        }
        return $"{(int)value.TotalHours:00}:{value.Minutes:00}:{value.Seconds:00}";
    }
}
