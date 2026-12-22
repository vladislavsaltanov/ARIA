namespace Aria.Core.Playback;

public enum NoiseKind
{
    White,
    Pink,
    Brown,
}

public sealed record GeneratorSettings(
    bool NoiseEnabled,
    NoiseKind NoiseKind,
    double NoiseLevelDb,
    bool ToneEnabled,
    double ToneHz,
    double ToneLevelDb)
{
    public static GeneratorSettings Off { get; } = new(false, NoiseKind.White, -24.0, false, 1000.0, -24.0);
}
