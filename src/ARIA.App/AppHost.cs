namespace Aria.App;

using System.Collections.Immutable;
using System.Net.Sockets;
using Aria.App.Services;
using Aria.Audio;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Playback;
using Aria.Core.Runtime;
using Aria.Core.State;
using Aria.Persistence;
using Aria.Remote;
using Aria.Remote.Monitor;

public sealed record ImportReport(int Added, int Skipped, ImmutableArray<string> Failed);

public sealed class AppHost : IAsyncDisposable, IMonitorControl
{
    public const int SampleRate = 48000;
    public const int Channels = 2;
    public const int BlockSizeFrames = 512;

    private readonly RemoteOptions? _remoteOptions;
    private readonly Func<IAudioSink>? _sinkFactory;
    private readonly Func<ISourceFactory>? _sourceFactory;

    private CommandBus? _ownedBus;
    private SqliteLibraryStore? _library;
    private SqliteWaveformStore? _waveforms;
    private MiniaudioSourceFactory? _decoderFactory;
    private TrackImporter? _importer;
    private JsonSnapshotStore? _snapshots;
    private ShowAutosaver? _autosaver;
    private AriaAudioEngine? _engine;
    private CommandBus? _busRef;
    private IAppLog _log = NullAppLog.Instance;
    private IDisposable? _busEvents;
    private EventHandler<UnobservedTaskExceptionEventArgs>? _unobserved;
    private UnhandledExceptionEventHandler? _unhandled;
    private ShowController? _controller;
    private System.Threading.Timer? _clockTimer;
    private long _seq;
    private double _hallTrimMs;
    private bool _started;
    private bool _disposed;

    public PlaybackMonitor Monitor { get; } = new();

    public MeterMonitor Meters { get; } = new();

    public ICommandBus Bus { get; private set; } = null!;

    public RemoteHost? Remote { get; private set; }

    public event Action<Exception>? LibrarySaveFailed;

    public ILibraryStore? Library => _library;

    public IReadOnlyList<ListenerProfile> Listeners => Remote?.Monitor?.Listeners ?? [];

    public double HallTrimMs
    {
        get => Volatile.Read(ref _hallTrimMs);
        set
        {
            var clamped = Math.Clamp(value, -50.0, 200.0);
            Volatile.Write(ref _hallTrimMs, clamped);
            SettingsStore.Save(SettingsStore.Load() with { HallLatencyTrimMs = clamped });
        }
    }

    public double DeviceBufferMs => (_engine?.DeviceBufferFrames ?? 0) * 1000.0 / SampleRate;

    public void SetGenerator(Aria.Core.Playback.GeneratorSettings settings) => _engine?.SetGenerator(settings);

    public bool TestClickEnabled
    {
        get => _engine?.TestClickEnabled ?? false;
        set => _engine?.SetTestClick(value);
    }

    public void SetLevels(string id, ListenerLevels levels) => Remote?.Monitor?.SetLevels(id, levels);

    public void Kick(string id) => Remote?.Monitor?.Kick(id);

    public IWaveformStore? Waveforms => _waveforms;

    public ISourceFactory? SourceFactory { get; private set; }

    public WaveformScanner? WaveformScanner { get; private set; }

    public TrackImporter? Importer => _importer;

    public string DataDirectory { get; }

    public AppSettingsStore SettingsStore { get; }

    public AudioOutputService Outputs { get; private set; } = null!;

    private void OnLibrarySaveFailed(Exception error) => LibrarySaveFailed?.Invoke(error);

    public PreviewTap PreviewTap { get; private set; } = null!;

