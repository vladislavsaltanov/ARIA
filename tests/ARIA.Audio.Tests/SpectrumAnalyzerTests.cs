namespace Aria.Audio.Tests;

public sealed class SpectrumAnalyzerTests
{
    [Fact]
    public void Analyze_Sine_ProducesPeakNearItsBand()
    {
        const int sampleRate = 48000;
        const int frames = 2048;
        var analyzer = new SpectrumAnalyzer(2048, 64);
        var samples = new float[frames];
        for (var i = 0; i < frames; i++)
        {
            samples[i] = (float)(0.5 * Math.Sin(2.0 * Math.PI * 1000.0 * i / sampleRate));
        }

        var spectrum = analyzer.Analyze(samples, 1, frames, sampleRate);

        var peak = Array.IndexOf(spectrum, spectrum.Max());
        Assert.InRange(peak, 34, 38);
        Assert.True(spectrum[peak] > 0.6, $"peak {spectrum[peak]}");
    }

    [Fact]
    public void Analyze_Silence_IsQuiet()
    {
        var analyzer = new SpectrumAnalyzer(1024, 32);
        var samples = new float[1024];

        var spectrum = analyzer.Analyze(samples, 1, 1024, 48000);

        Assert.All(spectrum, value => Assert.True(value < 0.05f, $"band {value}"));
    }

    [Fact]
    public void Analyze_StereoMixesChannels()
    {
        var analyzer = new SpectrumAnalyzer(1024, 32);
        var samples = new float[2048];
        for (var i = 0; i < 1024; i++)
        {
            var value = (float)(0.4 * Math.Sin(2.0 * Math.PI * 440.0 * i / 48000.0));
            samples[i * 2] = value;
            samples[i * 2 + 1] = value;
        }

        var spectrum = analyzer.Analyze(samples, 2, 1024, 48000);

        Assert.Contains(spectrum, value => value > 0.5f);
    }

    [Fact]
    public void InputDevices_List_DoesNotThrow()
    {
        var devices = InputDevices.List();
        Assert.NotNull(devices);
    }
}
