namespace Aria.App;

using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Aria.App.Services;
using Aria.App.ViewModels;
using Aria.App.Views;
using Aria.Core.Commands;
using Aria.Remote;

public partial class App : Application
{
    public const int RemoteDefaultPort = 48713;

    public static AppHost? Host { get; private set; }

    private static RemoteAnnouncer? _announcer;
    private static RemoteCredentialsStore? _credentials;
    private static readonly Dictionary<Control, Point?> TipAnchors = [];
    private static readonly HashSet<Control> SuppressedTips = [];

    internal static bool TooltipsEnabled { get; private set; } = true;

    static App()
    {
        ToolTip.ToolTipOpeningEvent.AddClassHandler<Control>((control, e) =>
        {
            if (e is CancelRoutedEventArgs cancelled
                && (!TooltipsEnabled
                    || SuppressedTips.Contains(control)
                    || TopLevel.GetTopLevel(control) is WindowBase window && !window.IsActive))
            {
                cancelled.Cancel = true;
            }
            else if (!TipAnchors.ContainsKey(control))
            {
                TipAnchors[control] = null;
            }
        });
        InputElement.PointerExitedEvent.AddClassHandler<Control>((control, _) =>
        {
            SuppressedTips.Remove(control);
            TipAnchors.Remove(control);
        });
    }

