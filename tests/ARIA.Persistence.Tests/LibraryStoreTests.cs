namespace Aria.Persistence.Tests;

using Aria.Core.Model;

public sealed class LibraryStoreTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"aria-lib-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var file = _path + suffix;
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }

    [Fact]
    public void RoundTrip_PreservesTracksProjectsAndOverrides()
    {
        var marker = new Marker("storm-end", TimeSpan.FromSeconds(90), MarkerAction.Pause, TimeSpan.FromMilliseconds(400));
        var t1 = new Track(
            TrackId.New(), "/audio/one.flac", "one", TimeSpan.FromMinutes(3),
            new TrackDefaults(GainDb: -2, EndAction: EndAction.Pause,
                In: new Fade(TimeSpan.FromMilliseconds(300), FadeCurve.Linear),
                Out: new Fade(TimeSpan.FromSeconds(2), FadeCurve.SCurve),
                Markers: [marker]));
        var t2 = new Track(TrackId.New(), "/audio/two.wav", "two", TimeSpan.FromSeconds(45), new TrackDefaults());
        var overrides = new ProjectOverrides(
            Name: "Буря, акт 2", Color: "amber", Note: "примечание",
            GainDb: -6, EndAction: EndAction.Replay,
            In: new Fade(TimeSpan.FromSeconds(1), FadeCurve.Logarithmic),
            CueIn: TimeSpan.FromSeconds(10), CueOut: TimeSpan.FromMinutes(1));
        var e1 = new ProjectEntry(EntryId.New(), new TrackContent(t1.Id, overrides));
        var e2 = new ProjectEntry(EntryId.New(), new TrackContent(t2.Id));
        var p1 = new Project(ProjectId.New(), "Спектакль", [e1, e2]);
        var p2 = new Project(ProjectId.New(), "Антракт", []);

        using (var store = new SqliteLibraryStore(_path))
        {
            store.Upsert([t1, t2], [p1, p2]);
        }

        using (var store = new SqliteLibraryStore(_path))
        {
            var (tracks, projects) = store.Load();

            Assert.Equal(2, tracks.Length);
            var loaded1 = tracks.Single(t => t.Id == t1.Id);
            Assert.Equal(t1.FilePath, loaded1.FilePath);
            Assert.Equal(t1.DefaultName, loaded1.DefaultName);
            Assert.Equal(t1.Duration, loaded1.Duration);
            Assert.Equal(-2, loaded1.Defaults.GainDb);
            Assert.Equal(EndAction.Pause, loaded1.Defaults.EndAction);
            Assert.Equal(TimeSpan.FromMilliseconds(300), loaded1.Defaults.In!.Duration);
            Assert.Equal(FadeCurve.Linear, loaded1.Defaults.In.Curve);
            Assert.Equal(TimeSpan.FromSeconds(2), loaded1.Defaults.Out!.Duration);
            Assert.Equal(FadeCurve.SCurve, loaded1.Defaults.Out.Curve);
            var loadedMarker = loaded1.Defaults.Markers!.Value.Single();
            Assert.Equal("storm-end", loadedMarker.Name);
            Assert.Equal(TimeSpan.FromSeconds(90), loadedMarker.Position);
            Assert.Equal(MarkerAction.Pause, loadedMarker.Action);
            Assert.Equal(TimeSpan.FromMilliseconds(400), loadedMarker.Fade);

            var t2defaults = tracks.Single(t => t.Id == t2.Id).Defaults;
            Assert.Equal(0, t2defaults.GainDb);
            Assert.Null(t2defaults.Markers);

            Assert.Equal(2, projects.Length);
            Assert.Equal("Спектакль", projects[0].Name);
            Assert.Equal(2, projects[0].Entries.Length);

            var loadedE1 = projects[0].Entries[0];
            Assert.Equal(e1.Id, loadedE1.Id);
            Assert.Equal(t1.Id, ((TrackContent)loadedE1.Content).TrackId);
            var loadedE1Overrides = ((TrackContent)loadedE1.Content).Overrides;
            Assert.NotNull(loadedE1Overrides);
            Assert.Equal("Буря, акт 2", loadedE1Overrides.Name);
            Assert.Equal("amber", loadedE1Overrides.Color);
            Assert.Equal("примечание", loadedE1Overrides.Note);
            Assert.Equal(-6, loadedE1Overrides.GainDb);
            Assert.Equal(EndAction.Replay, loadedE1Overrides.EndAction);
            Assert.Equal(TimeSpan.FromSeconds(1), loadedE1Overrides.In!.Duration);
            Assert.Equal(TimeSpan.FromSeconds(10), loadedE1Overrides.CueIn);
            Assert.Equal(TimeSpan.FromMinutes(1), loadedE1Overrides.CueOut);

            var loadedE2 = projects[0].Entries[1];
            Assert.Equal(e2.Id, loadedE2.Id);
            Assert.Null(((TrackContent)loadedE2.Content).Overrides);

            Assert.Equal("Антракт", projects[1].Name);
            Assert.Empty(projects[1].Entries);
        }
    }

    [Fact]
    public void Upsert_RemovesMissingProjectsAndOrphanEntries()
    {
        var t1 = TestFactory.Track("one");
        var p1 = TestFactory.Project("First", TestFactory.Entry(t1));
        var p2 = TestFactory.Project("Second", TestFactory.Entry(t1));

        using (var store = new SqliteLibraryStore(_path))
        {
            store.Upsert([t1], [p1, p2]);
        }
        using (var store = new SqliteLibraryStore(_path))
        {
            store.Upsert([t1], [p1]);
        }
        using (var store = new SqliteLibraryStore(_path))
        {
            var (_, projects) = store.Load();

            var project = Assert.Single(projects);
            Assert.Equal(p1.Id, project.Id);
            var entry = Assert.Single(project.Entries);
            Assert.Equal(p1.Entries[0].Id, entry.Id);
        }
    }

    [Fact]
    public void Upsert_RemovesMissingTracks()
    {
        var t1 = TestFactory.Track("one");
        var t2 = TestFactory.Track("two");
        var p1 = TestFactory.Project("Main", TestFactory.Entry(t1));

        using (var store = new SqliteLibraryStore(_path))
        {
            store.Upsert([t1, t2], [p1]);
        }
        using (var store = new SqliteLibraryStore(_path))
        {
            store.Upsert([t1], [p1]);
        }
        using (var store = new SqliteLibraryStore(_path))
        {
            var (tracks, _) = store.Load();

            var track = Assert.Single(tracks);
            Assert.Equal(t1.Id, track.Id);
        }
    }

    [Fact]
    public void RoundTrip_PreservesEntryOverridesMarkers()
    {
        var t1 = TestFactory.Track("one");
        var entry = new ProjectEntry(EntryId.New(), new TrackContent(t1.Id, new ProjectOverrides(
            Name: "Буря",
            Markers: [new Marker("гром", TimeSpan.FromSeconds(30), MarkerAction.Pause, TimeSpan.FromMilliseconds(300))])));
        var project = new Project(ProjectId.New(), "Спектакль", [entry]);

        using (var store = new SqliteLibraryStore(_path))
        {
            store.Upsert([t1], [project]);
        }
        using (var store = new SqliteLibraryStore(_path))
        {
            var (_, projects) = store.Load();

            var loaded = Assert.Single(projects).Entries[0];
            var loadedOverrides = ((TrackContent)loaded.Content).Overrides!;
            Assert.Equal("Буря", loadedOverrides.Name);
            var marker = Assert.Single(loadedOverrides.Markers!.Value);
            Assert.Equal("гром", marker.Name);
            Assert.Equal(TimeSpan.FromSeconds(30), marker.Position);
            Assert.Equal(MarkerAction.Pause, marker.Action);
            Assert.Equal(TimeSpan.FromMilliseconds(300), marker.Fade);
        }
    }

    [Fact]
    public void Load_OverridesWithoutMarkers_ReadsMarkersAsNull()
    {
        var t1 = TestFactory.Track("one");
        var entry = new ProjectEntry(EntryId.New(), new TrackContent(t1.Id, new ProjectOverrides(Name: "Без меток")));
        var project = new Project(ProjectId.New(), "Спектакль", [entry]);

        using (var store = new SqliteLibraryStore(_path))
        {
            store.Upsert([t1], [project]);
        }
        using (var store = new SqliteLibraryStore(_path))
        {
            var (_, projects) = store.Load();

            var loaded = Assert.Single(projects).Entries[0];
            Assert.NotNull(((TrackContent)loaded.Content).Overrides);
            Assert.Null(((TrackContent)loaded.Content).Overrides!.Markers);
        }
    }

    [Fact]
    public void Snapshot_RoundTrip_PreservesEntryOverridesMarkers()
    {
        var snapshotPath = Path.Combine(Path.GetTempPath(), $"aria-snap-{Guid.NewGuid():N}.json");
        try
        {
            var t1 = TestFactory.Track("one");
            var entry = new ProjectEntry(EntryId.New(), new TrackContent(t1.Id, new ProjectOverrides(
                Markers: [new Marker("гром", TimeSpan.FromSeconds(30), MarkerAction.Pause, TimeSpan.FromMilliseconds(300))])));
            var project = new Project(ProjectId.New(), "Спектакль", [entry]);
            var document = new ShowDocument(
                [t1], [project], project.Id, [], 0, TimeSpan.FromMilliseconds(100), TimeSpan.Zero, false, [], DateTimeOffset.UtcNow);

            using (var store = new JsonSnapshotStore(snapshotPath))
            {
                store.Save(document);
            }
            using (var store = new JsonSnapshotStore(snapshotPath))
            {
                var loaded = store.LoadLatest();

                Assert.NotNull(loaded);
                var loadedEntry = Assert.Single(Assert.Single(loaded.Projects).Entries);
                var marker = Assert.Single(((TrackContent)loadedEntry.Content).Overrides!.Markers!.Value);
                Assert.Equal("гром", marker.Name);
                Assert.Equal(TimeSpan.FromSeconds(30), marker.Position);
                Assert.Equal(TimeSpan.FromMilliseconds(300), marker.Fade);
            }
        }
        finally
        {
            foreach (var suffix in new[] { "", ".tmp" })
            {
                if (File.Exists(snapshotPath + suffix))
                {
                    File.Delete(snapshotPath + suffix);
                }
            }
        }
    }

    [Fact]
    public void EmptyLibrary_RoundTrips()
    {
        using var store = new SqliteLibraryStore(_path);
        store.Upsert([], []);

        var (tracks, projects) = store.Load();

        Assert.Empty(tracks);
        Assert.Empty(projects);
    }
}
