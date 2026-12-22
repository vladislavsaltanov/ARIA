namespace Aria.App.Views.SettingsSections;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;

public sealed class SpectroPreview : Control
{
    private const int Columns = 96;
    private const int Rows = 44;
    private const int TicksPerColumn = 6;
    private static readonly Color Low = Color.Parse("#0C0D0E");
    private static readonly Color Mid = Color.Parse("#5E2E5C");
    private static readonly Color Hot = Color.Parse("#C8643A");
    private static readonly Color Peak = Color.Parse("#FFBC52");
    private static readonly IBrush BackBrush = new ImmutableSolidColorBrush(Low);
    private static readonly IBrush EmptyTextBrush = new ImmutableSolidColorBrush(Color.Parse("#5A5C5D"));
    private static readonly IBrush MarkerLabelBrush = new ImmutableSolidColorBrush(Color.Parse("#E60F1011"));
    private static readonly IBrush MarkerTextBrush = new ImmutableSolidColorBrush(Color.Parse("#FFBC52"));
    private static readonly Pen GridPen = new(new ImmutableSolidColorBrush(Color.Parse("#26FFFFFF")), 1);
    private static readonly Pen MarkerPen = new(new ImmutableSolidColorBrush(Color.Parse("#CCFFBC52")), 1);
    private readonly float[,] _history = new float[Columns, Rows];
    private readonly float[] _pending = new float[Rows];
    private float[]? _latestBands;
    private int _head;
    private int _filled;
    private int _pendingTicks;
    private int _markerBand = -1;
    private double _markerHz;
    private bool _hasSignal;

    public bool HasSignal => _hasSignal;

    public double? MarkerFrequencyHz => _markerBand >= 0 ? _markerHz : null;

    public double MarkerDb => _markerBand >= 0 && _latestBands is not null
        ? Math.Clamp(_latestBands[_markerBand] * 80.0 - 80.0, -80.0, 0.0)
        : -80.0;

    public void PushFrame(float[] bands)
    {
        if (bands.Length == 0)
        {
            return;
        }
        _latestBands = bands;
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
            var value = (float)(bands[low] * (1 - fraction) + bands[high] * fraction);
            if (value > _pending[row])
            {
                _pending[row] = value;
            }
        }
        _pendingTicks++;
        if (_pendingTicks >= TicksPerColumn)
        {
            for (var row = 0; row < Rows; row++)
            {
                _history[_head, row] = _pending[row];
                _pending[row] = 0f;
            }
            _pendingTicks = 0;
            _head = (_head + 1) % Columns;
            if (_filled < Columns)
            {
                _filled++;
            }
        }
        InvalidateVisual();
    }

    public void Clear()
    {
        Array.Clear(_history);
        Array.Clear(_pending);
        _latestBands = null;
        _head = 0;
        _filled = 0;
        _pendingTicks = 0;
        _markerBand = -1;
        _hasSignal = false;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed)
        {
            _markerBand = -1;
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        if (!point.Properties.IsLeftButtonPressed || Bounds.Height < 2)
        {
            return;
        }
        var t = Math.Clamp(1.0 - point.Position.Y / Bounds.Height, 0.0, 1.0);
        _markerHz = 20.0 * Math.Pow(1000.0, t);
        _markerBand = Math.Clamp((int)(t * 64.0), 0, 63);
        InvalidateVisual();
        e.Handled = true;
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
            if (c >= _filled)
            {
                continue;
            }
            var historyIndex = (_head - 1 - c + Columns * 2) % Columns;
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
        if (_markerBand >= 0)
        {
            var t = Math.Log(_markerHz / 20.0, 1000.0);
            var y = Math.Round((1.0 - t) * height) + 0.5;
            context.DrawLine(MarkerPen, new Point(0, y), new Point(width, y));
            var frequency = _markerHz >= 1000.0
                ? $"{(_markerHz / 1000.0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} кГц"
                : $"{_markerHz.ToString("0", System.Globalization.CultureInfo.InvariantCulture)} Гц";
            var level = _latestBands is null ? "— дБ" : $"{MarkerDb.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} дБ";
            var label = new FormattedText($"{frequency} · {level}", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"), FlowDirection.LeftToRight, Typeface.Default, 11.5, MarkerTextBrush);
            var labelWidth = label.Width + 12;
            var labelHeight = label.Height + 6;
            var labelX = Math.Clamp(8.0, 4.0, Math.Max(4.0, width - labelWidth - 4.0));
            var labelY = Math.Clamp(y - labelHeight - 4.0, 2.0, Math.Max(2.0, height - labelHeight - 2.0));
            var rect = new Rect(labelX, labelY, labelWidth, labelHeight);
            context.FillRectangle(MarkerLabelBrush, rect);
            context.DrawRectangle(null, MarkerPen, rect);
            context.DrawText(label, new Point(labelX + 6, labelY + 3));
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
