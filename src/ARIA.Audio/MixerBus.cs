namespace Aria.Audio;

using System.Collections.Concurrent;
using System.Collections.Immutable;
using Aria.Core.Model;
using Aria.Core.Playback;

internal static class AudioChain
{
    public static float[] SafeFrequencies(ImmutableArray<EqBand> bands, int sampleRate)
    {
        var ceiling = sampleRate * 0.45f;
        var result = new float[SevenBandEq.BandCount];
        for (var index = 0; index < result.Length; index++)
        {
            result[index] = Math.Clamp(Math.Min(bands[index].FrequencyHz, ceiling), 20f, 20000f);
        }
        return result;
    }

    public static SevenBandEq BuildEq(TrackAudioSettings audio, int channels, int sampleRate)
    {
        var eq = new SevenBandEq(SafeFrequencies(audio.Eq.Bands, sampleRate), channels, sampleRate);
        ApplyEq(eq, audio);
        return eq;
    }

    public static void ApplyEq(SevenBandEq eq, TrackAudioSettings audio) => ApplyEq(eq, audio.Eq);

    public static void ApplyEq(SevenBandEq eq, AudioEq audioEq)
    {
        for (var band = 0; band < SevenBandEq.BandCount; band++)
        {
            eq.SetBand(band, audioEq.Bands[band].GainDb, audioEq.Bands[band].Q, audioEq.Bands[band].FrequencyHz);
        }
    }
}

public sealed record VoiceConfig(
    ISampleSource Source,
    double GainDb,
    Fade? FadeIn,
    Fade? Out,
    ImmutableArray<MarkerSpec> Markers,
    TimeSpan CueIn,
    TimeSpan? CueOut,
    TrackAudioSettings? Audio = null,
    bool StartInactive = false,
    int Tag = 0);

public sealed class MixerBus : IDisposable
{
    public const int MaxReportVoices = 16;

    private readonly VoiceReport[] _report = new VoiceReport[MaxReportVoices];
    private int _reportCount;
    private bool _reportOverflow;
    private readonly int _channels;
    private readonly int _sampleRate;
    private readonly int _blockSizeFrames;
    private readonly ConcurrentQueue<MixerCommand> _commands = new();
    private readonly ConcurrentDictionary<int, byte> _pendingSeeks = new();
    private readonly List<MixerVoice> _voices = [];
    private MixerVoice[] _voiceView = [];
    private long _handleCounter;
    private int _pauseFadeFrames;
    private int _resumeFadeFrames;
    private int _markerFadeFrames;
    private int _smoothingEnabled;

