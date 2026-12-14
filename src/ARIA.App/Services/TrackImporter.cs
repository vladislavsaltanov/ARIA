namespace Aria.App.Services;

using Aria.Audio;
using Aria.Core.Model;

public sealed record ImportedTrack(Track Track, WaveformPeaks? Peaks);

public sealed class TrackImporter
{
    private readonly WaveformScanner _scanner;

    public TrackImporter(MiniaudioSourceFactory factory, WaveformScanner scanner)
    {
        _scanner = scanner;
    }

    public ImportedTrack? Import(string filePath, int pointsPerSecond = 25)
    {
        var trackId = TrackId.New();
        var (peaks, totalFrames) = _scanner.ScanWithCount(filePath, trackId, pointsPerSecond);
        if (peaks is null || totalFrames == 0)
        {
            return null;
        }

        var duration = TimeSpan.FromSeconds(totalFrames / (double)peaks.SampleRate);
        if (Mp3Gapless.TryRead(filePath, out var gap))
        {
            duration -= gap.Delay() + gap.Padding();
            if (duration <= TimeSpan.Zero)
            {
                return null;
            }
        }
        var track = new Track(
            trackId,
            filePath,
            TrackMetadata.ReadDisplayName(filePath) ?? Path.GetFileNameWithoutExtension(filePath),
            duration,
            new TrackDefaults());
        return new ImportedTrack(track, peaks);
    }

    public Track RefreshDisplayName(Track track)
    {
        if (track.DefaultName != Path.GetFileNameWithoutExtension(track.FilePath))
        {
            return track;
        }
        var name = TrackMetadata.ReadDisplayName(track.FilePath);
        return name is not null && name != track.DefaultName ? track with { DefaultName = name } : track;
    }
}
