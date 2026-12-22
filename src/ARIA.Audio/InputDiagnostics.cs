namespace Aria.Audio;

public enum InputAlertKind
{
    Hum,
    Buzz,
    Ringing,
    Howling,
    Clipping,
}

public sealed record InputAlert(InputAlertKind Kind, string Title, string Detail, double FrequencyHz, double Confidence);

public sealed class InputDiagnostics
{
    private const double MinHz = 20.0;
    private const double MaxHz = 20000.0;
    private readonly Queue<(double Frequency, double Level, long Tick)> _peaks = new();
    private long _tick;

    public IReadOnlyList<InputAlert> Analyze(float[] spectrum, double peakAmplitude = 0.0)
    {
        var alerts = new List<InputAlert>();
        if (peakAmplitude >= 0.995)
        {
            alerts.Add(new InputAlert(InputAlertKind.Clipping, "Перегрузка входа", "Пик сигнала достигает 0 dBFS — возможен клиппинг", 0, 0.9));
        }
        if (spectrum.Length < 8)
        {
            return alerts;
        }
        _tick++;
        var bands = spectrum.Length;
        var maxDb = -80.0;
        for (var i = 0; i < bands; i++)
        {
            var db = spectrum[i] * 80.0 - 80.0;
            if (db > maxDb)
            {
                maxDb = db;
            }
        }
        if (maxDb < -55.0)
        {
            return alerts;
        }
        var humIndex = PeakIndex(spectrum, 45.0, 65.0);
        if (humIndex >= 0)
        {
            var humDb = Db(spectrum, humIndex);
            var prominence = humDb - NeighborDb(spectrum, humIndex, 4);
            if (humDb > -50.0 && prominence >= 8.0)
            {
                var frequency = FrequencyAt(spectrum, humIndex);
                alerts.Add(new InputAlert(
                    InputAlertKind.Hum,
                    "Гул сети",
                    $"{frequency:0} Гц · {humDb:0.0} дБ · пик +{prominence:0} дБ над соседями",
                    frequency,
                    Math.Clamp(0.5 + prominence / 40.0, 0.5, 0.95)));
            }
        }
        var buzzIndex = PeakIndex(spectrum, 90.0, 130.0);
        if (buzzIndex >= 0)
        {
            var buzzDb = Db(spectrum, buzzIndex);
            var buzzProm = buzzDb - NeighborDb(spectrum, buzzIndex, 4);
            var harmonicIndex = PeakIndex(spectrum, 180.0, 260.0);
            var harmonicProm = harmonicIndex >= 0 ? Db(spectrum, harmonicIndex) - NeighborDb(spectrum, harmonicIndex, 4) : 0;
            if (buzzDb > -50.0 && buzzProm >= 7.0 && harmonicProm >= 5.0)
            {
                var frequency = FrequencyAt(spectrum, buzzIndex);
                alerts.Add(new InputAlert(
                    InputAlertKind.Buzz,
                    "Buzz (гармоники сети)",
                    $"{frequency:0} Гц + гармоника {(frequency * 2):0} Гц · пик +{buzzProm:0} дБ",
                    frequency,
                    Math.Clamp(0.5 + (buzzProm + harmonicProm) / 60.0, 0.5, 0.9)));
            }
        }
        var narrowIndex = StrongestNarrowPeak(spectrum, 150.0, 10000.0);
        if (narrowIndex >= 0)
        {
            var peakDb = Db(spectrum, narrowIndex);
            var prominence = peakDb - NeighborDb(spectrum, narrowIndex, 4);
            var frequency = FrequencyAt(spectrum, narrowIndex);
            var earliest = _peaks.Where(p => _tick - p.Tick <= 12 && Math.Abs(p.Frequency - frequency) / frequency < 0.08).OrderBy(p => p.Tick).FirstOrDefault();
            var hasHistory = earliest != default && _tick - earliest.Tick >= 2;
            var rise = hasHistory ? peakDb - earliest.Level : 0.0;
            var seconds = hasHistory ? (_tick - earliest.Tick) * 0.1 : 0.0;
            if (hasHistory && rise >= 4.0)
            {
                alerts.Add(new InputAlert(
                    InputAlertKind.Howling,
                    "Заводка",
                    $"≈ {frequency:0} Гц · рост +{rise:0.0} дБ за {seconds:0.0} с · узкая полоса",
                    frequency,
                    Math.Clamp(0.6 + rise / 24.0, 0.6, 0.95)));
            }
            else if (prominence >= 10.0 && peakDb > -45.0)
            {
                alerts.Add(new InputAlert(
                    InputAlertKind.Ringing,
                    "Звон",
                    $"≈ {frequency:0} Гц · узкий пик +{prominence:0} дБ · {peakDb:0.0} дБ",
                    frequency,
                    0.65));
            }
            _peaks.Enqueue((frequency, peakDb, _tick));
            while (_peaks.Count > 16)
            {
                _peaks.Dequeue();
            }
        }
        return alerts;
    }

    public void Reset()
    {
        _peaks.Clear();
        _tick = 0;
    }

    private static double FrequencyAt(float[] spectrum, int index) =>
        MinHz * Math.Pow(MaxHz / MinHz, index / (double)(spectrum.Length - 1));

    private static double Db(float[] spectrum, int index) => spectrum[index] * 80.0 - 80.0;

    private static double NeighborDb(float[] spectrum, int index, int radius)
    {
        double sum = 0;
        var count = 0;
        for (var offset = -radius; offset <= radius; offset++)
        {
            if (Math.Abs(offset) <= 1)
            {
                continue;
            }
            var i = index + offset;
            if (i < 0 || i >= spectrum.Length)
            {
                continue;
            }
            sum += Db(spectrum, i);
            count++;
        }
        return count == 0 ? -80.0 : sum / count;
    }

    private static int PeakIndex(float[] spectrum, double minHz, double maxHz)
    {
        var best = -1;
        var bestValue = float.MinValue;
        var bands = spectrum.Length;
        for (var i = 0; i < bands; i++)
        {
            var frequency = FrequencyAt(spectrum, i);
            if (frequency < minHz || frequency > maxHz)
            {
                continue;
            }
            if (spectrum[i] > bestValue)
            {
                bestValue = spectrum[i];
                best = i;
            }
        }
        return best;
    }

    private static int StrongestNarrowPeak(float[] spectrum, double minHz, double maxHz)
    {
        var best = -1;
        var bestScore = double.MinValue;
        var bands = spectrum.Length;
        for (var i = 2; i < bands - 2; i++)
        {
            var frequency = FrequencyAt(spectrum, i);
            if (frequency < minHz || frequency > maxHz)
            {
                continue;
            }
            if (!(spectrum[i] > spectrum[i - 1] && spectrum[i] >= spectrum[i + 1] && spectrum[i] > spectrum[i - 2] && spectrum[i] >= spectrum[i + 2]))
            {
                continue;
            }
            var db = Db(spectrum, i);
            if (db <= -50.0)
            {
                continue;
            }
            var prominence = db - Math.Max(Db(spectrum, i - 2), Db(spectrum, i + 2));
            if (prominence < 6.0)
            {
                continue;
            }
            var score = db + prominence;
            if (score > bestScore)
            {
                bestScore = score;
                best = i;
            }
        }
        return best;
    }
}
