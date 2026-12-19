namespace Aria.App.Tests;

using Aria.App.Services;
using Aria.App.ViewModels;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Playback;
using Aria.Core.Runtime;
using Aria.Core.State;
using Avalonia.Media;

public sealed class TransportViewModelTests
{
    private static readonly Track TestTrack = new(
        TrackId.New(), "/audio/test.flac", "test", TimeSpan.FromMinutes(3), new TrackDefaults());

    [Theory]
    [InlineData(0.2, 0.8)]
    [InlineData(0.0, 1.0)]
    public void SmoothLevel_Attack_IsInstant(double shown, double target)
    {
        Assert.Equal(target, TransportViewModel.SmoothLevel(shown, target, 33.0, 250, true));
    }

    [Fact]
    public void SmoothLevel_Release_GlidesTowardTarget()
    {
        var once = TransportViewModel.SmoothLevel(0.8, 0.2, 33.0, 250, true);

        Assert.True(once < 0.8 && once > 0.2);

        var converged = 0.8;
        for (var step = 0; step < 100; step++)
        {
            converged = TransportViewModel.SmoothLevel(converged, 0.2, 33.0, 250, true);
        }

        Assert.Equal(0.2, converged, 3);
    }

    [Fact]
    public void SmoothLevel_Disabled_PassesThrough()
    {
        Assert.Equal(0.2, TransportViewModel.SmoothLevel(0.8, 0.2, 33.0, 250, false));
        Assert.Equal(0.2, TransportViewModel.SmoothLevel(0.8, 0.2, 33.0, 0, true));
    }

