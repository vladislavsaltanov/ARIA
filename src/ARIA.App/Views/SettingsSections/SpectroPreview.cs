namespace Aria.App.Views.SettingsSections;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;

public sealed class SpectroPreview : Control
{
    private const int Columns = 150;
    private const int Rows = 96;
    private const int TicksPerColumn = 4;
    private const double MinHz = 20.0;
    private const double MaxHz = 20000.0;
    private static readonly Color Low = Color.Parse("#0C0D0E");
    private static readonly Color Mid = Color.Parse("#5E2E5C");
    private static readonly Color Hot = Color.Parse("#C8643A");
    private static readonly Color Peak = Color.Parse("#FFBC52");
    private static readonly IBrush BackBrush = new ImmutableSolidColorBrush(Low);
    private static readonly IBrush EmptyTextBrush = new ImmutableSolidColorBrush(Color.Parse("#5A5C5D"));
    private static readonly IBrush MarkerLabelBrush = new ImmutableSolidColorBrush(Color.Parse("#B30F1011"));
    private static readonly IBrush MarkerTextBrush = new ImmutableSolidColorBrush(Color.Parse("#E6FFBC52"));
    private static readonly Pen GridPen = new(new ImmutableSolidColorBrush(Color.Parse("#26FFFFFF")), 1);
    private static readonly Pen MarkerPen = new(new ImmutableSolidColorBrush(Color.Parse("#80FFBC52")), 1);
    private readonly float[,] _history = new float[Columns, Rows];
    private readonly float[] _pending = new float[Rows];
    private float[]? _latestBands;
    private int _head;
    private int _filled;
    private int _pendingTicks;
    private bool _markerActive;
    private bool _draggingMarker;
    private double _markerT;
    private bool _hasSignal;

    public bool HasSignal => _hasSignal;

    public double? MarkerFrequencyHz => _markerActive ? FrequencyForT(_markerT) : null;

    public double MarkerDb
    {
        get
        {
            if (!_markerActive || _latestBands is null || _latestBands.Length == 0)
            {
                return -80.0;
            }
            var band = Math.Clamp((int)Math.Round(_markerT * (_latestBands.Length - 1)), 0, _latestBands.Length - 1);
            return Math.Clamp(_latestBands[band] * 80.0 - 80.0, -80.0, 0.0);
        }
    }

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
        _markerActive = false;
        _draggingMarker = false;
        _hasSignal = false;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed)
        {
            _markerActive = false;
            _draggingMarker = false;
            e.Pointer.Capture(null);
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        if (!point.Properties.IsLeftButtonPressed || Bounds.Height < 2)
        {
            return;
        }
        _markerActive = true;
        _draggingMarker = true;
        _markerT = TForY(point.Position.Y);
        e.Pointer.Capture(this);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_markerActive || !_draggingMarker)
        {
            return;
        }
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed)
        {
            _draggingMarker = false;
            e.Pointer.Capture(null);
            return;
        }
        _markerT = TForY(point.Position.Y);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_draggingMarker)
        {
            _draggingMarker = false;
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _draggingMarker = false;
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
        if (_markerActive)
        {
            var y = Math.Round((1.0 - _markerT) * height) + 0.5;
            context.DrawLine(MarkerPen, new Point(0, y), new Point(width, y));
            var frequencyHz = FrequencyForT(_markerT);
            var frequency = frequencyHz >= 1000.0
                ? $"{(frequencyHz / 1000.0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} кГц"
                : $"{frequencyHz.ToString("0", System.Globalization.CultureInfo.InvariantCulture)} Гц";
            var level = _latestBands is null ? "— дБ" : $"{MarkerDb.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} дБ";
            var label = new FormattedText($"{frequency} · {level}", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"), FlowDirection.LeftToRight, Typeface.Default, 11.5, MarkerTextBrush);
            var labelWidth = label.Width + 12;
            var labelHeight = label.Height + 6;
            var labelX = 8.0;
            var labelY = Math.Clamp(y - labelHeight - 4.0, 2.0, Math.Max(2.0, height - labelHeight - 2.0));
            var rect = new Rect(labelX, labelY, labelWidth, labelHeight);
            context.FillRectangle(MarkerLabelBrush, rect);
            context.DrawRectangle(null, MarkerPen, rect);
            context.DrawText(label, new Point(labelX + 6, labelY + 3));
        }
    }

    private double TForY(double y) => Math.Clamp(1.0 - y / Math.Max(1.0, Bounds.Height), 0.0, 1.0);

    private static double FrequencyForT(double t) => MinHz * Math.Pow(MaxHz / MinHz, Math.Clamp(t, 0.0, 1.0));

    private static Color Lerp(Color a, Color b, double t)
    {
        var k = Math.Clamp(t, 0, 1);
        return Color.FromRgb(
            (byte)(a.R + (b.R - a.R) * k),
            (byte)(a.G + (b.G - a.G) * k),
            (byte)(a.B + (b.B - a.B) * k));
    }
}
