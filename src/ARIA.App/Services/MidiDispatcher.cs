using Aria.App.ViewModels;
using Aria.Core.Commands;
using Aria.Core.Runtime;

namespace Aria.App.Services;

public sealed class MidiDispatcher
{
    private readonly ICommandBus _bus;
    private readonly TransportViewModel _transport;
    private readonly ClientId _client = new("desktop-midi");
    private readonly MidiSoftTakeover _takeover = new();
    private long _seq;

    public MidiDispatcher(ICommandBus bus, TransportViewModel transport)
    {
        _bus = bus;
        _transport = transport;
    }

    public void Handle(MidiAction action, int rawValue)
    {
        switch (action)
        {
            case MidiAction.MasterVolume:
                var percent = MidiMapping.MasterPercent(rawValue);
                if (_takeover.TryApply(action, _transport.VolumePercent, percent, out var accepted))
                {
                    _transport.VolumePercent = accepted;
                }
                break;
            case MidiAction.PreviewVolume:
                Submit(new SetPreviewGain(MidiMapping.PercentToDb(MidiMapping.PreviewPercent(rawValue))));
                break;
            case MidiAction.PlayPause:
                Submit(_transport.StatusText == "PLAY" ? new Pause() : new Play());
                break;
            case MidiAction.Replay:
                Submit(new Replay());
                break;
            case MidiAction.Next:
                Submit(new Next());
                break;
            case MidiAction.Stop:
                Submit(new Stop());
                break;
            case MidiAction.Panic:
                Submit(new Panic());
                break;
            case MidiAction.ClockStart:
                Submit(new StartShowClock());
                break;
            case MidiAction.ClockStop:
                Submit(new PauseShowClock());
                break;
        }
    }

    public void HandleTrack(Guid track) => Submit(new PlayTrack(new Aria.Core.Model.TrackId(track)));

    private void Submit(Command command) => _bus.Submit(_client, Interlocked.Increment(ref _seq), command);
}