    public AppHost(
        string dataDirectory,
        RemoteOptions? remoteOptions = null,
        Func<IAudioSink>? sinkFactory = null,
        Func<ISourceFactory>? sourceFactory = null)
    {
        DataDirectory = dataDirectory;
        SettingsStore = new AppSettingsStore(Path.Combine(dataDirectory, "settings.json"));
        _remoteOptions = remoteOptions;
        _sinkFactory = sinkFactory;
        _sourceFactory = sourceFactory;
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_started)
        {
            return;
        }
        _started = true;
        Directory.CreateDirectory(DataDirectory);
        var stored = SettingsStore.Load();
        _hallTrimMs = stored.HallLatencyTrimMs;
        var env = Environment.GetEnvironmentVariable("ARIA_LOG_LEVEL");
        if (env is not null || stored.LogEnabled)
        {
            _log = new FileAppLog(LogPath, env is null ? stored.LogLevel : AppLogConfig.ReadMinLevel(env));
            LogStarted();
        }
        InstallFatalHandlers();

        Outputs = CreateOutputService();
        Outputs.Changed += OnOutputChanged;
        var sink = CreateMainSink();
        var factory = _sourceFactory?.Invoke() ?? new MiniaudioSourceFactory(SampleRate, Channels);
        SourceFactory = factory;
        _decoderFactory = factory as MiniaudioSourceFactory ?? new MiniaudioSourceFactory(SampleRate, Channels);
        WaveformScanner = new WaveformScanner(_decoderFactory);
        _importer = new TrackImporter(_decoderFactory, WaveformScanner);
        PreviewTap = new PreviewTap(SampleRate * 2, Channels);
        _engine = new AriaAudioEngine(factory, Monitor, SampleRate, Channels, BlockSizeFrames, sink, Meters, CreatePreviewSink(), PreviewTap);
        _engine.MainOutputStalled += OnMainOutputStalled;
        _engine.RenderFaulted += OnRenderFaulted;

        var controller = new ShowController(_engine, Monitor, MarshalEngineEvent);
        _controller = controller;

        Bus = _ownedBus = new CommandBus(controller, BusMode.Pumped, new CurrentLog(() => _log));
        _busRef = _ownedBus;
        _busEvents = Bus.Subscribe(OnBusEvent);

        _library = new SqliteLibraryStore(Path.Combine(DataDirectory, "library.db"));
        _waveforms = new SqliteWaveformStore(Path.Combine(DataDirectory, "waveforms.db"));
        _snapshots = new JsonSnapshotStore(Path.Combine(DataDirectory, "show.json"));
        _autosaver = new ShowAutosaver(Bus, _snapshots, TimeSpan.FromMilliseconds(500), () => Tracks, _library, _log, OnLibrarySaveFailed);

        var document = _snapshots.LoadLatest();
        if (document is { } loaded)
        {
            var saved = ShowDocumentRepair.Repair(loaded);
            if (!ReferenceEquals(saved, loaded))
            {
                _log.Warn("snapshot.repaired", new Dictionary<string, string>
                {
                    ["tracks"] = $"{loaded.Tracks.Length}->{saved.Tracks.Length}",
                    ["entries"] = $"{loaded.Projects.Sum(p => p.Entries.Length)}->{saved.Projects.Sum(p => p.Entries.Length)}",
                    ["queue"] = $"{loaded.Queue.Length}->{saved.Queue.Length}",
                });
            }
            Submit(new RestoreShow(saved.Tracks, saved.Projects, saved.ActiveId, saved.Queue, saved.MasterGainDb, saved.PanicFade, saved.ClockElapsed, saved.ClockRunning, saved.Scripts));
            Submit(new SetGlobalAudio(saved.EffectiveGlobal));
        }
        RepairTrackNames(document?.EffectiveGlobal.Numbering ?? NumberingMode.TracksOnly);
        ReportMissingFiles();

        if (_remoteOptions is { } options)
        {
            var feed = new MonitorFeed(_engine.Reports, _engine, _decoderFactory, new TrackListSources(() => controller.Tracks), Monitor, () => HallTrimMs);
            Remote = new RemoteHost(Bus, options, Monitor, Meters, PreviewTap, _engine, feed);
            try
            {
                await Remote.StartAsync(cancellationToken);
            }
            catch (Exception e) when (options.Port != 0 && IsPortBusy(e))
            {
                _log.Warn("remote.port_fallback", new Dictionary<string, string> { ["port"] = options.Port.ToString() });
                Remote = new RemoteHost(Bus, options with { Port = 0 }, Monitor, Meters, PreviewTap, _engine, feed);
                await Remote.StartAsync(cancellationToken);
            }
            if (Remote is { } remote)
            {
                _log.Info("remote.started", new Dictionary<string, string> { ["endpoint"] = remote.HttpEndpoint.ToString() });
            }
        }