    [Fact]
    public void PlayCommand_SubmitsThroughBus()
    {
        var engine = new StubEngine();
        using var bus = new CommandBus(new ShowController(engine), BusMode.Inline);
        var project = new Project(ProjectId.New(), "Main", [new ProjectEntry(EntryId.New(), new TrackContent(TestTrack.Id))]);
        bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack], [project], project.Id));
        using var vm = new TransportViewModel(bus);

        vm.PlayCommand.Execute(null);

        Assert.Equal(TransportStatus.Playing, bus.Snapshot().Transport.Status);
        Assert.Equal("PLAY", vm.StatusText);
        Assert.Equal("test", vm.DisplayName);

    }

    [Fact]
    public void SetMarkerFade_UpdatesMarker_AndNullInherits()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        var marker = new Marker("m", TimeSpan.FromSeconds(30), MarkerAction.Pause);
        var track = new Track(TrackId.New(), "/audio/test.flac", "test", TimeSpan.FromMinutes(3), new TrackDefaults(Markers: [marker]));
        var project = new Project(ProjectId.New(), "Main", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))]);
        bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
        using var vm = new TransportViewModel(bus);
        vm.PlayCommand.Execute(null);

        vm.SetMarkerFade(marker, TimeSpan.FromMilliseconds(400));

        Assert.Equal(TimeSpan.FromMilliseconds(400), bus.Snapshot().Transport.Current!.Markers.Single().Fade);

        vm.SetMarkerFade(marker, null);

        Assert.Null(bus.Snapshot().Transport.Current!.Markers.Single().Fade);
    }

    [Fact]
    public void TransportDelta_UpdatesStatusAndNames()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        using var vm = new TransportViewModel(bus);

        vm.PanicCommand.Execute(null);

        Assert.True(vm.Panicked);
        Assert.Equal("PANIC", vm.StatusText);
    }

    [Theory]
    [InlineData("locked", "Управление заблокировано — снимите блокировку")]
    [InlineData("panicked", "После PANIC нажмите Play")]
    [InlineData("superseded-by-panic", "Команда отменена: сработал PANIC")]
    [InlineData("internal-error", "Внутренняя ошибка команды — смотрите лог")]
    [InlineData("nothing-to-play", "Нечего играть: плейлист пуст")]
    [InlineData("something-new", "Команда отклонена")]
    public void RejectNoticeText_MapsReasonsToHumanMessages(string reason, string expected) =>
        Assert.Equal(expected, TransportViewModel.RejectNoticeText(reason));

    [Fact]
    public void Rejected_Locked_ShowsNotice()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        using var vm = new TransportViewModel(bus);
        bus.Submit(new ClientId("desktop-playlists"), 1, new SetLocked(true));

        vm.PlayCommand.Execute(null);

        Assert.Equal("Управление заблокировано — снимите блокировку", vm.RejectNotice);
    }

    [Fact]
    public void Rejected_Panicked_ShowsPlayHint()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        using var vm = new TransportViewModel(bus);
        vm.PanicCommand.Execute(null);

        vm.NextCommand.Execute(null);

        Assert.Equal("После PANIC нажмите Play", vm.RejectNotice);
    }

    [Fact]
    public void Rejected_RemoteClient_DoesNotShowNotice()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        using var vm = new TransportViewModel(bus);
        bus.Submit(new ClientId("setup"), 1, new SetLocked(true));

        bus.Submit(new ClientId("pult-abc123"), 1, new Play());

        Assert.Equal(string.Empty, vm.RejectNotice);
    }

    [Fact]
    public async Task RejectedNotice_ClearsAfterTtl()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        using var vm = new TransportViewModel(bus, rejectNoticeTtl: TimeSpan.FromMilliseconds(30));
        bus.Submit(new ClientId("setup"), 1, new SetLocked(true));
        vm.PlayCommand.Execute(null);
        Assert.NotEqual(string.Empty, vm.RejectNotice);

        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (vm.RejectNotice != string.Empty && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.Equal(string.Empty, vm.RejectNotice);
    }

    [Fact]
    public void Lock_ToggleLock_DispatchesShowCommand_ButtonsStayEnabled()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        using var vm = new TransportViewModel(bus);

        Assert.False(vm.Locked);
        Assert.True(vm.PlayCommand.CanExecute(null));

        vm.ToggleLock();

        Assert.True(vm.Locked);
        Assert.True(vm.PlayCommand.CanExecute(null));
        Assert.True(vm.PanicCommand.CanExecute(null));
    }

    [Fact]
    public void Lock_KeepsStatusText()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        using var vm = new TransportViewModel(bus);
        vm.PlayCommand.Execute(null);

        var status = vm.StatusText;
        vm.ToggleLock();

        Assert.True(vm.Locked);
        Assert.Equal(status, vm.StatusText);
    }

    [Fact]
    public void MonitorPublish_UpdatesRemaining()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        var monitor = new PlaybackMonitor();
        using var vm = new TransportViewModel(bus, monitor);
        var deck = new DeckContent(null, TestTrack.Id, "test", null, EndAction.Pause, TimeSpan.FromSeconds(90), TimeSpan.Zero);

        monitor.Bind(new StreamHandle(1), deck);
        monitor.Publish(new StreamHandle(1), TimeSpan.FromSeconds(30));

        Assert.Equal("01:00", vm.Remaining);
    }

    [Fact]
    public void MonitorUnbind_ResetsToPlaceholder()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        var monitor = new PlaybackMonitor();
        using var vm = new TransportViewModel(bus, monitor);
        var deck = new DeckContent(null, TestTrack.Id, "test", null, EndAction.Pause, TimeSpan.FromSeconds(90), TimeSpan.Zero);

        monitor.Bind(new StreamHandle(1), deck);
        monitor.Publish(new StreamHandle(1), TimeSpan.FromSeconds(30));
        monitor.Unbind(new StreamHandle(1));

        Assert.Equal("--:--", vm.Remaining);
    }

    [Fact]
    public void VolumePercent_RoundTrips_WithBus()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        using var vm = new TransportViewModel(bus);

        bus.Submit(new ClientId("setup"), 1, new SetMasterGain(-6));

        Assert.Equal(70.79, vm.VolumePercent, 2);
        Assert.Equal("Громкость — -6.0 дБ", vm.VolumeDbText);

        vm.VolumePercent = 50;

        Assert.Equal(-12.04, bus.Snapshot().Mixer.MasterGainDb, 2);
    }

    [Fact]
    public void ToggleMute_FlipsMixerMuted()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        using var vm = new TransportViewModel(bus);

        vm.ToggleMuteCommand.Execute(null);

        Assert.True(vm.Muted);
        Assert.True(bus.Snapshot().Mixer.Muted);

        vm.ToggleMuteCommand.Execute(null);

        Assert.False(vm.Muted);
    }

    [Fact]
    public void Lufs_PublishesTextLevelAndHot()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        var meters = new MeterMonitor();
        using var vm = new TransportViewModel(bus, null, null, meters);

        Assert.Equal("—", vm.LufsText);

        meters.Publish(-13.5);

        Assert.Equal("-13.5", vm.LufsText);
        Assert.Equal(0.775, vm.LufsLevel, 3);
        Assert.False(vm.LufsHot);

        meters.Publish(-3.0);

        Assert.True(vm.LufsHot);
    }

    [Fact]
    public void Lufs_AtFloor_ShowsDash()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        var meters = new MeterMonitor();
        using var vm = new TransportViewModel(bus, null, null, meters);

        meters.Publish(-70.0);

        Assert.Equal("—", vm.LufsText);
        Assert.Equal(0, vm.LufsLevel);
    }

    [Fact]
    public void Levels_PublishChannelPeaksAndClip()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        var meters = new MeterMonitor();
        using var vm = new TransportViewModel(bus, null, null, meters);

        Assert.Equal(0, vm.LevelLeft);
        Assert.Equal(0, vm.LevelRight);
        Assert.False(vm.LevelHot);

        meters.Publish(-20.0, 0.8f, 0.3f);

        Assert.Equal(0.8, vm.LevelLeft, 3);
        Assert.Equal(0.3, vm.LevelRight, 3);
        Assert.False(vm.LevelHot);

        Assert.Equal("#FFEEEEEC", ((SolidColorBrush)vm.LevelBarBrush).Color.ToString(), StringComparer.OrdinalIgnoreCase);

        meters.Publish(-20.0, 0.5f, 1.0f);

        Assert.True(vm.LevelHot);
        Assert.Equal("#FFFF6161", ((SolidColorBrush)vm.LevelBarBrush).Color.ToString(), StringComparer.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(-30.0, "#FFEEEEEC")]
    [InlineData(-15.0, "#FF7BCB8C")]
    [InlineData(-12.0, "#FF7BCB8C")]
    [InlineData(-9.0, "#FFF2A93B")]
    [InlineData(-7.0, "#FFF2A93B")]
    [InlineData(-5.0, "#FFFF6161")]
    [InlineData(-1.0, "#FFFF6161")]
    public void Lufs_Zones_PaintBar(double lufs, string expected)
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        var meters = new MeterMonitor();
        using var vm = new TransportViewModel(bus, null, null, meters);

        meters.Publish(lufs);

        Assert.Equal(expected, ((SolidColorBrush)vm.LufsBarBrush).Color.ToString(), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Lufs_CustomZones_FromMixer()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        var meters = new MeterMonitor();
        using var vm = new TransportViewModel(bus, null, null, meters);
        bus.Submit(new ClientId("setup"), 2, new SetGlobalAudio(GlobalAudioSettings.Default with { MeterZones = new LufsMeterZones(-10.0, -5.0, -2.0) }));

        meters.Publish(-13.5);

        Assert.False(vm.LufsHot);
        Assert.Equal("#FFEEEEEC", ((SolidColorBrush)vm.LufsBarBrush).Color.ToString(), StringComparer.OrdinalIgnoreCase);

        meters.Publish(-7.0);

        Assert.Equal("#FF7BCB8C", ((SolidColorBrush)vm.LufsBarBrush).Color.ToString(), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Lufs_Panicked_ShowsDash()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        var meters = new MeterMonitor();
        using var vm = new TransportViewModel(bus, null, null, meters);
        meters.Publish(-14.2);

        vm.PanicCommand.Execute(null);

        Assert.Equal("—", vm.LufsText);
        Assert.Equal(0, vm.LufsLevel);
    }

    [Fact]
    public void ShowClock_Ticks_UpdateText()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        using var vm = new TransportViewModel(bus);
        var project = new Project(ProjectId.New(), "Main", [new ProjectEntry(EntryId.New(), new TrackContent(TestTrack.Id))]);
        bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack], [project], project.Id));
        bus.Submit(new ClientId("setup"), 2, new Play());

        Assert.Equal("00:00:00", vm.ShowClockText);

        bus.Submit(new ClientId("setup"), 3, new StartShowClock());
        bus.Submit(new ClientId("setup"), 4, new TickShowClock());

        Assert.Equal("00:00:01", vm.ShowClockText);
    }

    [Fact]
    public void ClockCommands_DriveShowClock()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        using var vm = new TransportViewModel(bus);
        var project = new Project(ProjectId.New(), "Main", [new ProjectEntry(EntryId.New(), new TrackContent(TestTrack.Id))]);
        bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack], [project], project.Id));

        Assert.False(vm.ClockRunning);

        vm.StartClockCommand.Execute(null);

        Assert.True(vm.ClockRunning);
        Assert.True(bus.Snapshot().Show.Clock.Running);

        vm.PauseClockCommand.Execute(null);

        Assert.False(vm.ClockRunning);
        Assert.False(bus.Snapshot().Show.Clock.Running);

        bus.Submit(new ClientId("setup"), 2, new StartShowClock());
        bus.Submit(new ClientId("setup"), 3, new TickShowClock());
        vm.ResetClockCommand.Execute(null);

        Assert.False(vm.ClockRunning);
        Assert.Equal("00:00:00", vm.ShowClockText);
    }

    [Fact]
    public void TogglePlayPause_DispatchesByState()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        using var vm = new TransportViewModel(bus);
        var project = new Project(ProjectId.New(), "Main", [new ProjectEntry(EntryId.New(), new TrackContent(TestTrack.Id))]);
        bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack], [project], project.Id));

        vm.TogglePlayPauseCommand.Execute(null);

        Assert.True(vm.IsPlaying);
        Assert.Equal(TransportStatus.Playing, bus.Snapshot().Transport.Status);

        vm.TogglePlayPauseCommand.Execute(null);

        Assert.False(vm.IsPlaying);
        Assert.Equal(TransportStatus.Paused, bus.Snapshot().Transport.Status);
    }

    [Fact]
    public void NextLine_ShowsNextName()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        using var vm = new TransportViewModel(bus);
        var second = new Track(TrackId.New(), "/audio/two.flac", "two", TimeSpan.FromMinutes(3), new TrackDefaults());
        var project = new Project(ProjectId.New(), "Main", [new ProjectEntry(EntryId.New(), new TrackContent(TestTrack.Id)), new ProjectEntry(EntryId.New(), new TrackContent(second.Id))]);
        bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack, second], [project], project.Id));

        vm.PlayCommand.Execute(null);

        Assert.Equal("Далее: two", vm.NextLine);
    }

    [Fact]
    public void VolumePercent_SnapsNearHundred_AndShowsPercentLabel()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        using var vm = new TransportViewModel(bus);

        vm.VolumePercent = 98.7;

        Assert.Equal(100, vm.VolumePercent);
        Assert.Equal("100%", vm.VolumePercentText);
        Assert.InRange(bus.Snapshot().Mixer.MasterGainDb, -0.1, 0.1);
    }

    [Fact]
    public void VolumePercent_HalfGivesAudibleLevel()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        using var vm = new TransportViewModel(bus);

        vm.VolumePercent = 50;

        Assert.InRange(bus.Snapshot().Mixer.MasterGainDb, -13.0, -11.0);
    }

    [Fact]
    public void VolumePercent_EndpointsMapToFloorAndCeiling()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        using var vm = new TransportViewModel(bus);

        vm.VolumePercent = 100;
        Assert.InRange(bus.Snapshot().Mixer.MasterGainDb, -0.1, 0.1);

        vm.VolumePercent = 125;
        Assert.InRange(bus.Snapshot().Mixer.MasterGainDb, 3.7, 4.0);

        vm.VolumePercent = 0;
        Assert.InRange(bus.Snapshot().Mixer.MasterGainDb, -80.1, -79.9);
    }

    [Fact]
    public void VolumePercent_LowerQuarterStaysAudible()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        using var vm = new TransportViewModel(bus);

        vm.VolumePercent = 25;

        Assert.InRange(bus.Snapshot().Mixer.MasterGainDb, -25.0, -23.0);
    }

    [Fact]
    public void DisplayName_TruncatesLongNames_ToHundredChars()
    {
        var longName = new string('н', 140);
        var longTrack = new Track(TrackId.New(), "/audio/long.flac", longName, TimeSpan.FromMinutes(3), new TrackDefaults());
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        var project = new Project(ProjectId.New(), "Main", [new ProjectEntry(EntryId.New(), new TrackContent(longTrack.Id))]);
        bus.Submit(new ClientId("setup"), 1, new LoadShow([longTrack], [project], project.Id));
        using var vm = new TransportViewModel(bus);

        vm.PlayCommand.Execute(null);

        Assert.Equal(101, vm.DisplayName.Length);
        Assert.Equal(longName[..100] + "…", vm.DisplayName);
    }

    [Fact]
    public void NextLine_TruncatesLongNames_ToHundredChars()
    {
        var longName = new string('т', 140);
        var first = new Track(TrackId.New(), "/audio/one.flac", "one", TimeSpan.FromMinutes(3), new TrackDefaults());
        var second = new Track(TrackId.New(), "/audio/two.flac", longName, TimeSpan.FromMinutes(3), new TrackDefaults());
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        var project = new Project(ProjectId.New(), "Main", [new ProjectEntry(EntryId.New(), new TrackContent(first.Id)), new ProjectEntry(EntryId.New(), new TrackContent(second.Id))]);
        bus.Submit(new ClientId("setup"), 1, new LoadShow([first, second], [project], project.Id));
        using var vm = new TransportViewModel(bus);

        vm.PlayCommand.Execute(null);

        Assert.Equal(101, vm.NextLine.Length);
        Assert.EndsWith("…", vm.NextLine);
    }

    [Fact]
    public void RowSettings_UseFileName_SwitchesHeaderDisplay()
    {
        var tagged = new Track(TrackId.New(), "/audio/rain.flac", "Осенний дождь", TimeSpan.FromMinutes(3), new TrackDefaults());
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        var project = new Project(ProjectId.New(), "Main", [new ProjectEntry(EntryId.New(), new TrackContent(tagged.Id))]);
        bus.Submit(new ClientId("setup"), 1, new LoadShow([tagged], [project], project.Id));
        using var vm = new TransportViewModel(bus, trackSource: () => [tagged]);

        vm.PlayCommand.Execute(null);

        Assert.Equal("Осенний дождь", vm.DisplayName);

        vm.UpdateRowSettings(new AppSettings(true, "{name}", Smoothing.Default));

        Assert.Equal("rain.flac", vm.DisplayName);

        vm.UpdateRowSettings(AppSettings.Default);

        Assert.Equal("Осенний дождь", vm.DisplayName);
    }

    [Fact]
    public void SetMarkerAction_UpdatesMarkerThroughBus()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        var track = new Track(TrackId.New(), "/audio/marks.flac", "marks", TimeSpan.FromMinutes(3), new TrackDefaults());
        var project = new Project(ProjectId.New(), "Main", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))]);
        bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
        using var vm = new TransportViewModel(bus);
        vm.PlayCommand.Execute(null);

        vm.PlaceMarker(TimeSpan.FromSeconds(10), "привал");
        var marker = Assert.Single(vm.Markers);
        Assert.Equal(MarkerAction.None, marker.Action);

        vm.SetMarkerAction(marker, MarkerAction.RepeatFromPrevious);

        Assert.Equal(MarkerAction.RepeatFromPrevious, Assert.Single(vm.Markers).Action);
    }
}
