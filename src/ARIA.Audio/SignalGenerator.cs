using Aria.Core.Playback;

namespace Aria.Audio;

public sealed class SignalGenerator
{
    private ulong _rng = 0x9E3779B97F4A7C15UL;
    private double _b0, _b1, _b2, _b3, _b4, _b5, _b6;
    private double _brown;
    private double _phase;
    private float _noiseRamp;
    private float _toneRamp;

    public void Render(Span<float> samples, int channels, int sampleRate, GeneratorSettings settings)
    {
        var frames = samples.Length / channels;
        var noiseOn = settings.NoiseEnabled;
        var toneOn = settings.ToneEnabled;
        if (!noiseOn && !toneOn && _noiseRamp < 1e-4f && _toneRamp < 1e-4f)
        {
            return;
        }
        var step = 1f / (0.01f * sampleRate);
        var noiseGain = (float)Math.Pow(10.0, Math.Clamp(settings.NoiseLevelDb, -60.0, 0.0) / 20.0);
        var toneGain = (float)Math.Pow(10.0, Math.Clamp(settings.ToneLevelDb, -60.0, 0.0) / 20.0);
        var toneHz = Math.Clamp(settings.ToneHz, 20.0, 20000.0);
        var toneStep = 2.0 * Math.PI * toneHz / sampleRate;
        for (var frame = 0; frame < frames; frame++)
        {
            _noiseRamp = MoveTowards(_noiseRamp, noiseOn ? 1f : 0f, step);
            _toneRamp = MoveTowards(_toneRamp, toneOn ? 1f : 0f, step);
            var noiseSample = 0f;
            if (_noiseRamp > 0f)
            {
                var white = NextWhite();
                noiseSample = settings.NoiseKind switch
                {
                    NoiseKind.Pink => NextPink(white),
                    NoiseKind.Brown => NextBrown(white),
                    _ => white,
                };
                noiseSample *= _noiseRamp * noiseGain;
            }
            var toneSample = 0f;
            if (_toneRamp > 0f)
            {
                toneSample = (float)(Math.Sin(_phase) * _toneRamp * toneGain);
                _phase += toneStep;
                if (_phase > 2.0 * Math.PI)
                {
                    _phase -= 2.0 * Math.PI;
                }
            }
            var mixed = noiseSample + toneSample;
            var offset = frame * channels;
            for (var channel = 0; channel < channels; channel++)
            {
                samples[offset + channel] += mixed;
            }
        }
    }

    private float NextWhite()
    {
        _rng ^= _rng << 13;
        _rng ^= _rng >> 7;
        _rng ^= _rng << 17;
        return ((_rng >> 40) / (float)(1UL << 24)) * 2f - 1f;
    }

    private float NextPink(float white)
    {
        _b0 = 0.99886 * _b0 + white * 0.0555179;
        _b1 = 0.99332 * _b1 + white * 0.0750759;
        _b2 = 0.96900 * _b2 + white * 0.1538520;
        _b3 = 0.86650 * _b3 + white * 0.3104856;
        _b4 = 0.55000 * _b4 + white * 0.5329522;
        _b5 = -0.7616 * _b5 - white * 0.0168980;
        var pink = _b0 + _b1 + _b2 + _b3 + _b4 + _b5 + _b6 + white * 0.5362;
        _b6 = white * 0.115926;
        return (float)(pink * 0.11);
    }

    private float NextBrown(float white)
    {
        _brown = (_brown + white * 0.02) * 0.998;
        return (float)Math.Clamp(_brown * 3.5, -1.0, 1.0);
    }

    private static float MoveTowards(float current, float target, float step) =>
        current < target ? Math.Min(target, current + step) : Math.Max(target, current - step);
}
