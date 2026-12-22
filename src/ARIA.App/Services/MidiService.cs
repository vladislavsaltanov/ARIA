using System.Text.Json;
using System.Text.Json.Serialization;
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
    private IInputEndpoint? _endpoint;
    private MidiAction? _learning;
    private bool _disposed;

    public MidiRouter Router { get; private set; } = new();

    public bool Enabled => _endpoint is { IsListeningForEvents: true };

    public string? CurrentDevice => (_endpoint as MidiEndpoint)?.Name;

    public MidiAction? Learning => _learning;

    public event Action<MidiAction, int>? ActionTriggered;
    public event Action<MidiMessage>? MessageReceived;
    public event Action<MidiBinding>? LearnCompleted;
    public event Action? StatusChanged;

    public MidiService(string? path = null)
    {
        _path = path;
        Load();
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
        StatusChanged?.Invoke();
    }

    public void BeginLearn(MidiAction action)
    {
        _learning = _learning == action ? null : action;
        StatusChanged?.Invoke();
    }

    public void CancelLearn()
    {
        _learning = null;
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