        _clockTimer = new System.Threading.Timer(
            _ => Submit(new TickShowClock()),
            null,
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(1));
    }

    private void MarshalEngineEvent(Action work) => _busRef?.Post(work);

    private AudioOutputService CreateOutputService()
    {
        try
        {
            return new AudioOutputService(new MiniaudioOutputLister(), SettingsStore, _log);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            return new AudioOutputService(new EmptyLister(), SettingsStore, _log);
        }
    }

    private void OnOutputChanged()
    {
        if (_engine is null)
        {
            return;
        }
        lock (_sinkGate)
        {
            if (_rebuildingSink)
            {
                return;
            }
            _rebuildingSink = true;
            try
            {
                _engine.ReplaceSink(CreateMainSink());
                _engine.ReplacePreviewSink(CreatePreviewSink());
            }
            finally
            {
                _rebuildingSink = false;
            }
        }
    }

    private readonly object _sinkGate = new();
    private bool _rebuildingSink;
    private int _mainStalled;
    private int _reconnecting;
    private long _renderFaults;

    internal static TimeSpan ReconnectInterval { get; set; } = TimeSpan.FromSeconds(2);

    private void OnMainOutputStalled(bool stalled)
    {
        Volatile.Write(ref _mainStalled, stalled ? 1 : 0);
        if (!stalled)
        {
            _log.Info("audio.output_recovered");
            return;
        }
        _log.Warn("audio.output_stalled", new Dictionary<string, string> { ["device"] = Outputs.SelectedId });
        if (Interlocked.Exchange(ref _reconnecting, 1) == 0)
        {
            _ = Task.Run(ReconnectWhileStalledAsync);
        }
    }

    private async Task ReconnectWhileStalledAsync()
    {
        try
        {
            while (Volatile.Read(ref _mainStalled) == 1 && !_disposed && _engine is { } engine)
            {
                TryReconnectMainOutput(engine);
                await Task.Delay(ReconnectInterval).ConfigureAwait(false);
            }
        }
        finally
        {
            Volatile.Write(ref _reconnecting, 0);
        }
    }

    private void TryReconnectMainOutput(AriaAudioEngine engine)
    {
        try
        {
            lock (_sinkGate)
            {
                _rebuildingSink = true;
                try
                {
                    Outputs.NotifyDeviceFault("Выход не отвечал, переподключение");
                    engine.ReplaceSink(CreateMainSink());
                }
                finally
                {
                    _rebuildingSink = false;
                }
            }
        }
        catch (Exception e)
        {
            _log.Error("audio.reconnect_failed", new Dictionary<string, string> { ["error"] = e.Message });
        }
    }

    private void OnRenderFaulted(Exception error)
    {
        var count = Interlocked.Increment(ref _renderFaults);
        if (count <= 10 || count % 1000 == 0)
        {
            _log.Error("audio.render_fault", new Dictionary<string, string>
            {
                ["type"] = error.GetType().FullName ?? "unknown",
                ["message"] = error.Message,
                ["count"] = count.ToString(),
            });
        }
    }

    private byte[]? SavedDeviceBytes(string id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return null;
        }
        try
        {
            return Convert.FromBase64String(id);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private IAudioSink CreateMainSink()
    {
        if (_sinkFactory is { } factory)
        {
            return factory();
        }
        var deviceId = SavedDeviceBytes(Outputs.SelectedId);
        if (deviceId is null)
        {
            return new MiniaudioSink(SampleRate, Channels, BlockSizeFrames);
        }
        try
        {
            return new MiniaudioSink(SampleRate, Channels, BlockSizeFrames, 0, deviceId);
        }
        catch (Exception e) when (e is InvalidOperationException or DllNotFoundException)
        {
            Outputs.NotifyDeviceFault("Устройство недоступно, используется системное");
            return new MiniaudioSink(SampleRate, Channels, BlockSizeFrames);
        }
    }

    private IAudioSink CreatePreviewSink()
    {
        try
        {
            var deviceId = SavedDeviceBytes(Outputs.SelectedPreviewId);
            return deviceId is null
                ? new MiniaudioSink(SampleRate, Channels, BlockSizeFrames, writeTimeout: TimeSpan.Zero)
                : new MiniaudioSink(SampleRate, Channels, BlockSizeFrames, 0, deviceId, TimeSpan.Zero);
        }
        catch (Exception e) when (e is InvalidOperationException or DllNotFoundException)
        {
            Outputs.NotifyPreviewFault("Прослушка недоступна, используется системное");
            return new NullSink(SampleRate, Channels);
        }
    }

    private sealed class CurrentLog(Func<IAppLog> current) : IAppLog
    {
        public void Write(LogLevel level, string message, IReadOnlyDictionary<string, string>? data = null) =>
            current().Write(level, message, data);
    }

    private sealed class EmptyLister : IAudioOutputLister
    {
        public IReadOnlyList<OutputDevice> ListPlaybackDevices() => [];
    }

    public string LogPath => Path.Combine(DataDirectory, "logs", "aria.log");

    public void SetLogLevel(LogLevel level)
    {
        if (_log is FileAppLog file)
        {
            file.SetMinLevel(level);
        }
    }

    public void SetLogEnabled(bool enabled)
    {
        if (enabled && _log is NullAppLog)
        {
            _log = new FileAppLog(LogPath, SettingsStore.Load().LogLevel);
            LogStarted();
        }
        else if (!enabled && _log is FileAppLog file)
        {
            _log.Info("host.stopped");
            _log = NullAppLog.Instance;
            file.Dispose();
        }
    }

    private void LogStarted() => _log.Info("host.started", new Dictionary<string, string>
    {
        ["version"] = typeof(AppHost).Assembly.GetName().Version?.ToString() ?? "dev",
        ["dir"] = DataDirectory,
    });

    public void Submit(Command command)
    {
        var seq = Interlocked.Increment(ref _seq);
        if (command is not TickShowClock)
        {
            _log.Info("command", new Dictionary<string, string>
            {
                ["type"] = command.GetType().Name,
                ["client"] = "app",
                ["seq"] = seq.ToString(),
            });
        }
        Bus.Submit(new ClientId("app"), seq, command);
    }

    private void OnBusEvent(StateEvent e)
    {
        if (e is Rejected rejected)
        {
            _log.Warn("command.rejected", new Dictionary<string, string>
            {
                ["reason"] = rejected.Reason,
                ["seq"] = rejected.Seq.ToString(),
            });
        }
    }

    public void ReportUiFault(Exception error) => _log.Error("ui.unhandled", new Dictionary<string, string>
    {
        ["type"] = error.GetType().FullName ?? "unknown",
        ["message"] = error.Message,
        ["at"] = error.StackTrace?.Split('\n', 2)[0].Trim() ?? string.Empty,
    });

    internal void OnFatal(object error)
    {
        _log.Error("fatal.unhandled", new Dictionary<string, string>
        {
            ["type"] = error.GetType().FullName ?? "unknown",
            ["message"] = (error as Exception)?.Message ?? "unknown",
        });
        try
        {
            _autosaver?.FlushNow();
        }
        catch (Exception)
        {
        }
    }

    private void InstallFatalHandlers()
    {
        if (_unhandled is not null)
        {
            return;
        }
        _unhandled = (_, e) => OnFatal(e.ExceptionObject);
        _unobserved = (_, e) =>
        {
            _log.Error("fatal.unobserved", new Dictionary<string, string>
            {
                ["type"] = e.Exception.GetType().FullName ?? "unknown",
                ["message"] = e.Exception.Message,
            });
            e.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += _unhandled;
        TaskScheduler.UnobservedTaskException += _unobserved;
    }

    private void RemoveFatalHandlers()
    {
        if (_unhandled is { } unhandled)
        {
            AppDomain.CurrentDomain.UnhandledException -= unhandled;
            _unhandled = null;
        }
        if (_unobserved is { } unobserved)
        {
            TaskScheduler.UnobservedTaskException -= unobserved;
            _unobserved = null;
        }
    }

    public ImmutableArray<Track> Tracks => _controller?.Tracks ?? _library?.Load().Tracks ?? [];

    public TrackAudioSettings? GetTrackAudio(TrackId id) => _controller?.TrackAudio(id);

    public async Task<ImportReport> ImportTracksAsync(IReadOnlyList<string> paths, IProgress<string>? progress = null)
    {
        if (_library is null || _importer is null || _waveforms is null)
        {
            throw new InvalidOperationException("AppHost is not started");
        }
        Func<string, ImportedTrack?> import = ImportOverride ?? (path => _importer.Import(path));
        var (tracks, projects) = _library.Load();
        var current = tracks;
        var added = 0;
        var skipped = 0;
        var failed = ImmutableArray.CreateBuilder<string>();
        foreach (var filePath in ExpandAudioFiles(paths))
        {
            progress?.Report(Path.GetFileName(filePath));
            ImportedTrack? imported;
            try
            {
                imported = await Task.Run(() => import(filePath));
            }
            catch (Exception)
            {
                _log.Warn("import.failed", new Dictionary<string, string> { ["path"] = filePath });
                failed.Add(filePath);
                continue;
            }
            if (imported is null)
            {
                _log.Warn("import.failed", new Dictionary<string, string> { ["path"] = filePath });
                failed.Add(filePath);
                continue;
            }
            if (current.Any(t => UnicodePaths.Key(t.FilePath) == UnicodePaths.Key(imported.Track.FilePath)))
            {
                skipped++;
                continue;
            }
            current = current.Add(imported.Track);
            if (imported.Peaks is { } peaks)
            {
                _waveforms.Save(peaks);
            }
            added++;
        }
        if (added > 0)
        {
            _library.Upsert(current, projects, GlobalNumberingNow());
            SyncShowState(current);
            if (_busRef is { } bus)
            {
                var drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                bus.Post(() => drained.SetResult());
                drained.Task.GetAwaiter().GetResult();
            }
        }
        return new ImportReport(added, skipped, failed.ToImmutable());
    }

    internal Func<string, ImportedTrack?>? ImportOverride { get; set; }

    public async Task<bool> RelinkTrackAsync(TrackId trackId, string newPath)
    {
        if (_library is null || _importer is null || _waveforms is null)
        {
            return false;
        }
        if (!File.Exists(newPath))
        {
            _log.Warn("relink.failed", new Dictionary<string, string> { ["path"] = newPath });
            return false;
        }
        var imported = await Task.Run(() => _importer.Import(newPath));
        if (imported is null)
        {
            _log.Warn("relink.failed", new Dictionary<string, string> { ["path"] = newPath });
            return false;
        }
        var (tracks, projects) = _library.Load();
        var index = -1;
        for (var i = 0; i < tracks.Length; i++)
        {
            if (tracks[i].Id == trackId)
            {
                index = i;
                break;
            }
        }
        if (index < 0)
        {
            return false;
        }
        var relinked = imported.Track with { Id = trackId, Defaults = tracks[index].Defaults };
        _library.Upsert(tracks.SetItem(index, relinked), projects, GlobalNumberingNow());
        if (imported.Peaks is { } peaks)
        {
            _waveforms.Save(peaks with { TrackId = trackId });
        }
        SyncShowState([relinked]);
        return true;
    }

    private void ReportMissingFiles()
    {
        if (_library is null)
        {
            return;
        }
        var (tracks, _) = _library.Load();
        var missing = tracks.Where(t => !File.Exists(t.FilePath)).Select(t => t.Id).ToImmutableArray();
        if (!missing.IsEmpty)
        {
            Submit(new MarkMissing(missing));
        }
    }

    private NumberingMode GlobalNumberingNow() => _busRef?.Snapshot().Mixer.EffectiveGlobal.Numbering ?? NumberingMode.TracksOnly;

    private void RepairTrackNames(NumberingMode globalNumbering = NumberingMode.TracksOnly)
    {
        if (_library is null || _importer is null)
        {
            return;
        }
        var marker = Path.Combine(DataDirectory, "metadata-backfill.done");
        if (File.Exists(marker))
        {
            return;
        }
        var (tracks, projects) = _library.Load();
        var repaired = tracks.Select(t => _importer.RefreshDisplayName(t)).ToImmutableArray();
        if (!repaired.SequenceEqual(tracks))
        {
            _library.Upsert(repaired, projects, globalNumbering);
            SyncShowState(repaired);
        }
        File.WriteAllText(marker, DateTimeOffset.UtcNow.ToString("o"));
    }

    private static bool IsPortBusy(Exception exception)
    {
        for (var current = (Exception?)exception; current is not null; current = current.InnerException)
        {
            if (current is SocketException socket && socket.SocketErrorCode == SocketError.AddressAlreadyInUse)
            {
                return true;
            }
        }
        return false;
    }

    private const int MaxImportDepth = 64;

    private static IEnumerable<string> ExpandAudioFiles(IEnumerable<string> paths)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
            {
                foreach (var file in EnumerateAudioFiles(path, visited))
                {
                    yield return file;
                }
            }
            else if (File.Exists(path))
            {
                yield return path;
            }
        }
    }

    private static IEnumerable<string> EnumerateAudioFiles(string root, HashSet<string> visited)
    {
        var pending = new Stack<(string Directory, int Depth)>();
        pending.Push((root, 0));
        while (pending.Count > 0)
        {
            var (directory, depth) = pending.Pop();
            string full;
            try
            {
                full = Path.GetFullPath(directory);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            if (!visited.Add(full) || depth > MaxImportDepth)
            {
                continue;
            }
            string[] entries;
            try
            {
                entries = Directory.GetFileSystemEntries(directory);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            var subdirectories = new List<string>();
            var files = new List<string>();
            foreach (var entry in entries.Order(StringComparer.Ordinal))
            {
                if (Directory.Exists(entry))
                {
                    subdirectories.Add(entry);
                }
                else if (File.Exists(entry))
                {
                    if (AudioFileTypes.Extensions.Contains(Path.GetExtension(entry), StringComparer.OrdinalIgnoreCase))
                    {
                        files.Add(entry);
                    }
                }
                else if (AudioFileTypes.Extensions.Contains(Path.GetExtension(entry), StringComparer.OrdinalIgnoreCase))
                {
                    files.Add(entry);
                }
            }
            for (var index = subdirectories.Count - 1; index >= 0; index--)
            {
                pending.Push((subdirectories[index], depth + 1));
            }
            foreach (var file in files)
            {
                yield return file;
            }
        }
    }

    private void SyncShowState(ImmutableArray<Track> tracks)
    {
        Submit(new MergeTracks(tracks));
        var missing = tracks.Where(t => !File.Exists(t.FilePath)).Select(t => t.Id).ToImmutableArray();
        if (!missing.IsEmpty)
        {
            Submit(new MarkMissing(missing));
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _log.Info("host.stopped");
        RemoveFatalHandlers();
        _busEvents?.Dispose();
        _clockTimer?.Dispose();
        _clockTimer = null;
        if (_autosaver is { } autosaver)
        {
            autosaver.FlushNow();
            autosaver.Dispose();
        }
        if (Remote is { } remote)
        {
            await remote.DisposeAsync().ConfigureAwait(false);
        }
        _ownedBus?.Dispose();
        if (_engine is { } engine)
        {
            await Task.Run(engine.Dispose).ConfigureAwait(false);
        }
        _snapshots?.Dispose();
        _library?.Dispose();
        _waveforms?.Dispose();
        (_log as IDisposable)?.Dispose();
        _log = NullAppLog.Instance;
    }
}
