namespace Aria.App.Views.SettingsSections;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

public sealed class SpectroPreview : Control
{
    private const int Columns = 96;
    private const int Rows = 44;
    private static readonly Color Low = Color.Parse("#0C0D0E");
    private static readonly Color Mid = Color.Parse("#5E2E5C");
    private static readonly Color Hot = Color.Parse("#C8643A");
    private static readonly Color Peak = Color.Parse("#FFBC52");
    private static readonly IBrush BackBrush = new ImmutableSolidColorBrush(Low);
    private static readonly IBrush EmptyTextBrush = new ImmutableSolidColorBrush(Color.Parse("#5A5C5D"));
    private static readonly Pen GridPen = new(new ImmutableSolidColorBrush(Color.Parse("#26FFFFFF")), 1);
    private readonly float[,] _history = new float[Columns, Rows];
    private int _head;
    private int _filled;
    private bool _hasSignal;

    public bool HasSignal => _hasSignal;

    public void PushFrame(float[] bands)
    {
        if (bands.Length == 0)
        {
            return;
        }
        var maxBand = 0f;
        for (var band = 0; band < bands.Length; band++)
        {
            if (bands[band] > maxBand)
            {
                maxBand = bands[band];
            }
        }
        _hasSignal = maxBand > 0.04f;
        for (var row = 0; row < Rows; row++)
        {
            var source = row / (double)Rows * (bands.Length - 1);
            var low = (int)Math.Floor(source);
            var high = Math.Min(low + 1, bands.Length - 1);
            var fraction = source - low;
            _history[_head, row] = (float)(bands[low] * (1 - fraction) + bands[high] * fraction);
        }
        _head = (_head + 1) % Columns;
        if (_filled < Columns)
        {
            _filled++;
        }
        InvalidateVisual();
    }

    public void Clear()
    {
        Array.Clear(_history);
        _head = 0;
        _filled = 0;
        _hasSignal = false;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width < 2 || height < 2)
        {
            return;
        }
        context.FillRectangle(BackBrush, new Rect(0, 0, width, height));
        var cellW = width / Columns;
        var cellH = height / Rows;
        for (var c = 0; c < Columns; c++)
        {
            var historyIndex = (_head - 1 - c + Columns * 2) % Columns;
            var age = c;
            if (age >= _filled)
            {
                continue;
            }
            for (var r = 0; r < Rows; r++)
            {
                var value = _history[historyIndex, r];
                if (value < 0.08f)
                {
                    continue;
                }
                var color = value < 0.42f
                    ? Lerp(Low, Mid, value / 0.42)
                    : value < 0.74f
                        ? Lerp(Mid, Hot, (value - 0.42) / 0.32)
                        : Lerp(Hot, Peak, (value - 0.74) / 0.26);
                context.FillRectangle(new ImmutableSolidColorBrush(color), new Rect(c * cellW, (Rows - 1 - r) * cellH, cellW + 0.6, cellH + 0.6));
            }
        }
        for (var i = 1; i < 5; i++)
        {
            var y = Math.Round(height * i / 5.0) + 0.5;
            context.DrawLine(GridPen, new Point(0, y), new Point(width, y));
        }
        if (_filled == 0)
        {
            var text = new FormattedText("нет потока", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"), FlowDirection.LeftToRight, Typeface.Default, 12, EmptyTextBrush);
            context.DrawText(text, new Point((width - text.Width) / 2, (height - text.Height) / 2));
        }
    }

    private static Color Lerp(Color a, Color b, double t)
    {
        var k = Math.Clamp(t, 0, 1);
        return Color.FromRgb(
            (byte)(a.R + (b.R - a.R) * k),
            (byte)(a.G + (b.G - a.G) * k),
            (byte)(a.B + (b.B - a.B) * k));
    }
}
