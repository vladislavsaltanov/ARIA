using Aria.Core.Playback;

namespace Aria.Audio.Tests;

public sealed class SignalGeneratorTests
{
    private const int SampleRate = 48000;
    private const int Channels = 2;

    [Fact]
    public void Off_LeavesBufferUntouched()
    {
        var generator = new SignalGenerator();
        var buffer = new float[Channels * 4800];
        Array.Fill(buffer, 0.25f);

        generator.Render(buffer, Channels, SampleRate, GeneratorSettings.Off);

        Assert.All(buffer, sample => Assert.Equal(0.25f, sample));
    }

    [Theory]
    [InlineData(NoiseKind.White)]
    [InlineData(NoiseKind.Pink)]
    [InlineData(NoiseKind.Brown)]
    public void Noise_ProducesSignalInBothChannels(NoiseKind kind)
    {
        var generator = new SignalGenerator();
        var buffer = new float[Channels * SampleRate / 2];
        var settings = new GeneratorSettings(true, kind, -12.0, false, 1000.0, -24.0);

        generator.Render(buffer, Channels, SampleRate, settings);

        var left = Rms(buffer, 0, 0.3);
        var right = Rms(buffer, 1, 0.3);
        Assert.True(left > 0.003, $"{kind} left rms {left} is too quiet.");
        Assert.True(right > 0.003, $"{kind} right rms {right} is too quiet.");
        Assert.True(left < 0.6, $"{kind} left rms {left} is too loud.");
        Assert.Equal(left, right, 6);
    }

    [Fact]
    public void Tone_ProducesConfiguredFrequencyAndLevel()
    {
        var generator = new SignalGenerator();
        var buffer = new float[Channels * SampleRate];
        var settings = new GeneratorSettings(false, NoiseKind.White, -24.0, true, 1000.0, -6.0);

        generator.Render(buffer, Channels, SampleRate, settings);

        var start = SampleRate / 4;
        var crossings = 0;
        var previous = buffer[start * Channels];
        for (var frame = start + 1; frame < start + SampleRate / 4; frame++)
        {
            var current = buffer[frame * Channels];
            if ((previous < 0 && current >= 0) || (previous >= 0 && current < 0))
            {
                crossings++;
            }
            previous = current;
        }
        var rms = Rms(buffer, 0, 0.5);
        Assert.InRange(crossings, 480, 520);
        Assert.InRange(rms, 0.30, 0.40);
    }

    [Fact]
    public void Render_SteadyState_DoesNotAllocate()
    {
        var generator = new SignalGenerator();
        var buffer = new float[Channels * 4800];
        var settings = new GeneratorSettings(true, NoiseKind.Pink, -12.0, true, 1000.0, -12.0);
        for (var block = 0; block < 10; block++)
        {
            generator.Render(buffer, Channels, SampleRate, settings);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var block = 0; block < 10; block++)
        {
            generator.Render(buffer, Channels, SampleRate, settings);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
    }

    private static double Rms(float[] buffer, int channel, double fromSeconds)
    {
        var start = (int)(fromSeconds * SampleRate);
        var frames = buffer.Length / Channels;
        double sum = 0;
        var count = 0;
        for (var frame = start; frame < frames; frame++)
        {
            var value = buffer[frame * Channels + channel];
            sum += value * value;
            count++;
        }
        return Math.Sqrt(sum / count);
    }
}
