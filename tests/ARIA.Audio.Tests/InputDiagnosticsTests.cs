namespace Aria.Audio.Tests;

public sealed class InputDiagnosticsTests
{
    private const int Bands = 96;

    [Fact]
    public void Silence_ProducesNoAlerts()
    {
        var diagnostics = new InputDiagnostics();
        var spectrum = new float[Bands];
        Assert.Empty(diagnostics.Analyze(spectrum));
    }

    [Fact]
    public void Peak_Hum_IsDetectedNearMainsFrequency()
    {
        var diagnostics = new InputDiagnostics();
        var spectrum = Baseline();
        spectrum[Index(50.0)] = 0.8f;

        var alerts = diagnostics.Analyze(spectrum);

        var hum = Assert.Single(alerts, alert => alert.Kind == InputAlertKind.Hum);
        Assert.InRange(hum.FrequencyHz, 42.0, 58.0);
        Assert.True(hum.Confidence > 0.6);
    }

    [Fact]
    public void Buzz_DetectedWithSecondHarmonic()
    {
        var diagnostics = new InputDiagnostics();
        var spectrum = Baseline();
        spectrum[Index(100.0)] = 0.7f;
        spectrum[Index(200.0)] = 0.55f;

        var alerts = diagnostics.Analyze(spectrum);

        Assert.Contains(alerts, alert => alert.Kind == InputAlertKind.Buzz);
    }

    [Fact]
    public void NarrowSteadyPeak_Rings()
    {
        var diagnostics = new InputDiagnostics();
        var spectrum = Baseline();
        spectrum[Index(2400.0)] = 0.9f;

        var alerts = diagnostics.Analyze(spectrum);

        var ringing = Assert.Single(alerts, alert => alert.Kind == InputAlertKind.Ringing);
        Assert.InRange(ringing.FrequencyHz, 2200.0, 2600.0);
    }

    [Fact]
    public void RisingNarrowPeak_BecomesHowling()
    {
        var diagnostics = new InputDiagnostics();
        var levels = new[] { 0.36f, 0.42f, 0.5f, 0.6f };
        IReadOnlyList<InputAlert>? last = null;
        foreach (var level in levels)
        {
            var spectrum = Baseline();
            spectrum[Index(2400.0)] = level;
            last = diagnostics.Analyze(spectrum);
        }

        Assert.NotNull(last);
        Assert.Contains(last!, alert => alert.Kind == InputAlertKind.Howling);
    }

    [Fact]
    public void ClippingPeak_IsReported()
    {
        var diagnostics = new InputDiagnostics();
        var alerts = diagnostics.Analyze(new float[Bands], peakAmplitude: 1.0);
        Assert.Contains(alerts, alert => alert.Kind == InputAlertKind.Clipping);
    }

    private static float[] Baseline()
    {
        var spectrum = new float[Bands];
        Array.Fill(spectrum, 0.05f);
        return spectrum;
    }

    private static int Index(double frequency) =>
        (int)Math.Round(Math.Log(frequency / 20.0) / Math.Log(1000.0) * (Bands - 1));
}
