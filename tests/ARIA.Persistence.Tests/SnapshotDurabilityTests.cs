namespace Aria.Persistence.Tests;

using System.Collections.Immutable;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Playback;
using Aria.Core.Runtime;
using Aria.Core.State;

public sealed class SnapshotDurabilityTests : IDisposable
{
    private static readonly ClientId Client = new("durability");

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"aria-durable-{Guid.NewGuid():N}");

    public SnapshotDurabilityTests() => Directory.CreateDirectory(_directory);

    private string ShowPath => Path.Combine(_directory, "show.json");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void Save_KeepsPreviousGenerationAsBackup()
    {
        using var store = new JsonSnapshotStore(ShowPath);
        store.Save(Document("first"));
        store.Save(Document("second"));

        Assert.True(File.Exists(ShowPath + ".bak"));
        Assert.Equal("second", store.LoadLatest()!.Projects[0].Name);
    }

    [Fact]
    public void CorruptMainFile_FallsBackToBackup_AndQuarantinesCorruptCopy()
    {
        using var store = new JsonSnapshotStore(ShowPath);
        store.Save(Document("first"));
        store.Save(Document("second"));
        File.WriteAllText(ShowPath, "{ \"Tracks\": [ {\"Id\": ");

        var loaded = store.LoadLatest();

        Assert.NotNull(loaded);
        Assert.Equal("first", loaded.Projects[0].Name);
        var quarantined = Directory.GetFiles(_directory, "show.json.corrupt-*");
        Assert.Single(quarantined);
        Assert.StartsWith("{ \"Tracks\"", File.ReadAllText(quarantined[0]));
    }

    [Fact]
    public void NullCollectionsInJson_DoNotThrow()
    {
        File.WriteAllText(ShowPath, "{\"Tracks\":null,\"Projects\":null,\"Queue\":null}");
        using var store = new JsonSnapshotStore(ShowPath);

        var loaded = store.LoadLatest();

        Assert.NotNull(loaded);
        Assert.Empty(loaded.Tracks);
        Assert.Empty(loaded.Projects);
        Assert.Empty(loaded.Queue);
    }

    [Fact]
    public void MissingMainFile_WithBackup_RestoresBackup()
    {
        using var store = new JsonSnapshotStore(ShowPath);
        store.Save(Document("first"));
        store.Save(Document("second"));
        File.Delete(ShowPath);

        Assert.Equal("first", store.LoadLatest()!.Projects[0].Name);
    }

    [Fact]
    public void Repair_InconsistentDocument_IsAcceptedByRestore()
    {
        var kept = TestFactory.Track("kept");
        var duplicate = kept with { DefaultName = "duplicate" };
        var keptEntry = TestFactory.Entry(kept);
        var dangling = new ProjectEntry(EntryId.New(), new TrackContent(TrackId.New()));
        var project = new Project(ProjectId.New(), "Main", [keptEntry, dangling, keptEntry]);
        var document = new ShowDocument(
            [kept, duplicate],
            [project],
            ProjectId.New(),
            [new QueueItem(dangling.Id, ((TrackContent)dangling.Content).TrackId, "ghost", null), new QueueItem(keptEntry.Id, kept.Id, "ok", null)],
            99,
            TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(-5),
            false,
            [],
            DateTimeOffset.UtcNow);

        var repaired = ShowDocumentRepair.Repair(document);

        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        var rejections = new List<Rejected>();
        bus.Subscribe(e =>
        {
            if (e is Rejected r)
            {
                rejections.Add(r);
            }
        });
        bus.Submit(Client, 1, new RestoreShow(repaired.Tracks, repaired.Projects, repaired.ActiveId, repaired.Queue, repaired.MasterGainDb, repaired.PanicFade, repaired.ClockElapsed, repaired.ClockRunning, repaired.Scripts));

        Assert.Empty(rejections);
        var restored = Assert.Single(bus.Snapshot().Show.Projects);
        Assert.Equal([keptEntry.Id], restored.Entries.Select(e => e.Id));
        Assert.Single(bus.Snapshot().Queue.Items);
    }

    [Fact]
    public void Repair_ConsistentDocument_IsUnchanged()
    {
        var document = Document("same");

        Assert.Same(document, ShowDocumentRepair.Repair(document));
    }

    [Fact]
    public void Autosaver_UnchangedLibrary_IsNotRewrittenOnEveryClockTick()
    {
        using var store = new JsonSnapshotStore(ShowPath);
        var controller = new ShowController(new StubEngine());
        using var bus = new CommandBus(controller, BusMode.Inline);
        var library = new CountingLibraryStore();
        using var autosaver = new ShowAutosaver(bus, store, TimeSpan.FromHours(1), () => controller.Tracks, library);
        var track = TestFactory.Track("tick");
        var project = TestFactory.Project("Main", TestFactory.Entry(track));
        bus.Submit(Client, 1, new LoadShow([track], [project], project.Id));
        bus.Submit(Client, 2, new StartShowClock());

        autosaver.FlushNow();
        for (var seq = 3; seq < 10; seq++)
        {
            bus.Submit(Client, seq, new TickShowClock());
            autosaver.FlushNow();
        }
        Assert.Equal(1, library.Upserts);

        bus.Submit(Client, 20, new RenameProject(project.Id, "Renamed"));
        autosaver.FlushNow();
        Assert.Equal(2, library.Upserts);
    }

    [Fact]
    public void ProjectSettings_RoundTripThroughSnapshot()
    {
        var track = TestFactory.Track("snap");
        var settings = FullSettings();
        var project = TestFactory.Project("Main", TestFactory.Entry(track)) with { Settings = settings };
        var document = new ShowDocument([track], [project], project.Id, [], 0, TimeSpan.FromMilliseconds(100), TimeSpan.Zero, false, [], DateTimeOffset.UtcNow);
        using (var store = new JsonSnapshotStore(ShowPath))
        {
            store.Save(document);
        }

        using (var store = new JsonSnapshotStore(ShowPath))
        {
            var loaded = store.LoadLatest();

            Assert.NotNull(loaded);
            AssertSettingsEqual(settings, Assert.Single(loaded.Projects).Settings);
        }
    }

    [Fact]
    public void ProjectSettings_NullSurvivesAsNull_NotEmpty()
    {
        var track = TestFactory.Track("snap");
        var project = TestFactory.Project("Main", TestFactory.Entry(track));
        Assert.Null(project.Settings);
        var document = new ShowDocument([track], [project], project.Id, [], 0, TimeSpan.FromMilliseconds(100), TimeSpan.Zero, false, [], DateTimeOffset.UtcNow);
        using (var store = new JsonSnapshotStore(ShowPath))
        {
            store.Save(document);
        }

        using (var store = new JsonSnapshotStore(ShowPath))
        {
            Assert.Null(Assert.Single(store.LoadLatest()!.Projects).Settings);
        }
    }

    [Fact]
    public void ProjectSettings_EmptySurvivesAsNonNullThroughSnapshot()
    {
        var track = TestFactory.Track("snap");
        var project = TestFactory.Project("Main", TestFactory.Entry(track)) with { Settings = ProjectSettings.Empty };
        var document = new ShowDocument([track], [project], project.Id, [], 0, TimeSpan.FromMilliseconds(100), TimeSpan.Zero, false, [], DateTimeOffset.UtcNow);
        using (var store = new JsonSnapshotStore(ShowPath))
        {
            store.Save(document);
        }

        using (var store = new JsonSnapshotStore(ShowPath))
        {
            Assert.Equal(ProjectSettings.Empty, Assert.Single(store.LoadLatest()!.Projects).Settings);
        }
    }

    [Fact]
    public void Snapshot_LegacyProjectWithoutSettings_LoadsNullSettings()
    {
        var projectId = Guid.NewGuid();
        var trackId = Guid.NewGuid();
        File.WriteAllText(ShowPath, """
            {"Tracks":[],"Projects":[{"Id":"PROJECT","Name":"Old","Entries":[{"Id":"ENTRY","TrackId":"TRACK","Overrides":null}]}],"Queue":[],"MasterGainDb":0,"PanicFadeTicks":1000000,"ClockElapsedTicks":0,"ClockRunning":false,"Scripts":[],"SavedAt":"2026-09-11T00:00:00Z"}
            """.Replace("PROJECT", projectId.ToString()).Replace("ENTRY", Guid.NewGuid().ToString()).Replace("TRACK", trackId.ToString()));
        using var store = new JsonSnapshotStore(ShowPath);

        var loaded = store.LoadLatest();

        Assert.NotNull(loaded);
        var project = Assert.Single(loaded.Projects);
        Assert.Equal(projectId, project.Id.Value);
        Assert.Null(project.Settings);
        Assert.Equal(trackId, ((TrackContent)Assert.Single(project.Entries).Content).TrackId.Value);
    }

    private static ProjectSettings FullSettings() => new(
        DefaultEndAction: EndAction.Pause,
        SmoothingEnabled: false,
        ManualCrossfade: TimeSpan.FromMilliseconds(111),
        AutoCrossfade: TimeSpan.FromMilliseconds(222),
        StartFade: TimeSpan.FromMilliseconds(333),
        StopFade: TimeSpan.FromMilliseconds(444),
        SeekFade: TimeSpan.FromMilliseconds(555),
        MarkerFade: TimeSpan.FromMilliseconds(666),
        NormalizeEnabled: true,
        NormalizeTargetLufs: -18.5,
        Eq: new AudioEq([.. AudioEq.DefaultFrequencies.Select((f, i) => new EqBand(f, i - 3, 0.7f + i * 0.1f))]),
        GainOffsetDb: -3.5,
        Numbering: NumberingMode.All);

    private static void AssertSettingsEqual(ProjectSettings expected, ProjectSettings? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected.DefaultEndAction, actual.DefaultEndAction);
        Assert.Equal(expected.SmoothingEnabled, actual.SmoothingEnabled);
        Assert.Equal(expected.ManualCrossfade, actual.ManualCrossfade);
        Assert.Equal(expected.AutoCrossfade, actual.AutoCrossfade);
        Assert.Equal(expected.StartFade, actual.StartFade);
        Assert.Equal(expected.StopFade, actual.StopFade);
        Assert.Equal(expected.SeekFade, actual.SeekFade);
        Assert.Equal(expected.MarkerFade, actual.MarkerFade);
        Assert.Equal(expected.NormalizeEnabled, actual.NormalizeEnabled);
        Assert.Equal(expected.NormalizeTargetLufs, actual.NormalizeTargetLufs);
        Assert.Equal(expected.GainOffsetDb, actual.GainOffsetDb);
        Assert.Equal(expected.Numbering, actual.Numbering);
        if (expected.Eq is null)
        {
            Assert.Null(actual.Eq);
            return;
        }
        Assert.NotNull(actual.Eq);
        Assert.Equal(expected.Eq.Bands.Length, actual.Eq.Bands.Length);
        for (var i = 0; i < expected.Eq.Bands.Length; i++)
        {
            Assert.Equal(expected.Eq.Bands[i], actual.Eq.Bands[i]);
        }
    }

    private static ShowDocument Document(string projectName)
    {
        var track = TestFactory.Track(projectName);
        var project = TestFactory.Project(projectName, TestFactory.Entry(track));
        return new ShowDocument([track], [project], project.Id, [], 0, TimeSpan.FromMilliseconds(100), TimeSpan.Zero, false, [], DateTimeOffset.UtcNow);
    }

    private sealed class CountingLibraryStore : ILibraryStore
    {
        public int Upserts { get; private set; }

        public void Upsert(ImmutableArray<Track> tracks, ImmutableArray<Project> projects, NumberingMode globalNumbering = NumberingMode.TracksOnly) => Upserts++;

        public (ImmutableArray<Track> Tracks, ImmutableArray<Project> Projects) Load() => ([], []);

        public void Dispose()
        {
        }
    }

    private sealed class StubEngine : IAudioEngine
    {
        public event Action<StreamEvent>? Events
        {
            add { }
            remove { }
        }

        public StreamHandle StartStream(TrackSource source, StreamOptions options) => new(0);

        public void Transport(StreamHandle handle, TransportCommand command)
        {
        }

        public void SetMix(StreamHandle handle, MixParameters mix)
        {
        }

        public void Seek(StreamHandle handle, TimeSpan position)
        {
        }

        public void SetMasterGain(double gainDb)
        {
        }

        public void SetSmoothing(Smoothing smoothing)
        {
        }

        public void Panic(PanicSpec spec)
        {
        }

        public void DisposeStream(StreamHandle handle)
        {
        }
    }
}