    public MixerBus(int channels, int sampleRate, int blockSizeFrames)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(blockSizeFrames);
        _channels = channels;
        _sampleRate = sampleRate;
        _blockSizeFrames = blockSizeFrames;
    }

    public int Channels => _channels;

    public int SampleRate => _sampleRate;

    public float Peak { get; private set; }

    public float PeakLeft { get; private set; }

    public float PeakRight { get; private set; }

    public event Action<StreamEvent>? Events;

    public ReadOnlySpan<VoiceReport> LastReport => _report.AsSpan(0, _reportCount);

    public bool LastReportOverflow => _reportOverflow;

    public StreamHandle AddVoice(VoiceConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(config.Source);
        if (config.Source.Channels != _channels)
        {
            throw new ArgumentException("Source channel count does not match the mixer.", nameof(config));
        }
        var handle = new StreamHandle((int)Interlocked.Increment(ref _handleCounter));
        _commands.Enqueue(new MixerCommand(CommandKind.Add, CreateVoice(handle, config), handle, default, null, default));
        return handle;
    }

    public bool TryGetPosition(StreamHandle handle, out TimeSpan position)
    {
        var view = Volatile.Read(ref _voiceView);
        for (var index = 0; index < view.Length; index++)
        {
            var voice = view[index];
            if (voice.Handle.Value == handle.Value && !voice.Dead && !voice.RemoveRequested)
            {
                position = TimeSpan.FromSeconds(Volatile.Read(ref voice.StartFrame) / (double)_sampleRate);
                return true;
            }
        }
        position = TimeSpan.Zero;
        return false;
    }

    public void StopAll(TimeSpan fadeDuration)
        => _commands.Enqueue(new MixerCommand(CommandKind.StopAll, null, default, default, null, fadeDuration));

    public void Transport(StreamHandle handle, TransportCommand command)
        => _commands.Enqueue(new MixerCommand(CommandKind.Transport, null, handle, command, null, default));

    public void SetMix(StreamHandle handle, MixParameters mix)
    {
        ArgumentNullException.ThrowIfNull(mix);
        _commands.Enqueue(new MixerCommand(CommandKind.SetMix, null, handle, default, mix, default));
    }

    public void SetVoiceAudio(StreamHandle handle, TrackAudioSettings audio)
    {
        ArgumentNullException.ThrowIfNull(audio);
        _commands.Enqueue(new MixerCommand(CommandKind.SetAudio, null, handle, default, null, default, 0, audio));
    }

    public void RemoveVoice(StreamHandle handle)
    {
        _pendingSeeks.TryRemove(handle.Value, out _);
        _commands.Enqueue(new MixerCommand(CommandKind.Remove, null, handle, default, null, default));
    }

    public void Seek(StreamHandle handle, long frameIndex)
    {
        _pendingSeeks[handle.Value] = 0;
        _commands.Enqueue(new MixerCommand(CommandKind.Seek, null, handle, default, null, default, frameIndex));
    }

    public bool HasPendingSeek(StreamHandle handle) => _pendingSeeks.ContainsKey(handle.Value);

    public void SetMarkers(StreamHandle handle, MarkerSpec[] markers)
    {
        ArgumentNullException.ThrowIfNull(markers);
        _commands.Enqueue(new MixerCommand(CommandKind.SetMarkers, null, handle, default, null, default, 0, null, markers));
    }

    public void SetSmoothing(TimeSpan pauseFade, TimeSpan resumeFade, bool enabled, TimeSpan markerFade = default)
    {
        var pauseFrames = enabled && pauseFade > TimeSpan.Zero
            ? Math.Max(1, (int)Math.Round(pauseFade.TotalSeconds * _sampleRate))
            : 0;
        var resumeFrames = enabled && resumeFade > TimeSpan.Zero
            ? Math.Max(1, (int)Math.Round(resumeFade.TotalSeconds * _sampleRate))
            : 0;
        var markerFrames = enabled && markerFade > TimeSpan.Zero
            ? Math.Max(1, (int)Math.Round(markerFade.TotalSeconds * _sampleRate))
            : 0;
        Volatile.Write(ref _pauseFadeFrames, pauseFrames);
        Volatile.Write(ref _resumeFadeFrames, resumeFrames);
        Volatile.Write(ref _markerFadeFrames, markerFrames);
        Volatile.Write(ref _smoothingEnabled, enabled ? 1 : 0);
    }

    public int Render(Span<float> output)
    {
        if (output.Length % _channels != 0)
        {
            throw new ArgumentException("Output length must be a multiple of the mixer channel count.", nameof(output));
        }
        var totalFrames = output.Length / _channels;
        if (totalFrames == 0)
        {
            Peak = 0f;
            PeakLeft = 0f;
            PeakRight = 0f;
            return 0;
        }
        DrainCommands();
        CaptureReport();
        output.Clear();
        var processed = 0;
        while (processed < totalFrames)
        {
            var frames = Math.Min(_blockSizeFrames, totalFrames - processed);
            RenderChunk(output.Slice(processed * _channels, frames * _channels), frames);
            processed += frames;
            Compact();
        }
        ComputePeak(output);
        return totalFrames;
    }

    public void Dispose()
    {
        for (var index = 0; index < _voices.Count; index++)
        {
            CloseSource(_voices[index]);
        }
        _voices.Clear();
        PublishVoices();
        while (_commands.TryDequeue(out var command))
        {
            if (command.Voice is { } voice)
            {
                CloseSource(voice);
            }
        }
    }

    private MixerVoice CreateVoice(StreamHandle handle, VoiceConfig config)
    {
        var markers = config.Markers.IsDefaultOrEmpty ? Array.Empty<MarkerSpec>() : config.Markers.ToArray();
        for (var index = 1; index < markers.Length; index++)
        {
            System.Diagnostics.Debug.Assert(markers[index - 1].Position <= markers[index].Position);
        }
        var fadeIn = config.FadeIn;
        var fadeInFrames = fadeIn is null || fadeIn.Duration <= TimeSpan.Zero
            ? 0
            : Math.Max(1, (int)Math.Round(fadeIn.Duration.TotalSeconds * _sampleRate));
        return new MixerVoice
        {
            Handle = handle,
            Tag = config.Tag,
            Source = config.Source,
            Scratch = new float[_blockSizeFrames * _channels],
            Fader = new FaderNode(fadeInFrames, fadeIn?.Curve ?? FadeCurve.Linear, 0.0, 1.0, stopWhenDone: false),
            Gain = new GainNode(config.GainDb + (config.Audio?.GainDb ?? 0.0)),
            BaseGainDb = config.GainDb,
            Eq = AudioChain.BuildEq(config.Audio ?? TrackAudioSettings.Default, _channels, _sampleRate),
            Pan = new PanNode(config.Audio?.Pan ?? 0.0),
            BypassPan = (config.Audio?.Pan ?? 0.0) == 0.0,
            Markers = markers,
            CueInSeconds = config.CueIn.TotalSeconds,
            HasCueOut = config.CueOut is not null,
            CueOutSeconds = config.CueOut?.TotalSeconds ?? 0.0,
            Active = !config.StartInactive,
        };
    }

    private void DrainCommands()
    {
        var published = false;
        while (_commands.TryDequeue(out var command))
        {
            switch (command.Kind)
            {
                case CommandKind.Add:
                    _voices.Add(command.Voice!);
                    published = true;
                    break;
                case CommandKind.Remove:
                    var removed = FindVoice(command.Handle);
                    if (removed is not null)
                    {
                        removed.RemoveRequested = true;
                    }
                    break;
                case CommandKind.Transport:
                    ApplyTransport(FindVoice(command.Handle), command.Transport);
                    break;
                case CommandKind.SetMix:
                    ApplyMix(FindVoice(command.Handle), command.Mix!);
                    break;
                case CommandKind.SetAudio:
                    ApplyAudio(FindVoice(command.Handle), command.Audio!);
                    break;
                case CommandKind.Seek:
                    _pendingSeeks.TryRemove(command.Handle.Value, out _);
                    ApplySeek(FindVoice(command.Handle), command.SeekFrame);
                    break;
                case CommandKind.SetMarkers:
                    ApplyMarkers(FindVoice(command.Handle), command.Markers!);
                    break;
                case CommandKind.StopAll:
                    ApplyStopAll(command.Duration);
                    break;
            }
        }
        if (published)
        {
            PublishVoices();
        }
    }

    private void ApplyStopAll(TimeSpan fadeDuration)
    {
        for (var index = 0; index < _voices.Count; index++)
        {
            var voice = _voices[index];
            if (voice.Dead || voice.RemoveRequested)
            {
                continue;
            }
            voice.Epoch++;
            if (fadeDuration > TimeSpan.Zero)
            {
                var rampFrames = Math.Max(1, (int)Math.Round(fadeDuration.TotalSeconds * _sampleRate));
                voice.MarkerFadeArmed = false;
                voice.Fader = new FaderNode(rampFrames, FadeCurve.Linear, voice.Fader.Level, 0.0, stopWhenDone: true);
            }
            else
            {
                EndVoice(voice, StreamEndReason.StoppedByCommand);
            }
        }
    }

    private void ApplyTransport(MixerVoice? voice, TransportCommand command)
    {
        if (voice is null || voice.RemoveRequested)
        {
            return;
        }
        voice.Epoch++;
        switch (command)
        {
            case TransportCommand.Play:
                if (!voice.Active || voice.PauseWhenFaded)
                {
                    voice.PauseWhenFaded = false;
                    voice.MarkerFadeArmed = false;
                    var resumeFrames = Volatile.Read(ref _resumeFadeFrames);
                    if (Volatile.Read(ref _smoothingEnabled) == 1 && resumeFrames > 0)
                    {
                        voice.Fader = new FaderNode(resumeFrames, FadeCurve.Linear, 0.0, 1.0, stopWhenDone: false);
                    }
                    voice.Active = true;
                }
                break;
            case TransportCommand.Pause:
                if (voice.Dead)
                {
                    break;
                }
                if (!voice.Active || voice.PauseWhenFaded)
                {
                    voice.Active = false;
                    voice.PauseWhenFaded = false;
                    break;
                }
                var pauseFrames = Volatile.Read(ref _pauseFadeFrames);
                if (Volatile.Read(ref _smoothingEnabled) == 1 && pauseFrames > 0)
                {
                    voice.MarkerFadeArmed = false;
                    voice.Fader = new FaderNode(pauseFrames, FadeCurve.Linear, voice.Fader.Level, 0.0, stopWhenDone: false);
                    voice.PauseWhenFaded = true;
                }
                else
                {
                    voice.Active = false;
                }
                break;
            case TransportCommand.Stop:
                voice.PauseWhenFaded = false;
                EndVoice(voice, StreamEndReason.StoppedByCommand);
                break;
        }
    }

    private void ApplySeek(MixerVoice? voice, long frameIndex)
    {
        if (voice is null || voice.RemoveRequested || voice.Dead)
        {
            return;
        }
        ReleaseMarkerFade(voice);
        voice.Source.Seek(frameIndex);
        voice.StartFrame = frameIndex;
        voice.Epoch++;
    }

    private void ApplyMarkers(MixerVoice? voice, MarkerSpec[] markers)
    {
        if (voice is null || voice.RemoveRequested)
        {
            return;
        }
        ReleaseMarkerFade(voice);
        for (var index = 1; index < markers.Length; index++)
        {
            System.Diagnostics.Debug.Assert(markers[index - 1].Position <= markers[index].Position);
        }
        voice.Markers = markers;
    }

    private void ApplyMix(MixerVoice? voice, MixParameters mix)
    {
        if (voice is null || voice.RemoveRequested)
        {
            return;
        }
        if (mix.Fade is not { } fade)
        {
            return;
        }
        voice.Epoch++;
        var rampFrames = fade.Duration <= TimeSpan.Zero
            ? 0
            : Math.Max(1, (int)Math.Round(fade.Duration.TotalSeconds * _sampleRate));
        var target = Math.Pow(10.0, fade.TargetDb / 20.0);
        var from = fade.StopWhenDone ? voice.Fader.Level : 0.0;
        voice.MarkerFadeArmed = false;
        voice.Fader = new FaderNode(rampFrames, fade.Curve, from, target, fade.StopWhenDone);
        if (rampFrames == 0 && fade.StopWhenDone)
        {
            EndVoice(voice, StreamEndReason.FadeCompleted);
        }
    }

    private void ApplyAudio(MixerVoice? voice, TrackAudioSettings audio)
    {
        if (voice is null || voice.RemoveRequested)
        {
            return;
        }
        voice.Eq = AudioChain.BuildEq(audio, _channels, _sampleRate);
        voice.Pan = new PanNode(audio.Pan);
        voice.BypassPan = audio.Pan == 0.0;
        voice.Gain.SetGainDb(voice.BaseGainDb + audio.GainDb);
    }

    private void RenderChunk(Span<float> chunk, int frames)
    {
        for (var index = 0; index < _voices.Count; index++)
        {
            var voice = _voices[index];
            if (voice.RemoveRequested || voice.Dead || !voice.Active)
            {
                continue;
            }
            var scratch = voice.Scratch.AsSpan(0, frames * _channels);
            ArmMarkerFade(voice);
            int read;
            try
            {
                read = voice.Source.ReadFrames(scratch);
            }
            catch
            {
                FailVoice(voice);
                continue;
            }
            var validSamples = read * _channels;
            var fader = voice.Fader;
            var wasCompleted = fader.HasCompleted;
            if (validSamples > 0)
            {
                var segment = scratch.Slice(0, validSamples);
                voice.Eq.Process(segment, _channels);
                voice.Gain.Process(segment, _channels);
                if (_channels == 2 && !voice.BypassPan)
                {
                    voice.Pan.Process(segment, _channels);
                }
                fader.Process(segment, _channels);
            }
            var contributionFrames = read;
            StreamEndReason? reason = null;
            var markerPosition = default(TimeSpan);
            if (fader.StopWhenDone && !wasCompleted && fader.HasCompleted)
            {
                reason = StreamEndReason.FadeCompleted;
            }
            else
            {
                var cutoff = ScanCutoff(voice, read, out var scanReason, out markerPosition);
                if (cutoff >= 0)
                {
                    contributionFrames = cutoff;
                    reason = scanReason;
                    scratch.Slice(cutoff * _channels, validSamples - cutoff * _channels).Clear();
                }
                else if (read < frames)
                {
                    reason = StreamEndReason.Completed;
                }
            }
            if (!reason.HasValue && voice.PauseWhenFaded && fader.HasCompleted)
            {
                voice.Active = false;
                voice.PauseWhenFaded = false;
            }
            if (reason.HasValue)
            {
                EndVoice(voice, reason.Value, markerPosition, voice.StartFrame + contributionFrames);
            }
            var contributionSamples = contributionFrames * _channels;
            for (var sample = 0; sample < contributionSamples; sample++)
            {
                chunk[sample] += scratch[sample];
            }
            voice.StartFrame += read;
        }
    }

    private void ArmMarkerFade(MixerVoice voice)
    {
        if (voice.MarkerFadeArmed || Volatile.Read(ref _smoothingEnabled) != 1 || voice.PauseWhenFaded || voice.Fader.StopWhenDone)
        {
            return;
        }
        var blockStart = voice.CueInSeconds + voice.StartFrame / (double)_sampleRate;
        var markerIndex = NextMarkerIndex(voice.Markers, blockStart);
        if (markerIndex < 0 || voice.Markers[markerIndex].Action != MarkerAction.Pause)
        {
            return;
        }
        var marker = voice.Markers[markerIndex];
        var markerFadeFrames = marker.Fade is { } fade
            ? fade <= TimeSpan.Zero ? 0 : Math.Max(1, (int)Math.Round(fade.TotalSeconds * _sampleRate))
            : Volatile.Read(ref _markerFadeFrames);
        if (markerFadeFrames == 0)
        {
            return;
        }
        var framesToMarker = (long)Math.Ceiling((marker.Position.TotalSeconds - blockStart) * _sampleRate);
        if (framesToMarker <= 0 || framesToMarker > markerFadeFrames)
        {
            return;
        }
        voice.Fader = new FaderNode((int)framesToMarker, FadeCurve.Linear, voice.Fader.Level, 0.0, stopWhenDone: false);
        voice.MarkerFadeArmed = true;
    }

    private void ReleaseMarkerFade(MixerVoice voice)
    {
        if (!voice.MarkerFadeArmed)
        {
            return;
        }
        voice.MarkerFadeArmed = false;
        voice.Fader = new FaderNode(Volatile.Read(ref _resumeFadeFrames), FadeCurve.Linear, voice.Fader.Level, 1.0, stopWhenDone: false);
    }

    private int ScanCutoff(MixerVoice voice, int frames, out StreamEndReason reason, out TimeSpan markerPosition)
    {
        reason = default;
        markerPosition = default;
        var markers = voice.Markers;
        var hasCueOut = voice.HasCueOut;
        var cueIn = voice.CueInSeconds;
        var start = voice.StartFrame;
        var blockStart = cueIn + start / (double)_sampleRate;
        var markerIndex = NextMarkerIndex(markers, blockStart);
        var hasMarker = markerIndex >= 0;
        if (!hasMarker && !hasCueOut)
        {
            return -1;
        }
        var markerPos = hasMarker ? markers[markerIndex].Position.TotalSeconds : 0.0;
        var cueOutPos = voice.CueOutSeconds;
        for (var frame = 0; frame < frames; frame++)
        {
            var filePos = cueIn + (start + frame) / (double)_sampleRate;
            if (hasMarker && filePos >= markerPos)
            {
                reason = StreamEndReason.StoppedByMarker;
                markerPosition = markers[markerIndex].Position;
                return frame;
            }
            if (hasCueOut && filePos >= cueOutPos)
            {
                reason = StreamEndReason.CueOutReached;
                return frame;
            }
        }
        return -1;
    }

    private static int NextMarkerIndex(MarkerSpec[] markers, double blockStart)
    {
        for (var index = 0; index < markers.Length; index++)
        {
            if (markers[index].Position.TotalSeconds > blockStart)
            {
                return index;
            }
        }
        return -1;
    }

    private void EndVoice(MixerVoice voice, StreamEndReason reason, TimeSpan markerPosition = default, long endSourceFrame = -1)
    {
        if (voice.Dead)
        {
            return;
        }
        voice.Dead = true;
        if (voice.ReportIndex >= 0 && endSourceFrame >= 0)
        {
            _report[voice.ReportIndex].Ended = true;
            _report[voice.ReportIndex].EndSourceFrame = endSourceFrame;
        }
        Events?.Invoke(new StreamEvent(voice.Handle, StreamEventKind.Ended, reason, null, markerPosition));
    }

    private void FailVoice(MixerVoice voice)
    {
        if (voice.Dead)
        {
            return;
        }
        voice.Dead = true;
        if (voice.ReportIndex >= 0)
        {
            _report[voice.ReportIndex].Ended = true;
            _report[voice.ReportIndex].EndSourceFrame = voice.StartFrame;
        }
        Events?.Invoke(new StreamEvent(voice.Handle, StreamEventKind.Faulted, StreamEndReason.Faulted));
    }

    private void CaptureReport()
    {
        _reportCount = 0;
        _reportOverflow = false;
        for (var index = 0; index < _voices.Count; index++)
        {
            var voice = _voices[index];
            if (_reportCount == MaxReportVoices)
            {
                voice.ReportIndex = -1;
                _reportOverflow = true;
                continue;
            }
            var ended = voice.Dead || voice.RemoveRequested;
            var fader = voice.Fader;
            voice.ReportIndex = _reportCount;
            _report[_reportCount++] = new VoiceReport
            {
                Tag = voice.Tag,
                SourceFrame = voice.StartFrame,
                Active = voice.Active && !ended,
                PauseWhenFaded = voice.PauseWhenFaded,
                Ended = ended,
                EndSourceFrame = ended ? voice.StartFrame : -1,
                GainDb = voice.Gain.GainDb,
                FadeFrom = fader.From,
                FadeTo = fader.To,
                FadeProgress = fader.Progress,
                FadeFrames = fader.RampFrames,
                FadeCurve = fader.Curve,
                StopWhenDone = fader.StopWhenDone,
                Epoch = voice.Epoch,
            };
        }
    }

    private MixerVoice? FindVoice(StreamHandle handle)
    {
        for (var index = 0; index < _voices.Count; index++)
        {
            if (_voices[index].Handle.Value == handle.Value)
            {
                return _voices[index];
            }
        }
        return null;
    }

    private void Compact()
    {
        var writeIndex = 0;
        for (var index = 0; index < _voices.Count; index++)
        {
            var voice = _voices[index];
            if (!voice.Dead && !voice.RemoveRequested)
            {
                if (writeIndex != index)
                {
                    _voices[writeIndex] = voice;
                }
                writeIndex++;
            }
            else
            {
                CloseSource(voice);
            }
        }
        if (writeIndex == _voices.Count)
        {
            return;
        }
        _voices.RemoveRange(writeIndex, _voices.Count - writeIndex);
        PublishVoices();
    }

    private void PublishVoices()
    {
        var view = new MixerVoice[_voices.Count];
        _voices.CopyTo(view);
        Volatile.Write(ref _voiceView, view);
    }

    private static void CloseSource(MixerVoice voice)
    {
        try
        {
            (voice.Source as IDisposable)?.Dispose();
        }
        catch
        {
        }
    }

    private void ComputePeak(ReadOnlySpan<float> output)
    {
        float peak = 0;
        float left = 0;
        float right = 0;
        for (var index = 0; index < output.Length; index++)
        {
            var magnitude = Math.Abs(output[index]);
            if (magnitude > peak)
            {
                peak = magnitude;
            }
            var channel = index % _channels;
            if (channel == 0)
            {
                if (magnitude > left)
                {
                    left = magnitude;
                }
            }
            else if (channel == 1)
            {
                if (magnitude > right)
                {
                    right = magnitude;
                }
            }
        }
        Peak = peak;
        PeakLeft = left;
        PeakRight = _channels > 1 ? right : peak;
    }
}