    internal static void SetTooltipsEnabled(bool enabled)
    {
        TooltipsEnabled = enabled;
        if (enabled)
        {
            return;
        }

        foreach (var control in TipAnchors.Keys.ToList())
        {
            ToolTip.SetIsOpen(control, false);
        }

        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            foreach (var window in desktop.Windows)
            {
                HideOpenTooltips(window);
            }
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Dispatcher.UIThread.UnhandledException += OnUiUnhandledException;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var dataDirectory = DefaultDataDirectory();
            _credentials = new RemoteCredentialsStore(Path.Combine(dataDirectory, "remote-auth.json"));
            var credentials = _credentials.Load();
            var remoteOptions = new RemoteOptions(
                credentials.Password,
                BindAddress: IPAddress.Any,
                Credentials: _credentials,
                Port: RemoteDefaultPort);
            var host = new AppHost(dataDirectory, remoteOptions);
            Host = host;

            desktop.ShutdownRequested += (_, _) =>
            {
                _announcer?.Dispose();
                Task.Run(() => host.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(3));
            };
            _ = ComposeAsync(desktop, host, remoteOptions, dataDirectory, credentials);
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static async Task ComposeAsync(
        IClassicDesktopStyleApplicationLifetime desktop,
        AppHost host,
        RemoteOptions remoteOptions,
        string dataDirectory,
        RemoteCredentials credentials)
    {
        try
        {
            await host.StartAsync();
            await Dispatcher.UIThread.InvokeAsync(() => Compose(desktop, host, dataDirectory, credentials));
        }
        catch (Exception e)
        {
            host.ReportUiFault(e);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (desktop.MainWindow is null)
                {
                    ShowStartupFailure(desktop, e);
                }
            });
        }
    }

    internal static void AttachDialogHotkeys(Window dialog, Window owner)
    {
        dialog.AddHandler(
            InputElement.KeyDownEvent,
            (_, e) =>
            {
                if (owner is MainWindow main && main.TryHandleDialogPanic(e))
                {
                    e.Handled = true;
                }
            },
            RoutingStrategies.Tunnel);
    }

    internal static void AttachToolTipDismiss(Window window)
    {
        window.Deactivated += (_, _) => HideOpenTooltips(window);
        window.AddHandler(
            InputElement.PointerPressedEvent,
            (_, _) => HideOpenTooltips(window),
            RoutingStrategies.Tunnel);
        window.AddHandler(
            InputElement.PointerMovedEvent,
            (_, e) => OnTipPointerMoved(window, e.GetPosition(window)),
            RoutingStrategies.Tunnel);
    }

    private static void OnTipPointerMoved(Window window, Point position)
    {
        foreach (var (control, anchor) in TipAnchors.ToList())
        {
            if (TopLevel.GetTopLevel(control) != window)
            {
                continue;
            }

            if (anchor is null)
            {
                TipAnchors[control] = position;
                continue;
            }

            var dx = position.X - anchor.Value.X;
            var dy = position.Y - anchor.Value.Y;
            if (dx * dx + dy * dy > 36.0)
            {
                SuppressedTips.Add(control);
                ToolTip.SetIsOpen(control, false);
            }
        }
    }

    internal static void HideOpenTooltips(Window window)
    {
        foreach (var control in window.GetVisualDescendants().OfType<Control>().ToList())
        {
            if (ToolTip.GetIsOpen(control))
            {
                SuppressedTips.Add(control);
                ToolTip.SetIsOpen(control, false);
            }
        }

        foreach (var control in TipAnchors.Keys.Where(c => TopLevel.GetTopLevel(c) == window).ToList())
        {
            TipAnchors.Remove(control);
        }
    }

    private static void OnUiUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Host?.ReportUiFault(e.Exception);
        e.Handled = true;
    }

    private static void ShowStartupFailure(IClassicDesktopStyleApplicationLifetime desktop, Exception error)
    {
        var close = new Avalonia.Controls.Button { Content = "Закрыть", Margin = new Avalonia.Thickness(0, 12, 0, 0) };
        var window = new Avalonia.Controls.Window
        {
            Title = "ARIA не запустилась",
            Width = 480,
            SizeToContent = Avalonia.Controls.SizeToContent.Height,
            CanResize = false,
            Content = new Avalonia.Controls.StackPanel
            {
                Margin = new Avalonia.Thickness(16),
                Children =
                {
                    new Avalonia.Controls.TextBlock
                    {
                        Text = $"Не удалось запустить движок: {error.Message}\n\nШоу на диске не тронуто. Проверьте аудиоустройство и права на папку данных, затем перезапустите ARIA.",
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                    },
                    close,
                },
            },
        };
        AttachToolTipDismiss(window);
        close.Click += (_, _) => window.Close();
        window.Closed += (_, _) => desktop.Shutdown(1);
        desktop.MainWindow = window;
        window.Show();
    }

    private static void Compose(
        IClassicDesktopStyleApplicationLifetime desktop,
        AppHost host,
        string dataDirectory,
        RemoteCredentials credentials)
    {
        var sync = SynchronizationContext.Current;
        var thumbs = new WaveformThumbs(host.Waveforms!);
        var settingsStore = host.SettingsStore;
        var rowSettings = settingsStore.Load();
        SetTooltipsEnabled(rowSettings.TooltipsEnabled);
        var transport = new TransportViewModel(host.Bus, host.Monitor, sync, host.Meters, () => host.Tracks, rowSettings);
        var midi = new Aria.App.Services.MidiService(Path.Combine(dataDirectory, "midi.json"));
        var midiDispatcher = new Aria.App.Services.MidiDispatcher(host.Bus, transport);
        midi.ActionTriggered += midiDispatcher.Handle;
        midi.TrackLaunchRequested += midiDispatcher.HandleTrack;
        transport.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TransportViewModel.VolumePercent))
            {
                midi.SendFeedback(Aria.App.Services.MidiAction.MasterVolume, (int)Math.Round(transport.VolumePercent / 125.0 * 127.0));
            }
            else if (e.PropertyName == nameof(TransportViewModel.StatusText))
            {
                midi.SendFeedback(Aria.App.Services.MidiAction.PlayPause, transport.StatusText == "PLAY" ? 127 : 0);
            }
        };
        var projects = new ProjectsViewModel(host.Bus, () => host.Tracks, thumbs, rowSettings, sync, topLevel: () => desktop.MainWindow, audioImport: host.ImportTracksAsync, trackAudio: host.GetTrackAudio, playingPosition: id => host.Monitor.Latest is { } position && position.Deck.TrackId == id ? position.FilePosition : null, projectFilesPath: Path.Combine(dataDirectory, "project-files.json"));
        projects.TrackRelink = (id, path) => host.RelinkTrackAsync(id, path);
        var queue = new QueueViewModel(host.Bus, sync, () => host.Tracks);
        var remote = new RemotePanelViewModel(sync);
        var scripts = new ScriptPanelViewModel(host.Bus, () => host.Tracks, sync, topLevel: () => desktop.MainWindow, projectDirSource: projects.GetProjectDirectory);
        MainWindow? window = null;
        var hotkeys = new HotkeyService(
            HotkeyConfig.Load(Path.Combine(dataDirectory, "hotkeys.json")),
            action =>
            {
                if (window is not null)
                {
                    DispatchHotkey(window, host, action);
                }
            });
        var settings = new SettingsViewModel(
            host.Bus,
            hotkeys,
            Path.Combine(dataDirectory, "hotkeys.json"),
            settingsStore,
            updated =>
            {
                projects.UpdateRowSettings(updated);
                transport.UpdateRowSettings(updated);
                SetTooltipsEnabled(updated.TooltipsEnabled);
            },
            sync,
            host.Outputs,
            host.LogPath,
            updated =>
            {
                host.SetLogEnabled(updated.LogEnabled);
                host.SetLogLevel(updated.LogLevel);
            },
            monitorControl: host);
        window = new MainWindow(hotkeys, projects, queue, () => new SettingsDialog(settings, remote, transport, () => host.Remote is { } remoteHost ? remoteHost.ControlConnections.Count : 0, host.SetGenerator, midi, midiDispatcher, () => host.Remote?.Monitor?.LatestInputFrame), scripts, midi, midiDispatcher) { DataContext = transport };
        try
        {
            midi.Start(null);
        }
        catch
        {
        }
        desktop.MainWindow = window;
        window.SetUiScale(rowSettings.UiScalePercent);
        settings.UiScaleChanged += scale => window?.SetUiScale(scale);
        projects.ProjectInspectorRequest = vm => window.OpenProjectInspector(vm);
        window.ProjectCenter.TrackInspectorRequest = (editor, title) =>
        {
            window.OpenTrackInspector(editor, title);
            return true;
        };
        host.LibrarySaveFailed += error =>
        {
            var owner = desktop.MainWindow;
            if (owner is null)
            {
                return;
            }
            if (sync is null)
            {
                ShowLibraryErrorNotice(owner, error.Message);
                return;
            }
            sync.Post(_ => ShowLibraryErrorNotice(owner, error.Message), null);
        };
        window.Show();

        window.AttachPlaybackHeader(host.Monitor, host.Waveforms);

        if (host.Remote is { } remoteHost && _credentials is { } store)
        {
            var announcer = new RemoteAnnouncer(remoteHost.HttpEndpoint, () => store.Load());
            _announcer = announcer;
            var info = announcer.Announce();
            remote.Configure(
                info,
                RemoteQr.ToBitmap(info),
                store.Load(),
                () =>
                {
                    store.ResetPassword();
                    var fresh = announcer.Announce();
                    return (fresh, RemoteQr.ToBitmap(fresh), store.Load());
                });
            remote.SetMdns(announcer.Start());
            remote.ConfigureLive(
                () => host.Remote is { } connections
                    ? [.. connections.ControlConnections.Select(connection => (connection.Client ?? "Пульт", $"{connection.Address} · {connection.ConnectedAt.LocalDateTime:HH:mm:ss}"))]
                    : [],
                () => host.Remote?.Monitor is { } hub
                    ? [.. hub.Listeners.Select(listener => (listener.Name, $"{listener.Role.ToString().ToLowerInvariant()} · {listener.ConnectedAt.LocalDateTime:HH:mm:ss}"))]
                    : []);
            window.SetRemotesProvider(() =>
                host.Remote is { } remoteHost
                    ? [.. remoteHost.ControlConnections.Select(connection => new Masthead.RemoteEntry(
                        connection.Client ?? connection.Address,
                        $"{connection.Address} · подключён {connection.ConnectedAt.LocalDateTime:HH:mm:ss}",
                        true))]
                    : []);
            var listen = announcer.AnnounceListen();
            remote.ConfigureListen(
                listen,
                RemoteQr.ToBitmap(listen),
                store.Load().ListenPassword,
                () =>
                {
                    var password = store.ResetListenPassword();
                    remoteHost.RevokeListenTokens();
                    var fresh = announcer.AnnounceListen();
                    return (fresh, RemoteQr.ToBitmap(fresh), password);
                });
        }
    }

    private static long _hotkeySeq;

    private static void DispatchHotkey(MainWindow window, AppHost host, string action)
    {
        if (action == "toggle-script")
        {
            window.ToggleScriptPane();
            return;
        }
        var command = HotkeyCommands.ToCommand(action, host.Bus.Snapshot().Show.Locked);
        if (command is not null)
        {
            host.Bus.Submit(new ClientId("desktop-hotkeys"), Interlocked.Increment(ref _hotkeySeq), command);
        }
    }

    internal static Avalonia.Controls.Window ShowLibraryErrorNotice(Avalonia.Controls.Window owner, string detail)
    {
        var ok = new Avalonia.Controls.Button { Content = "Понятно", Margin = new Avalonia.Thickness(0, 12, 0, 0) };
        var notice = new Avalonia.Controls.Window
        {
            Title = "Библиотека не сохраняется",
            Width = 420,
            SizeToContent = Avalonia.Controls.SizeToContent.Height,
            CanResize = false,
            ShowActivated = false,
            Content = new Avalonia.Controls.StackPanel
            {
                Margin = new Avalonia.Thickness(16),
                Children =
                {
                    new Avalonia.Controls.TextBlock
                    {
                        Text = "Не удалось записать библиотеку: " + detail + "\n\nВоспроизведение продолжается, шоу сохраняется отдельно. Проверьте место на диске.",
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                    },
                    ok,
                },
            },
        };
        AttachToolTipDismiss(notice);
        ok.Click += (_, _) => notice.Close();
        notice.Show(owner);
        return notice;
    }

    private static string DefaultDataDirectory()
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "ARIA");
        Directory.CreateDirectory(directory);
        return directory;
    }
}