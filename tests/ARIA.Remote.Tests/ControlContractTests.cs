namespace Aria.Remote.Tests;

using System.Collections.Immutable;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Playback;
using Aria.Core.Runtime;
using Aria.Core.State;

public sealed class ControlContractTests : IAsyncLifetime
{
    private static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(5);

    private static readonly TrackId SongId = new(Guid.Parse("11111111-1111-1111-1111-111111111111"));
    private static readonly TrackId BackingId = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));
    private static readonly TrackId NextId = new(Guid.Parse("33333333-3333-3333-3333-333333333333"));
    private static readonly TrackId FaultedId = new(Guid.Parse("44444444-4444-4444-4444-444444444444"));
    private static readonly TrackId FaultedSecondId = new(Guid.Parse("55555555-5555-5555-5555-555555555555"));
    private static readonly ProjectId ProjectIdValue = new(Guid.Parse("66666666-6666-6666-6666-666666666666"));
    private static readonly ProjectId SecondProjectIdValue = new(Guid.Parse("12121212-1212-1212-1212-121212121212"));
    private static readonly EntryId FirstEntryId = new(Guid.Parse("77777777-7777-7777-7777-777777777777"));
    private static readonly EntryId SecondEntryId = new(Guid.Parse("88888888-8888-8888-8888-888888888888"));
    private static readonly EntryId NoteEntryId = new(Guid.Parse("99999999-9999-9999-9999-999999999999"));
    private static readonly ScriptId EveningScriptId = new(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));
    private static readonly ScriptId MorningScriptId = new(Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"));
    private static readonly ScriptLineId FirstLineId = new(Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"));
    private static readonly ScriptLineId SecondLineId = new(Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"));
    private static readonly ScriptLineId ThirdLineId = new(Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee"));

    private readonly string _authPath = Path.Combine(Path.GetTempPath(), $"aria-auth-{Guid.NewGuid():N}.json");
    private readonly HttpClient _http = new();
    private readonly List<TestClient> _clients = [];
    private readonly PlaybackMonitor _monitor = new();
    private readonly MeterMonitor _meters = new();
    private FakeBus _bus = null!;
    private RemoteHost _host = null!;
    private RemoteCredentials _pair = null!;

    public async Task InitializeAsync()
    {
        var store = new RemoteCredentialsStore(_authPath);
        _pair = store.Load();
        _bus = new FakeBus(BuildSnapshot());
        _host = new RemoteHost(_bus, new RemoteOptions("unused", TestPorts.Next(), store), monitor: _monitor, meters: _meters);
        await _host.StartAsync();
    }

    public async Task DisposeAsync()
    {
        foreach (var client in _clients)
        {
            client.Dispose();
        }
        _http.Dispose();
        await _host.DisposeAsync();
        File.Delete(_authPath);
    }

    [Fact]
    public async Task Snapshot_MatchesFixture()
    {
        var client = await ConnectAsync();

        var snapshot = await client.WaitForAsync(f => Event(f) == "snapshot", FrameTimeout);

        AssertMatchesFixture("snapshot", snapshot);
    }

    [Fact]
    public async Task DeltaShow_MatchesFixture()
    {
        var client = await ConnectAsync();
        await ConsumeSnapshotAsync(client);

        _bus.Emit(new ShowDelta(8, BuildShow() with { Locked = true, Clock = new ShowClockState(TimeSpan.FromSeconds(3724), true) }));
        var delta = await client.WaitForAsync(f => Event(f) == "delta" && Partition(f) == "show", FrameTimeout);

        AssertMatchesFixture("delta-show", delta);
    }

    [Fact]
    public async Task DeltaTransport_MatchesFixture()
    {
        var client = await ConnectAsync();
        await ConsumeSnapshotAsync(client);

        _bus.Emit(new TransportDelta(4, BuildTransport() with { Status = TransportStatus.Paused }));
        var delta = await client.WaitForAsync(f => Event(f) == "delta" && Partition(f) == "transport", FrameTimeout);

        AssertMatchesFixture("delta-transport", delta);
    }

    [Fact]
    public async Task DeltaQueue_MatchesFixture()
    {
        var client = await ConnectAsync();
        await ConsumeSnapshotAsync(client);

        _bus.Emit(new QueueDelta(6, BuildQueue()));
        var delta = await client.WaitForAsync(f => Event(f) == "delta" && Partition(f) == "queue", FrameTimeout);

        AssertMatchesFixture("delta-queue", delta);
    }

    [Fact]
    public async Task DeltaMixer_MatchesFixture()
    {
        var client = await ConnectAsync();
        await ConsumeSnapshotAsync(client);

        _bus.Emit(new MixerDelta(3, BuildMixer() with { MasterGainDb = -6.0, Muted = true, Global = null }));
        var delta = await client.WaitForAsync(f => Event(f) == "delta" && Partition(f) == "mixer", FrameTimeout);

        AssertMatchesFixture("delta-mixer", delta);
    }

    [Fact]
    public async Task Position_MatchesFixture()
    {
        var client = await ConnectAsync();
        await ConsumeSnapshotAsync(client);

        _monitor.Bind(new StreamHandle(1), BuildTransport().Current!);
        _monitor.Publish(new StreamHandle(1), TimeSpan.FromMilliseconds(12345));
        var position = await client.WaitForAsync(f => Event(f) == "position", FrameTimeout);

        AssertMatchesFixture("position", position);
    }

    [Fact]
    public async Task Lufs_MatchesFixture()
    {
        var client = await ConnectAsync();
        await ConsumeSnapshotAsync(client);

        _meters.Publish(-14.2, 0.5f, 0.25f);
        var lufs = await client.WaitForAsync(f => Event(f) == "lufs", FrameTimeout);

        AssertMatchesFixture("lufs", lufs);
    }

    private static string? Event(JsonElement frame) =>
        frame.TryGetProperty("event", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? Partition(JsonElement frame) =>
        frame.TryGetProperty("partition", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private async Task<string> TokenAsync()
    {
        var response = await _http.PostAsJsonAsync(new Uri(_host.HttpEndpoint, "auth"), new { identifier = _pair.Identifier, password = _pair.Password });
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("token").GetString()!;
    }

    private async Task<TestClient> ConnectAsync()
    {
        var client = new TestClient();
        _clients.Add(client);
        await client.ConnectAsync(_host.WebsocketEndpoint, await TokenAsync());
        return client;
    }

    private static async Task ConsumeSnapshotAsync(TestClient client) =>
        await client.WaitForAsync(f => Event(f) == "snapshot", FrameTimeout);

    private static void AssertMatchesFixture(string name, JsonElement hostFrame)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "control", $"{name}.json");
        Assert.True(File.Exists(path), $"fixture {name}.json is missing: expected at {path}");
        using var fixture = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
        var differences = ShapeDifferences(fixture.RootElement, hostFrame, "$");
        if (Event(fixture.RootElement) != Event(hostFrame))
        {
            differences.Add($"$.event: fixture '{Event(fixture.RootElement)}', host '{Event(hostFrame)}'");
        }
        Assert.True(
            differences.Count == 0,
            $"fixture {name}.json differs from the frame sent by the host:{Environment.NewLine}{string.Join(Environment.NewLine, differences)}{Environment.NewLine}host frame: {hostFrame.GetRawText()}");
    }

    private static List<string> ShapeDifferences(JsonElement fixture, JsonElement host, string path)
    {
        var differences = new List<string>();
        if (KindOf(fixture) != KindOf(host))
        {
            differences.Add($"{path}: fixture {KindOf(fixture)}, host {KindOf(host)}");
            return differences;
        }
        switch (fixture.ValueKind)
        {
            case JsonValueKind.Object:
                var fixtureNames = fixture.EnumerateObject().Select(property => property.Name).ToList();
                var hostNames = host.EnumerateObject().Select(property => property.Name).ToList();
                foreach (var name in fixtureNames.Union(hostNames).Order(StringComparer.Ordinal))
                {
                    if (!hostNames.Contains(name))
                    {
                        differences.Add($"{path}.{name}: present in fixture, missing in host");
                    }
                    else if (!fixtureNames.Contains(name))
                    {
                        differences.Add($"{path}.{name}: present in host, missing in fixture");
                    }
                    else
                    {
                        differences.AddRange(ShapeDifferences(fixture.GetProperty(name), host.GetProperty(name), $"{path}.{name}"));
                    }
                }
                break;
            case JsonValueKind.Array:
                if (fixture.GetArrayLength() != host.GetArrayLength())
                {
                    differences.Add($"{path}: fixture has {fixture.GetArrayLength()} items, host has {host.GetArrayLength()}");
                    break;
                }
                for (var index = 0; index < fixture.GetArrayLength(); index++)
                {
                    differences.AddRange(ShapeDifferences(fixture[index], host[index], $"{path}[{index}]"));
                }
                break;
        }
        return differences;
    }

    private static JsonValueKind KindOf(JsonElement element) =>
        element.ValueKind == JsonValueKind.False ? JsonValueKind.True : element.ValueKind;

    private static ShowSnapshot BuildSnapshot() =>
        new(7, BuildShow(), 3, BuildTransport(), 2, BuildQueue(), 2, BuildMixer());

    private static ShowState BuildShow() =>
        new(
            [
                new Project(
                    ProjectIdValue,
                    "Main",
                    [
                        new ProjectEntry(FirstEntryId, new TrackContent(SongId, BuildOverrides())),
                        new ProjectEntry(SecondEntryId, new TrackContent(NextId)),
                        new ProjectEntry(NoteEntryId, new NoteContent("Антракт — проверить пульт")),
                    ],
                    new ProjectSettings(
                        DefaultEndAction: EndAction.Pause,
                        SmoothingEnabled: true,
                        ManualCrossfade: TimeSpan.FromMilliseconds(400),
                        NormalizeEnabled: false,
                        NormalizeTargetLufs: -14.0,
                        Eq: CustomEq(),
                        GainOffsetDb: 1.0,
                        Numbering: NumberingMode.All)),
                new Project(
                    SecondProjectIdValue,
                    "Second",
                    [],
                    new ProjectSettings(SmoothingEnabled: false)),
            ],
            ProjectIdValue,
            false,
            new ShowClockState(TimeSpan.FromSeconds(3723), true),
            [
                new Script(
                    EveningScriptId,
                    "Вечер",
                    [
                        new ScriptLine(FirstLineId, TimeSpan.Zero, "добрый вечер", []),
                        new ScriptLine(SecondLineId, TimeSpan.FromSeconds(600), "звучат фанфары", [new Mention(SongId)]),
                        new ScriptLine(ThirdLineId, TimeSpan.FromSeconds(1200), "финал", [new Mention(SongId), new Mention(NextId)]),
                    ]),
                new Script(MorningScriptId, "Утро", []),
            ],
            new TrackDigest(
            [
                new TrackDigestEntry(SongId, "Opening", new BeatGrid(120, 4, TimeSpan.FromMilliseconds(500))),
                new TrackDigestEntry(NextId, "Next song", null),
                new TrackDigestEntry(BackingId, "Backing", new BeatGrid(118.5, 3, TimeSpan.FromSeconds(1))),
                new TrackDigestEntry(FaultedId, "Broken", null),
            ]),
            EndAction.Pause);

    private static ProjectOverrides BuildOverrides() =>
        new(
            Name: "Opening (edit)",
            Color: "#3a7bd5",
            Note: "проверить уровни",
            GainDb: -2.5,
            EndAction: EndAction.Pause,
            In: new Fade(TimeSpan.FromMilliseconds(500), FadeCurve.Linear),
            Out: new Fade(TimeSpan.FromSeconds(2), FadeCurve.SCurve),
            CueIn: TimeSpan.FromSeconds(1.25),
            CueOut: TimeSpan.FromSeconds(170),
            Audio: new TrackAudioSettings(1.5, -0.25, AudioEq.Flat, NormalizeEnabled: true, MeasuredLufs: -18.5, NormalizeTargetLufs: -16.0),
            Markers: BuildMarkers(),
            Backing: BackingId);

    private static TransportState BuildTransport() =>
        new(
            TransportStatus.Playing,
            new DeckContent(
                FirstEntryId,
                SongId,
                "Opening",
                "#3a7bd5",
                EndAction.Pause,
                TimeSpan.FromSeconds(180),
                TimeSpan.FromSeconds(1.25),
                CueOut: TimeSpan.FromSeconds(170),
                Grid: new BeatGrid(120, 4, TimeSpan.FromMilliseconds(500)),
                Markers: BuildMarkers(),
                Backing: BackingId),
            new DeckContent(
                SecondEntryId,
                NextId,
                "Next song",
                null,
                EndAction.Advance,
                TimeSpan.FromSeconds(200),
                TimeSpan.Zero,
                Markers: []),
            [FaultedId, FaultedSecondId],
            [
                new FaultCause(FaultedId, SourceOpenFault.Missing),
                new FaultCause(FaultedSecondId, SourceOpenFault.Undecodable),
            ]);

    private static QueueState BuildQueue() =>
        new(
        [
            new QueueItem(FirstEntryId, SongId, "Opening", "#3a7bd5"),
            new QueueItem(null, NextId, "Next song", null),
            new QueueItem(SecondEntryId, BackingId, "Backing", "#22aa66"),
        ]);

    private static MixerState BuildMixer() =>
        new(
            -3.5,
            false,
            TimeSpan.FromMilliseconds(750),
            new Smoothing(
                true,
                TimeSpan.FromMilliseconds(350),
                TimeSpan.FromMilliseconds(800),
                TimeSpan.FromMilliseconds(250),
                TimeSpan.FromMilliseconds(250),
                TimeSpan.FromMilliseconds(350),
                TimeSpan.FromMilliseconds(500)),
            new GlobalAudioSettings(
                0.1,
                false,
                80,
                CustomEq(),
                new LimiterSettings(false, -2.0, 50.0),
                NormalizeTargetLufs: -16.0,
                MeterZones: new LufsMeterZones(-18, -9, -4),
                NormalizeEnabled: true,
                Numbering: NumberingMode.Off));

    private static AudioEq CustomEq() =>
        new(
        [
            new EqBand(63, -2, 1),
            new EqBand(160, 0, 1),
            new EqBand(400, 1.5f, 0.9f),
            new EqBand(1000, -1, 1.1f),
            new EqBand(2500, 2, 1),
            new EqBand(6300, 0.5f, 0.8f),
            new EqBand(12000, -3, 1.2f),
            new EqBand(16000, 1, 1),
        ]);

    private static ImmutableArray<Marker> BuildMarkers() =>
    [
        new Marker("Intro", TimeSpan.Zero, MarkerAction.Restart),
        new Marker("Bridge", TimeSpan.FromSeconds(60), MarkerAction.Pause, TimeSpan.FromMilliseconds(400)),
        new Marker("Finale", TimeSpan.FromSeconds(150), MarkerAction.RepeatFromPrevious),
        new Marker("Outro", TimeSpan.FromSeconds(165), MarkerAction.None),
    ];

    private sealed class FakeBus(ShowSnapshot snapshot) : ICommandBus
    {
        private readonly object _gate = new();
        private readonly List<Action<StateEvent>> _observers = [];

        public ShowSnapshot Snapshot() => snapshot;

        public void Submit(ClientId client, long seq, Command command)
        {
        }

        public IDisposable Subscribe(Action<StateEvent> observer)
        {
            lock (_gate)
            {
                _observers.Add(observer);
            }
            return new Subscription(this, observer);
        }

        public void Emit(StateEvent stateEvent)
        {
            List<Action<StateEvent>> observers;
            lock (_gate)
            {
                observers = [.. _observers];
            }
            foreach (var observer in observers)
            {
                observer(stateEvent);
            }
        }

        private void Remove(Action<StateEvent> observer)
        {
            lock (_gate)
            {
                _observers.Remove(observer);
            }
        }

        private sealed class Subscription(FakeBus bus, Action<StateEvent> observer) : IDisposable
        {
            public void Dispose() => bus.Remove(observer);
        }
    }
}
