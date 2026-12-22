namespace Aria.Audio;

public sealed class SpectrumAnalyzer
{
    private readonly int _fftSize;
    private readonly double[] _window;
    private readonly double[] _real;
    private readonly double[] _imag;
    private readonly int[] _bandStart;
    private readonly int[] _bandEnd;
    private readonly int[] _bitReverse;

    public SpectrumAnalyzer(int fftSize = 2048, int bands = 64, double minHz = 20.0, double maxHz = 20000.0)
    {
        if (fftSize < 64 || (fftSize & (fftSize - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fftSize));
        }
        _fftSize = fftSize;
        _window = new double[fftSize];
        for (var i = 0; i < fftSize; i++)
        {
            _window[i] = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / (fftSize - 1));
        }
        _real = new double[fftSize];
        _imag = new double[fftSize];
        _bitReverse = new int[fftSize];
        var bits = (int)Math.Log2(fftSize);
        for (var i = 0; i < fftSize; i++)
        {
            var reversed = 0;
            for (var b = 0; b < bits; b++)
            {
                reversed = (reversed << 1) | ((i >> b) & 1);
            }
            _bitReverse[i] = reversed;
        }
        _bandStart = new int[bands];
        _bandEnd = new int[bands];
        var ratio = maxHz / minHz;
        for (var band = 0; band < bands; band++)
        {
            var f0 = minHz * Math.Pow(ratio, band / (double)bands);
            var f1 = minHz * Math.Pow(ratio, (band + 1) / (double)bands);
            var b0 = Math.Clamp((int)Math.Floor(f0 * fftSize / 48000.0), 1, fftSize / 2 - 1);
            var b1 = Math.Clamp((int)Math.Ceiling(f1 * fftSize / 48000.0), b0 + 1, fftSize / 2);
            _bandStart[band] = b0;
            _bandEnd[band] = b1;
        }
    }

    public float[] Analyze(float[] samples, int channels, int frames, int sampleRate = 48000)
    {
        var bands = _bandStart.Length;
        var result = new float[bands];
        if (frames <= 0 || channels <= 0 || samples.Length < frames * channels)
        {
            return result;
        }
        var offset = Math.Max(0, frames - _fftSize) * channels;
        var count = Math.Min(frames, _fftSize);
        var startFrame = frames - count;
        for (var i = 0; i < _fftSize; i++)
        {
            var frame = i < count ? startFrame + i : frames - 1;
            var sum = 0.0;
            for (var channel = 0; channel < channels; channel++)
            {
                sum += samples[frame * channels + channel];
            }
            var sample = sum / channels;
            var reversed = _bitReverse[i];
            _real[reversed] = sample * (i < count ? _window[i] : 0.0);
            _imag[reversed] = 0.0;
        }
        for (var size = 2; size <= _fftSize; size <<= 1)
        {
            var half = size >> 1;
            var angle = -2.0 * Math.PI / size;
            var wReal = Math.Cos(angle);
            var wImag = Math.Sin(angle);
            for (var start = 0; start < _fftSize; start += size)
            {
                var curReal = 1.0;
                var curImag = 0.0;
                for (var k = 0; k < half; k++)
                {
                    var a = start + k;
                    var b = a + half;
                    var tReal = _real[b] * curReal - _imag[b] * curImag;
                    var tImag = _real[b] * curImag + _imag[b] * curReal;
                    _real[b] = _real[a] - tReal;
                    _imag[b] = _imag[a] - tImag;
                    _real[a] += tReal;
                    _imag[a] += tImag;
                    var nextReal = curReal * wReal - curImag * wImag;
                    curImag = curReal * wImag + curImag * wReal;
                    curReal = nextReal;
                }
            }
        }
        var scale = 2.0 / _fftSize;
        for (var band = 0; band < bands; band++)
        {
            var peak = 0.0;
            var hi = Math.Min(_bandEnd[band], _fftSize / 2);
            for (var bin = _bandStart[band]; bin < hi; bin++)
            {
                var magnitude = Math.Sqrt(_real[bin] * _real[bin] + _imag[bin] * _imag[bin]) * scale;
                if (magnitude > peak)
                {
                    peak = magnitude;
                }
            }
            var db = 20.0 * Math.Log10(Math.Max(peak, 1e-6));
            result[band] = (float)Math.Clamp((db + 80.0) / 80.0, 0.0, 1.0);
        }
        return result;
    }
}
