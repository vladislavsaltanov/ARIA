using System.Text.Json;
using System.Text.Json.Serialization;
using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Multimedia;

namespace Aria.App.Services;

public sealed class MidiService : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string? _path;
    private readonly string? _trackPath;
    private readonly List<MidiTrackBinding> _trackBindings = [];
    private IInputEndpoint? _endpoint;
    private IOutputEndpoint? _output;
    private MidiAction? _learning;
    private Guid? _learningTrack;
    private bool _disposed;

    public MidiRouter Router { get; private set; } = new();

    public bool Enabled => _endpoint is { IsListeningForEvents: true };

    public bool FeedbackEnabled { get; private set; }

    public string? CurrentDevice => (_endpoint as MidiEndpoint)?.Name;

    public MidiAction? Learning => _learning;

    public Guid? LearningTrack => _learningTrack;

    public IReadOnlyList<MidiTrackBinding> TrackBindings => _trackBindings;

    public event Action<MidiAction, int>? ActionTriggered;
    public event Action<Guid>? TrackLaunchRequested;
    public event Action<MidiTrackBinding>? TrackLearnCompleted;
    public event Action<MidiMessage>? MessageReceived;
    public event Action<MidiBinding>? LearnCompleted;
    public event Action? StatusChanged;

    public MidiService(string? path = null)
    {
        _path = path;
        _trackPath = path is null ? null : Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, "midi-tracks.json");
        Load();
        LoadTracks();
    }

    public MidiTrackBinding? FindTrackBinding(Guid track) =>
        _trackBindings.FirstOrDefault(binding => binding.Track == track);

    public MidiTrackBinding EnsureTrackBinding(Guid track)
    {
        if (FindTrackBinding(track) is { } existing)
        {
            return existing;
        }
        var used = _trackBindings.Select(binding => binding.Note).ToHashSet();
        var note = 36;
        while (used.Contains(note) && note < 127)
        {
            note++;
        }
        var created = new MidiTrackBinding(track, 0, note);
        _trackBindings.Add(created);
        SaveTracks();
        return created;
    }

    public void SetTrackEnabled(Guid track, bool enabled)
    {
        var binding = EnsureTrackBinding(track);
        var updated = binding with { Enabled = enabled };
        _trackBindings[_trackBindings.IndexOf(binding)] = updated;
        SaveTracks();
        StatusChanged?.Invoke();
    }

    public void ResetTrack(Guid track)
    {
        _trackBindings.RemoveAll(binding => binding.Track == track);
        SaveTracks();
        StatusChanged?.Invoke();
    }

    public void BeginLearnTrack(Guid track)
    {
        _learning = null;
        _learningTrack = _learningTrack == track ? null : track;
        StatusChanged?.Invoke();
    }

    public static IReadOnlyList<string> DeviceNames()
    {
        try
        {
            return [.. InputEndpoint.GetAll().Select(endpoint => (endpoint as MidiEndpoint)?.Name).Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name!).Order(StringComparer.OrdinalIgnoreCase).Distinct()];
        }
        catch
        {
            return [];
        }
    }

    public bool Start(string? deviceName)
    {
        Stop();
        try
        {
            var endpoints = InputEndpoint.GetAll().ToList();
            var endpoint = deviceName is null
                ? endpoints.FirstOrDefault()
                : endpoints.FirstOrDefault(candidate => (candidate as MidiEndpoint)?.Name == deviceName) ?? endpoints.FirstOrDefault();
            if (endpoint is null)
            {
                StatusChanged?.Invoke();
                return false;
            }
            endpoint.EventReceived += OnEventReceived;
            endpoint.StartEventsListening();
            _endpoint = endpoint;
            if (FeedbackEnabled)
            {
                OpenOutput();
            }
            StatusChanged?.Invoke();
            return true;
        }
        catch
        {
            StatusChanged?.Invoke();
            return false;
        }
    }

    public void Stop()
    {
        if (_endpoint is null)
        {
            return;
        }
        try
        {
            _endpoint.EventReceived -= OnEventReceived;
            _endpoint.StopEventsListening();
            (_endpoint as IDisposable)?.Dispose();
        }
        catch
        {
        }
        _endpoint = null;
        CloseOutput();
        StatusChanged?.Invoke();
    }

    public void SetFeedbackEnabled(bool enabled)
    {
        FeedbackEnabled = enabled;
        if (enabled)
        {
            OpenOutput();
        }
        else
        {
            CloseOutput();
        }
        StatusChanged?.Invoke();
    }

    public void SendFeedback(MidiAction action, int value)
    {
        if (!FeedbackEnabled)
        {
            return;
        }
        OpenOutput();
        if (_output is null || Router.Find(action) is not { } binding)
        {
            return;
        }
        try
        {
            var channel = (FourBitNumber)Math.Clamp(binding.Channel, 0, 15);
            var number = (SevenBitNumber)Math.Clamp(binding.Number, 0, 127);
            MidiEvent feedback = binding.Kind == MidiMessageKind.ControlChange
                ? new ControlChangeEvent(number, (SevenBitNumber)Math.Clamp(value, 0, 127)) { Channel = channel }
                : value > 0
                    ? new NoteOnEvent(number, (SevenBitNumber)Math.Clamp(value, 1, 127)) { Channel = channel }
                    : new NoteOffEvent(number, (SevenBitNumber)0) { Channel = channel };
            _output.SendEvent(feedback);
        }
        catch
        {
        }
    }

    private void OpenOutput()
    {
        if (_output is not null)
        {
            return;
        }
        try
        {
            var endpoints = OutputEndpoint.GetAll().ToList();
            var name = CurrentDevice;
            var endpoint = name is null
                ? endpoints.FirstOrDefault()
                : endpoints.FirstOrDefault(candidate => (candidate as MidiEndpoint)?.Name == name) ?? endpoints.FirstOrDefault();
            if (endpoint is null)
            {
                return;
            }
            endpoint.PrepareForEventsSending();
            _output = endpoint;
        }
        catch
        {
        }
    }

    private void CloseOutput()
    {
        if (_output is null)
        {
            return;
        }
        try
        {
            (_output as IDisposable)?.Dispose();
        }
        catch
        {
        }
        _output = null;
    }

    public void BeginLearn(MidiAction action)
    {
        _learningTrack = null;
        _learning = _learning == action ? null : action;
        StatusChanged?.Invoke();
    }

    public void CancelLearn()
    {
        _learning = null;
        _learningTrack = null;
        StatusChanged?.Invoke();
    }

    public void ResetBindings()
    {
        Router.Reset();
        foreach (var binding in MidiRouter.DefaultBindings)
        {
            Router.Assign(binding);
        }
        Save();
        StatusChanged?.Invoke();
    }

    private void OnEventReceived(object? sender, MidiEventReceivedEventArgs e)
    {
        MidiMessage message;
        switch (e.Event)
        {
            case ControlChangeEvent change:
                message = new MidiMessage(MidiMessageKind.ControlChange, (int)change.Channel, (int)change.ControlNumber, (int)change.ControlValue);
                break;
            case NoteOnEvent note when note.Velocity > 0:
                message = new MidiMessage(MidiMessageKind.Note, (int)note.Channel, (int)note.NoteNumber, (int)note.Velocity);
                break;
            default:
                return;
        }
        MessageReceived?.Invoke(message);
        if (_learningTrack is { } learningTrack)
        {
            if (message.Kind != MidiMessageKind.Note)
            {
                return;
            }
            _learningTrack = null;
            var updated = new MidiTrackBinding(learningTrack, message.Channel, message.Number, true);
            var index = _trackBindings.FindIndex(binding => binding.Track == learningTrack);
            if (index >= 0)
            {
                _trackBindings[index] = updated;
            }
            else
            {
                _trackBindings.Add(updated);
            }
            SaveTracks();
            TrackLearnCompleted?.Invoke(updated);
            StatusChanged?.Invoke();
            return;
        }
        if (_learning is { } action)
        {
            _learning = null;
            var binding = new MidiBinding(action, message.Kind, message.Channel, message.Number);
            Router.Assign(binding);
            Save();
            LearnCompleted?.Invoke(binding);
            StatusChanged?.Invoke();
            return;
        }
        if (Router.Find(message) is { } matched)
        {
            ActionTriggered?.Invoke(matched.Action, message.Value);
            return;
        }
        if (message.Kind == MidiMessageKind.Note
            && _trackBindings.FirstOrDefault(binding => binding.Enabled && binding.Channel == message.Channel && binding.Note == message.Number) is { } track)
        {
            TrackLaunchRequested?.Invoke(track.Track);
        }
    }

    private void LoadTracks()
    {
        try
        {
            if (_trackPath is not null && File.Exists(_trackPath))
            {
                var loaded = JsonSerializer.Deserialize<List<MidiTrackBinding>>(File.ReadAllText(_trackPath), JsonOptions);
                if (loaded is not null)
                {
                    _trackBindings.AddRange(loaded);
                }
            }
        }
        catch
        {
        }
    }

    private void SaveTracks()
    {
        try
        {
            if (_trackPath is null)
            {
                return;
            }
            var directory = Path.GetDirectoryName(_trackPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
            File.WriteAllText(_trackPath, JsonSerializer.Serialize(_trackBindings, JsonOptions));
        }
        catch
        {
        }
    }

    private void Load()
    {
        try
        {
            if (_path is not null && File.Exists(_path))
            {
                var loaded = JsonSerializer.Deserialize<List<MidiBinding>>(File.ReadAllText(_path), JsonOptions);
                if (loaded is { Count: > 0 })
                {
                    Router = new MidiRouter(loaded);
                    return;
                }
            }
        }
        catch
        {
        }
        Router = new MidiRouter();
    }

    private void Save()
    {
        try
        {
            if (_path is null)
            {
                return;
            }
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
            File.WriteAllText(_path, JsonSerializer.Serialize(Router.Bindings, JsonOptions));
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        Stop();
    }
}
