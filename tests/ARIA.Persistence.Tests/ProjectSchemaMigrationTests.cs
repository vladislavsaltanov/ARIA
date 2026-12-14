namespace Aria.Persistence.Tests;

using System.Text.RegularExpressions;
using Aria.Core.Model;
using Microsoft.Data.Sqlite;

public sealed class ProjectSchemaMigrationTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"aria-lib-mig-{Guid.NewGuid():N}.db");
    private readonly string _snapPath = Path.Combine(Path.GetTempPath(), $"aria-snap-mig-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        foreach (var file in new[] { _dbPath, _dbPath + "-wal", _dbPath + "-shm", _snapPath, _snapPath + ".tmp" })
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }

    [Fact]
    public void Migrate_LegacyProjectTables_PreservesData()
    {
        var track = TestFactory.Track("base");
        var entryId = Guid.NewGuid();
        var projectId = Guid.NewGuid();
        CreateLegacyDatabase(track, entryId, projectId);

        using (var store = new SqliteLibraryStore(_dbPath))
        {
            var (tracks, projects) = store.Load();

            Assert.Equal(track.Id, Assert.Single(tracks).Id);
            var project = Assert.Single(projects);
            Assert.Equal(projectId, project.Id.Value);
            Assert.Equal("Old", project.Name);
            var entry = Assert.Single(project.Entries);
            Assert.Equal(entryId, entry.Id.Value);
            Assert.Equal(track.Id, ((TrackContent)entry.Content).TrackId);
            Assert.Equal("legacy", ((TrackContent)entry.Content).Overrides!.Name);
        }
    }

    [Fact]
    public void Migrate_LegacyTables_RenamedAndIdempotent()
    {
        var track = TestFactory.Track("base");
        CreateLegacyDatabase(track, Guid.NewGuid(), Guid.NewGuid());

        using (var store = new SqliteLibraryStore(_dbPath))
        {
            store.Load();
        }
        Assert.Equal(["project_entries", "projects", "tracks"], TableNames().Order().ToArray());

        using (var store = new SqliteLibraryStore(_dbPath))
        {
            var (tracks, projects) = store.Load();

            Assert.Equal(track.Id, Assert.Single(tracks).Id);
            Assert.Single(projects);
        }
        Assert.Equal(["project_entries", "projects", "tracks"], TableNames().Order().ToArray());
    }

    [Fact]
    public void Save_WritesProjectsPropertyName()
    {
        var track = TestFactory.Track("base");
        var project = TestFactory.Project("Main", TestFactory.Entry(track));
        var document = new ShowDocument([track], [project], project.Id, [], 0, TimeSpan.FromMilliseconds(100), TimeSpan.Zero, false, [], DateTimeOffset.UtcNow);
        using (var store = new JsonSnapshotStore(_snapPath))
        {
            store.Save(document);
        }

        var json = File.ReadAllText(_snapPath);
        Assert.Contains("\"Projects\"", json);
        Assert.DoesNotContain("\"Playlists\"", json);
    }

    [Fact]
    public void Load_LegacyPlaylistsProperty_ReadsProjects()
    {
        var projectId = Guid.NewGuid();
        var trackId = Guid.NewGuid();
        File.WriteAllText(_snapPath, """
            {"Tracks":[],"Playlists":[{"Id":"PROJECT","Name":"Old","Entries":[{"Id":"ENTRY","TrackId":"TRACK","Overrides":null}]}],"Queue":[],"MasterGainDb":0,"PanicFadeTicks":1000000,"ClockElapsedTicks":0,"ClockRunning":false,"Scripts":[],"SavedAt":"2026-09-11T00:00:00Z"}
            """.Replace("PROJECT", projectId.ToString()).Replace("ENTRY", Guid.NewGuid().ToString()).Replace("TRACK", trackId.ToString()));
        using var store = new JsonSnapshotStore(_snapPath);

        var loaded = store.LoadLatest();

        Assert.NotNull(loaded);
        var project = Assert.Single(loaded.Projects);
        Assert.Equal(projectId, project.Id.Value);
        Assert.Equal("Old", project.Name);
        Assert.Equal(trackId, ((TrackContent)Assert.Single(project.Entries).Content).TrackId.Value);
    }

    [Fact]
    public void LegacyDbWithoutProjectsSettingsColumn_LoadsProjectsWithNullSettings()
    {
        var track = TestFactory.Track("base");
        var entryId = Guid.NewGuid();
        var projectId = Guid.NewGuid();
        CreateOldShapeProjectsDatabase(track, entryId, projectId);

        using (var store = new SqliteLibraryStore(_dbPath))
        {
            var (tracks, projects) = store.Load();

            Assert.Equal(track.Id, Assert.Single(tracks).Id);
            var project = Assert.Single(projects);
            Assert.Equal(projectId, project.Id.Value);
            Assert.Equal("Old", project.Name);
            Assert.Null(project.Settings);
            var entry = Assert.Single(project.Entries);
            Assert.Equal(entryId, entry.Id.Value);
            Assert.Equal(track.Id, ((TrackContent)entry.Content).TrackId);
            Assert.Equal("legacy", ((TrackContent)entry.Content).Overrides!.Name);
        }

        using (var store = new SqliteLibraryStore(_dbPath))
        {
            Assert.Null(Assert.Single(store.Load().Projects).Settings);
        }
    }

    [Fact]
    public void ProjectSettings_RoundTripsThroughLibrary()
    {
        var track = TestFactory.Track("base");
        var settings = FullSettings();
        var project = TestFactory.Project("Main", TestFactory.Entry(track)) with { Settings = settings };
        using (var store = new SqliteLibraryStore(_dbPath))
        {
            store.Upsert([track], [project]);
        }

        using (var store = new SqliteLibraryStore(_dbPath))
        {
            var loaded = Assert.Single(store.Load().Projects);

            AssertSettingsEqual(settings, loaded.Settings);
        }
    }

    [Fact]
    public void ProjectSettings_NullEqBands_LoadsAsFlat()
    {
        var eq = LoadedEqAfterCorruptingBands("\"Bands\":null");

        Assert.NotNull(eq);
        for (var i = 0; i < AudioEq.Flat.Bands.Length; i++)
        {
            Assert.Equal(AudioEq.Flat.Bands[i], eq.Bands[i]);
        }
    }

    [Fact]
    public void ProjectSettings_NullEqBandElements_LoadAsFlat()
    {
        var eq = LoadedEqAfterCorruptingBands("\"Bands\":[null,null,null,null,null,null,null]");

        Assert.NotNull(eq);
        for (var i = 0; i < AudioEq.Flat.Bands.Length; i++)
        {
            Assert.Equal(AudioEq.Flat.Bands[i], eq.Bands[i]);
        }
    }

    private AudioEq? LoadedEqAfterCorruptingBands(string bandsJson)
    {
        var track = TestFactory.Track("base");
        var project = TestFactory.Project("Main", TestFactory.Entry(track)) with { Settings = FullSettings() };
        using (var store = new SqliteLibraryStore(_dbPath))
        {
            store.Upsert([track], [project]);
        }
        using (var connection = new SqliteConnection($"Data Source={_dbPath};Pooling=false"))
        {
            connection.Open();
            string settings;
            using (var read = connection.CreateCommand())
            {
                read.CommandText = "SELECT settings FROM projects";
                settings = (string)read.ExecuteScalar()!;
            }
            var corrupted = Regex.Replace(settings, "\"Bands\":\\[[^\\]]*\\]", bandsJson);
            Assert.NotEqual(settings, corrupted);
            using var update = connection.CreateCommand();
            update.CommandText = "UPDATE projects SET settings = $settings";
            update.Parameters.AddWithValue("$settings", corrupted);
            update.ExecuteNonQuery();
        }
        using var reloaded = new SqliteLibraryStore(_dbPath);
        return Assert.Single(reloaded.Load().Projects).Settings?.Eq;
    }

    [Fact]
    public void ProjectSettings_NullSurvivesAsNullInLibrary()
    {
        var track = TestFactory.Track("base");
        var project = TestFactory.Project("Main", TestFactory.Entry(track));
        Assert.Null(project.Settings);
        using (var store = new SqliteLibraryStore(_dbPath))
        {
            store.Upsert([track], [project]);
        }

        using (var store = new SqliteLibraryStore(_dbPath))
        {
            Assert.Null(Assert.Single(store.Load().Projects).Settings);
        }
    }

    [Fact]
    public void ProjectSettings_EmptySurvivesAsNonNullInLibrary()
    {
        var track = TestFactory.Track("base");
        var project = TestFactory.Project("Main", TestFactory.Entry(track)) with { Settings = ProjectSettings.Empty };
        using (var store = new SqliteLibraryStore(_dbPath))
        {
            store.Upsert([track], [project]);
        }

        using (var store = new SqliteLibraryStore(_dbPath))
        {
            Assert.Equal(ProjectSettings.Empty, Assert.Single(store.Load().Projects).Settings);
        }
    }

    [Theory]
    [InlineData("{\"CountNotesInNumbering\":true}", NumberingMode.All)]
    [InlineData("{\"CountNotesInNumbering\":false}", null)]
    [InlineData("{\"Numbering\":\"Off\",\"CountNotesInNumbering\":true}", NumberingMode.Off)]
    [InlineData("{\"Numbering\":\"TracksOnly\"}", NumberingMode.TracksOnly)]
    [InlineData("{\"Numbering\":null,\"CountNotesInNumbering\":true}", null)]
    public void ProjectSettings_LegacyNumberingJson_Loads(string settingsJson, NumberingMode? expected)
    {
        var track = TestFactory.Track("base");
        var project = TestFactory.Project("Main", TestFactory.Entry(track));
        using (var store = new SqliteLibraryStore(_dbPath))
        {
            store.Upsert([track], [project]);
        }
        using (var connection = new SqliteConnection($"Data Source={_dbPath};Pooling=false"))
        {
            connection.Open();
            using var update = connection.CreateCommand();
            update.CommandText = "UPDATE projects SET settings = $settings";
            update.Parameters.AddWithValue("$settings", settingsJson);
            update.ExecuteNonQuery();
        }

        using var reloaded = new SqliteLibraryStore(_dbPath);

        Assert.Equal(expected, Assert.Single(reloaded.Load().Projects).Settings!.Numbering);
    }

    [Fact]
    public void Snapshot_LegacyGlobalWithoutNumbering_LoadsTracksOnly()
    {
        var track = TestFactory.Track("base");
        var project = TestFactory.Project("Main", TestFactory.Entry(track));
        var document = new ShowDocument([track], [project], project.Id, [], 0, TimeSpan.Zero, TimeSpan.Zero, false, [], DateTimeOffset.UtcNow, GlobalAudioSettings.Default with { Numbering = NumberingMode.Off });
        using (var store = new JsonSnapshotStore(_snapPath))
        {
            store.Save(document);
        }
        var json = File.ReadAllText(_snapPath);
        Assert.Contains("\"Numbering\":\"Off\"", json);
        File.WriteAllText(_snapPath, json.Replace(",\"Numbering\":\"Off\"", string.Empty));

        using var reloaded = new JsonSnapshotStore(_snapPath);

        Assert.Equal(NumberingMode.TracksOnly, reloaded.LoadLatest()!.EffectiveGlobal.Numbering);
    }

    [Theory]
    [InlineData(null, NumberingMode.All, true)]
    [InlineData(null, NumberingMode.TracksOnly, false)]
    [InlineData(null, NumberingMode.Off, false)]
    [InlineData(NumberingMode.All, NumberingMode.Off, true)]
    [InlineData(NumberingMode.Off, NumberingMode.All, false)]
    public void LibraryUpsert_LegacyBool_IsEffectiveNumbering(NumberingMode? projectMode, NumberingMode globalMode, bool expectedLegacy)
    {
        var track = TestFactory.Track("base");
        var project = TestFactory.Project("Main", TestFactory.Entry(track)) with { Settings = new ProjectSettings(Numbering: projectMode) };
        using (var store = new SqliteLibraryStore(_dbPath))
        {
            store.Upsert([track], [project], globalMode);
        }

        string settingsJson;
        using (var connection = new SqliteConnection($"Data Source={_dbPath};Pooling=false"))
        {
            connection.Open();
            using var read = connection.CreateCommand();
            read.CommandText = "SELECT settings FROM projects";
            settingsJson = (string)read.ExecuteScalar()!;
        }

        Assert.Contains($"\"CountNotesInNumbering\":{(expectedLegacy ? "true" : "false")}", settingsJson);
        using var reloaded = new SqliteLibraryStore(_dbPath);
        Assert.Equal(projectMode, Assert.Single(reloaded.Load().Projects).Settings!.Numbering);
    }

    [Fact]
    public void SnapshotSave_LegacyBool_IsEffectiveNumbering_ForInheritingProject()
    {
        var track = TestFactory.Track("base");
        var project = TestFactory.Project("Main", TestFactory.Entry(track)) with { Settings = new ProjectSettings() };
        var document = new ShowDocument([track], [project], project.Id, [], 0, TimeSpan.Zero, TimeSpan.Zero, false, [], DateTimeOffset.UtcNow, GlobalAudioSettings.Default with { Numbering = NumberingMode.All });
        using (var store = new JsonSnapshotStore(_snapPath))
        {
            store.Save(document);
        }

        var json = File.ReadAllText(_snapPath);

        Assert.Contains("\"CountNotesInNumbering\":true", json);
        Assert.Contains("\"Numbering\":null", json);
        using var reloaded = new JsonSnapshotStore(_snapPath);
        var loaded = reloaded.LoadLatest()!;
        Assert.Equal(NumberingMode.All, loaded.EffectiveGlobal.Numbering);
        Assert.Null(Assert.Single(loaded.Projects).Settings!.Numbering);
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

    private void CreateOldShapeProjectsDatabase(Track track, Guid entryId, Guid projectId)
    {
        using var connection = new SqliteConnection($"Data Source={_dbPath};Pooling=false");
        connection.Open();
        Execute(connection, """
            CREATE TABLE tracks(
                id TEXT PRIMARY KEY,
                file_path TEXT NOT NULL,
                default_name TEXT NOT NULL,
                duration_ticks INTEGER NOT NULL,
                gain_db REAL NOT NULL,
                end_action INTEGER NOT NULL,
                fade_in_ticks INTEGER,
                fade_in_curve INTEGER,
                fade_out_ticks INTEGER,
                fade_out_curve INTEGER,
                markers_json TEXT,
                audio_json TEXT)
            """);
        Execute(connection, """
            CREATE TABLE projects(
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                position INTEGER NOT NULL)
            """);
        Execute(connection, """
            CREATE TABLE project_entries(
                id TEXT PRIMARY KEY,
                project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
                track_id TEXT,
                position INTEGER NOT NULL,
                overrides_json TEXT,
                text TEXT)
            """);
        Execute(connection, "INSERT INTO tracks(id, file_path, default_name, duration_ticks, gain_db, end_action) " +
            $"VALUES('{track.Id.Value}', '{track.FilePath}', '{track.DefaultName}', {track.Duration.Ticks}, 0, 0)");
        Execute(connection, $"INSERT INTO projects(id, name, position) VALUES('{projectId}', 'Old', 0)");
        Execute(connection, "INSERT INTO project_entries(id, project_id, track_id, position, overrides_json) " +
            $"VALUES('{entryId}', '{projectId}', '{track.Id.Value}', 0, '{{\"Name\":\"legacy\"}}')");
    }

    private void CreateLegacyDatabase(Track track, Guid entryId, Guid projectId)
    {
        using var connection = new SqliteConnection($"Data Source={_dbPath};Pooling=false");
        connection.Open();
        Execute(connection, """
            CREATE TABLE tracks(
                id TEXT PRIMARY KEY,
                file_path TEXT NOT NULL,
                default_name TEXT NOT NULL,
                duration_ticks INTEGER NOT NULL,
                gain_db REAL NOT NULL,
                end_action INTEGER NOT NULL,
                fade_in_ticks INTEGER,
                fade_in_curve INTEGER,
                fade_out_ticks INTEGER,
                fade_out_curve INTEGER,
                markers_json TEXT,
                audio_json TEXT)
            """);
        Execute(connection, """
            CREATE TABLE playlists(
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                position INTEGER NOT NULL)
            """);
        Execute(connection, """
            CREATE TABLE playlist_entries(
                id TEXT PRIMARY KEY,
                playlist_id TEXT NOT NULL REFERENCES playlists(id) ON DELETE CASCADE,
                track_id TEXT NOT NULL,
                position INTEGER NOT NULL,
                overrides_json TEXT)
            """);
        Execute(connection, "INSERT INTO tracks(id, file_path, default_name, duration_ticks, gain_db, end_action) " +
            $"VALUES('{track.Id.Value}', '{track.FilePath}', '{track.DefaultName}', {track.Duration.Ticks}, 0, 0)");
        Execute(connection, $"INSERT INTO playlists(id, name, position) VALUES('{projectId}', 'Old', 0)");
        Execute(connection, "INSERT INTO playlist_entries(id, playlist_id, track_id, position, overrides_json) " +
            $"VALUES('{entryId}', '{projectId}', '{track.Id.Value}', 0, '{{\"Name\":\"legacy\"}}')");
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private List<string> TableNames()
    {
        using var connection = new SqliteConnection($"Data Source={_dbPath};Pooling=false");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'";
        using var reader = command.ExecuteReader();
        var names = new List<string>();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }
        return names;
    }
}
