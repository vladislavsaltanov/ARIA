namespace Aria.App.Services;

public enum MidiMessageKind
{
    ControlChange,
    Note,
}

public enum MidiAction
{
    MasterVolume,
    PreviewVolume,
    PlayPause,
    Replay,
    Next,
    Stop,
    Panic,
    ClockStart,
    ClockStop,
}

public sealed record MidiMessage(MidiMessageKind Kind, int Channel, int Number, int Value);

public sealed record MidiBinding(MidiAction Action, MidiMessageKind Kind, int Channel, int Number, bool Relative = false);

public sealed record MidiTrackBinding(Guid Track, int Channel, int Note, bool Enabled = true);

public sealed class MidiRouter
{
    private readonly List<MidiBinding> _bindings;

    public MidiRouter(IEnumerable<MidiBinding>? bindings = null)
    {
        _bindings = [.. (bindings ?? DefaultBindings)];
    }

    public static IReadOnlyList<MidiBinding> DefaultBindings { get; } =
    [
        new(MidiAction.MasterVolume, MidiMessageKind.ControlChange, 0, 7),
        new(MidiAction.PreviewVolume, MidiMessageKind.ControlChange, 0, 8),
        new(MidiAction.PlayPause, MidiMessageKind.Note, 0, 41),
        new(MidiAction.Replay, MidiMessageKind.Note, 0, 59),
        new(MidiAction.Next, MidiMessageKind.Note, 0, 60),
        new(MidiAction.Stop, MidiMessageKind.Note, 0, 42),
        new(MidiAction.Panic, MidiMessageKind.Note, 0, 64),
        new(MidiAction.ClockStart, MidiMessageKind.Note, 0, 52),
        new(MidiAction.ClockStop, MidiMessageKind.Note, 0, 53),
    ];

    public IReadOnlyList<MidiBinding> Bindings => _bindings;

    public MidiBinding? Find(MidiMessage message) =>
        _bindings.FirstOrDefault(binding =>
            binding.Kind == message.Kind
            && binding.Channel == message.Channel
            && binding.Number == message.Number);

    public MidiBinding? Find(MidiAction action) =>
        _bindings.FirstOrDefault(binding => binding.Action == action);

    public void Assign(MidiBinding binding)
    {
        var index = _bindings.FindIndex(existing => existing.Action == binding.Action);
        if (index >= 0)
        {
            _bindings[index] = binding;
        }
        else
        {
            _bindings.Add(binding);
        }
    }

    public void Reset() => _bindings.Clear();

    public static bool TryParse(byte status, byte data1, byte data2, out MidiMessage message)
    {
        var kind = status & 0xF0;
        if (kind is 0xB0 or 0x90 && (kind != 0x90 || data2 > 0))
        {
            message = new MidiMessage(
                kind == 0xB0 ? MidiMessageKind.ControlChange : MidiMessageKind.Note,
                status & 0x0F,
                data1,
                data2);
            return true;
        }
        message = default!;
        return false;
    }
}

public sealed class MidiSoftTakeover
{
    private readonly Dictionary<MidiAction, (double Target, double Last, bool Captured)> _states = [];

    public bool TryApply(MidiAction action, double target, double value, out double accepted)
    {
        if (_states.TryGetValue(action, out var existing) && Math.Abs(existing.Target - target) > 1e-6 && existing.Captured && Math.Abs(existing.Last - target) <= 0.02)
        {
            _states[action] = (target, value, true);
            accepted = value;
            return true;
        }
        if (!_states.TryGetValue(action, out var state) || Math.Abs(state.Target - target) > 1e-6)
        {
            state = (target, value, Math.Abs(value - target) <= 0.02);
            _states[action] = state;
            accepted = target;
            return state.Captured;
        }
        if (state.Captured)
        {
            _states[action] = (target, value, true);
            accepted = value;
            return true;
        }
        var crossed = (state.Last - target) * (value - target) <= 0;
        var near = Math.Abs(value - target) <= 0.02;
        if (crossed || near)
        {
            _states[action] = (target, value, true);
            accepted = value;
            return true;
        }
        _states[action] = (target, value, false);
        accepted = target;
        return false;
    }
}

public static class MidiMapping
{
    public static double MasterPercent(int raw) => Math.Clamp(raw, 0, 127) / 127.0 * 125.0;

    public static double PreviewPercent(int raw) => Math.Clamp(raw, 0, 127) / 127.0 * 100.0;

    public static double PercentToDb(double percent) =>
        percent <= 0.5 ? -60.0 : Math.Clamp(20.0 * Math.Log10(percent / 100.0), -60.0, 12.0);
}
