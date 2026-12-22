namespace Aria.App.Views.SettingsSections;

using System.ComponentModel;
using System.Globalization;
using Aria.App.ViewModels.Settings;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;

public sealed class EqCurveControl : Control
{
    public static readonly StyledProperty<IReadOnlyList<AudioSectionVm.EqBandVm>?> BandsProperty =
        AvaloniaProperty.Register<EqCurveControl, IReadOnlyList<AudioSectionVm.EqBandVm>?>(nameof(Bands));

    private static readonly IBrush GridBrush = new ImmutableSolidColorBrush(Color.Parse("#1B1C1D"));
    private static readonly IBrush ZeroBrush = new ImmutableSolidColorBrush(Color.Parse("#2A2B2C"));
    private static readonly IBrush LabelBrush = new ImmutableSolidColorBrush(Color.Parse("#8A8C8D"));
    private static readonly IBrush CurveBrush = new ImmutableSolidColorBrush(Color.Parse("#E7E8E8"));
    private static readonly IBrush FillBrush = new ImmutableSolidColorBrush(Color.Parse("#1AF2A93B"));
    private static readonly IBrush PointBrush = new ImmutableSolidColorBrush(Color.Parse("#E7E8E8"));
    private static readonly IBrush SelectedBrush = new ImmutableSolidColorBrush(Color.Parse("#FFBC52"));
    private static readonly IBrush PanelBrush = new ImmutableSolidColorBrush(Color.Parse("#0F1011"));
    private static readonly IPen GridPen = new Pen(GridBrush, 1);
    private static readonly IPen ZeroPen = new Pen(ZeroBrush, 1);
    private static readonly IPen CurvePen = new Pen(CurveBrush, 1.6);
    private static readonly IPen PointPen = new Pen(PanelBrush, 1.4);
    private static readonly IPen SelectedPen = new Pen(PanelBrush, 1.6);

    private const double LeftPad = 42;
    private const double RightPad = 12;
    private const double TopPad = 10;
    private const double BottomPad = 20;
    private const double MinFreq = 20;
    private const double MaxFreq = 20000;
    private const double MinGain = -15;
    private const double MaxGain = 15;

    private static readonly double[] RulerFreqs = [20, 50, 100, 200, 500, 1000, 2000, 5000, 10000, 20000];
    private static readonly double[] RulerGains = [15, 10, 5, 0, -5, -10, -15];

    private readonly List<AudioSectionVm.EqBandVm> _hooked = [];
    private readonly Stack<BandSnapshot[]> _undo = new();
    private int _selected = -1;
    private int _dragging = -1;
    private bool _restoring;

    public event EventHandler<EqSelectionChangedEventArgs>? SelectionChanged;

    public EqCurveControl()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    public IReadOnlyList<AudioSectionVm.EqBandVm>? Bands
    {
        get => GetValue(BandsProperty);
        set => SetValue(BandsProperty, value);
    }

    public int SelectedIndex => _selected;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BandsProperty)
        {
            foreach (var band in _hooked)
            {
                band.PropertyChanged -= OnBandChanged;
            }
            _hooked.Clear();
            if (change.NewValue is IReadOnlyList<AudioSectionVm.EqBandVm> bands)
            {
                foreach (var band in bands)
                {
                    band.PropertyChanged += OnBandChanged;
                    _hooked.Add(band);
                }
            }
            _selected = -1;
            _dragging = -1;
            _undo.Clear();
            InvalidateVisual();
        }
    }

    private void OnBandChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_restoring)
        {
            InvalidateVisual();
        }
    }

    private void PushUndo()
    {
        var bands = Bands;
        if (bands is null || bands.Count == 0)
        {
            return;
        }
        _undo.Push([.. bands.Select(band => new BandSnapshot(band.FrequencyHz, band.GainDb))]);
    }

    private void Undo()
    {
        var bands = Bands;
        if (bands is null || _undo.Count == 0)
        {
            return;
        }
        var snapshot = _undo.Pop();
        _restoring = true;
        try
        {
            for (var i = 0; i < bands.Count && i < snapshot.Length; i++)
            {
                bands[i].GainDb = snapshot[i].GainDb;
                bands[i].FrequencyHz = snapshot[i].FrequencyHz;
            }
        }
        finally
        {
            _restoring = false;
        }
        InvalidateVisual();
    }

    private readonly record struct BandSnapshot(float FrequencyHz, double GainDb);

    private Rect PlotRect => new(LeftPad, TopPad, Math.Max(1, Bounds.Width - LeftPad - RightPad), Math.Max(1, Bounds.Height - TopPad - BottomPad));

    private double XFor(double frequency)
    {
        var rect = PlotRect;
        var t = Math.Log(frequency / MinFreq) / Math.Log(MaxFreq / MinFreq);
        return rect.X + Math.Clamp(t, 0, 1) * rect.Width;
    }

    private double YFor(double gain)
    {
        var rect = PlotRect;
        return rect.Y + (MaxGain - Math.Clamp(gain, MinGain, MaxGain)) / (MaxGain - MinGain) * rect.Height;
    }

    private double FreqForX(double x)
    {
        var rect = PlotRect;
        var t = Math.Clamp((x - rect.X) / rect.Width, 0, 1);
        return MinFreq * Math.Pow(MaxFreq / MinFreq, t);
    }

    private double GainForY(double y)
    {
        var rect = PlotRect;
        var t = Math.Clamp((y - rect.Y) / rect.Height, 0, 1);
        return MaxGain - t * (MaxGain - MinGain);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var rect = PlotRect;
        var bands = Bands;
        var font = Application.Current?.TryFindResource("MonoFont", out var fontValue) == true && fontValue is FontFamily family
            ? family
            : FontFamily.Default;
        var typeface = new Typeface(font);

        foreach (var gain in RulerGains)
        {
            var y = Math.Round(YFor(gain)) + 0.5;
            context.DrawLine(gain == 0 ? ZeroPen : GridPen, new Point(rect.X, y), new Point(rect.Right, y));
            var label = new FormattedText(
                gain > 0 ? $"+{gain:0}" : $"{gain:0}",
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                typeface,
                10,
                LabelBrush);
            context.DrawText(label, new Point(Math.Max(0, rect.X - 8 - label.Width), y - label.Height / 2));
        }

        foreach (var frequency in RulerFreqs)
        {
            var x = Math.Round(XFor(frequency)) + 0.5;
            context.DrawLine(GridPen, new Point(x, rect.Y), new Point(x, rect.Bottom));
            var text = frequency >= 1000 ? $"{frequency / 1000:0.#}k" : $"{frequency:0}";
            var label = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10, LabelBrush);
            context.DrawText(label, new Point(Math.Round(XFor(frequency)) - label.Width / 2, rect.Bottom + 5));
        }

        if (bands is { Count: > 0 })
        {
            DrawCurve(context, bands, rect);
            for (var i = 0; i < bands.Count; i++)
            {
                var band = bands[i];
                var center = new Point(XFor(band.FrequencyHz), YFor(band.GainDb));
                var selected = i == _selected;
                context.DrawEllipse(selected ? SelectedBrush : PointBrush, selected ? SelectedPen : PointPen, center, selected ? 4.5 : 3.5, selected ? 4.5 : 3.5);
            }
        }
    }

    private void DrawCurve(DrawingContext context, IReadOnlyList<AudioSectionVm.EqBandVm> bands, Rect rect)
    {
        const int samples = 180;
        var points = new Point[samples + 1];
        for (var i = 0; i <= samples; i++)
        {
            var t = i / (double)samples;
            var frequency = MinFreq * Math.Pow(MaxFreq / MinFreq, t);
            var gain = 0.0;
            foreach (var band in bands)
            {
                if (Math.Abs(band.GainDb) > 1e-6)
                {
                    gain += MagnitudeDb(frequency, band.FrequencyHz, band.GainDb, band.Q);
                }
            }
            points[i] = new Point(rect.X + t * rect.Width, YFor(gain));
        }

        var zeroY = YFor(0);
        var fill = new StreamGeometry();
        using (var ctx = fill.Open())
        {
            ctx.BeginFigure(new Point(points[0].X, zeroY), true);
            foreach (var point in points)
            {
                ctx.LineTo(point);
            }
            ctx.LineTo(new Point(points[^1].X, zeroY));
            ctx.EndFigure(true);
        }
        context.DrawGeometry(FillBrush, null, fill);

        var curve = new StreamGeometry();
        using (var ctx = curve.Open())
        {
            ctx.BeginFigure(points[0], false);
            for (var i = 1; i < points.Length; i++)
            {
                ctx.LineTo(points[i]);
            }
            ctx.EndFigure(false);
        }
        context.DrawGeometry(null, CurvePen, curve);
    }

    private static double MagnitudeDb(double frequency, double center, double gainDb, double q)
    {
        if (Math.Abs(gainDb) < 1e-9)
        {
            return 0;
        }
        var a = Math.Pow(10, gainDb / 40);
        var w0 = 2 * Math.PI * center / 48000.0;
        var alpha = Math.Sin(w0) / (2 * Math.Max(0.1, q));
        var cos = Math.Cos(w0);
        var b0 = 1 + alpha * a;
        var b1 = -2 * cos;
        var b2 = 1 - alpha * a;
        var a0 = 1 + alpha / a;
        var a1 = -2 * cos;
        var a2 = 1 - alpha / a;
        var w = 2 * Math.PI * frequency / 48000.0;
        var cosW = Math.Cos(w);
        var sinW = Math.Sin(w);
        var cos2W = Math.Cos(2 * w);
        var sin2W = Math.Sin(2 * w);
        var numRe = b0 + b1 * cosW + b2 * cos2W;
        var numIm = b1 * sinW + b2 * sin2W;
        var denRe = a0 + a1 * cosW + a2 * cos2W;
        var denIm = a1 * sinW + a2 * sin2W;
        var num = Math.Sqrt(numRe * numRe + numIm * numIm);
        var den = Math.Sqrt(denRe * denRe + denIm * denIm);
        return 20 * Math.Log10(Math.Max(1e-9, num / Math.Max(1e-9, den)));
    }

    private int NearestPoint(Point position)
    {
        var bands = Bands;
        if (bands is null || bands.Count == 0)
        {
            return -1;
        }
        var nearest = -1;
        var best = 18.0 * 18.0;
        for (var i = 0; i < bands.Count; i++)
        {
            var point = new Point(XFor(bands[i].FrequencyHz), YFor(bands[i].GainDb));
            var dx = point.X - position.X;
            var dy = point.Y - position.Y;
            var distance = dx * dx + dy * dy;
            if (distance < best)
            {
                best = distance;
                nearest = i;
            }
        }
        return nearest;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetPosition(this);
        var index = NearestPoint(point);
        if (index < 0)
        {
            Select(-1);
            return;
        }
        Select(index);
        var bands = Bands;
        if (bands is null || index >= bands.Count)
        {
            return;
        }
        if (e.ClickCount >= 2)
        {
            PushUndo();
            bands[index].GainDb = 0;
            if (index < Aria.Core.Model.AudioEq.DefaultFrequencies.Length)
            {
                bands[index].FrequencyHz = Aria.Core.Model.AudioEq.DefaultFrequencies[index];
            }
            e.Handled = true;
            return;
        }
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            PushUndo();
            _dragging = index;
            e.Pointer.Capture(this);
            ApplyDrag(point, index);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging < 0)
        {
            return;
        }
        ApplyDrag(e.GetPosition(this), _dragging);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragging >= 0)
        {
            _dragging = -1;
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = -1;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var bands = Bands;
        if (bands is null || bands.Count == 0)
        {
            return;
        }
        if ((e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta)) && e.Key == Key.Z)
        {
            Undo();
            e.Handled = true;
            return;
        }
        if (e.Key is Key.Left or Key.Right)
        {
            var next = _selected < 0 ? 0 : Math.Clamp(_selected + (e.Key == Key.Left ? -1 : 1), 0, bands.Count - 1);
            Select(next);
            e.Handled = true;
        }
        else if (e.Key is Key.Up or Key.Down)
        {
            if (_selected < 0)
            {
                Select(0);
            }
            if (_selected >= 0)
            {
                PushUndo();
                var step = e.Key == Key.Up ? 1.2 : -1.2;
                bands[_selected].GainDb = Math.Clamp(Math.Round(bands[_selected].GainDb + step), MinGain, MaxGain);
                e.Handled = true;
            }
        }
        else if ((e.Key is Key.D0 or Key.Delete or Key.Back) && _selected >= 0)
        {
            PushUndo();
            bands[_selected].GainDb = 0;
            e.Handled = true;
        }
    }

    private void ApplyDrag(Point point, int index)
    {
        var bands = Bands;
        if (bands is null || index < 0 || index >= bands.Count)
        {
            return;
        }
        var gain = Math.Round(GainForY(point.Y) * 3) / 3;
        bands[index].GainDb = Math.Clamp(gain, MinGain, MaxGain);
        var lower = index > 0 ? bands[index - 1].FrequencyHz * 1.02f : (float)MinFreq;
        var upper = index < bands.Count - 1 ? bands[index + 1].FrequencyHz / 1.02f : (float)MaxFreq;
        var center = bands[index].FrequencyHz;
        if (lower <= upper)
        {
            var frequency = (float)Math.Clamp(FreqForX(point.X), lower, upper);
            if (frequency < 1000f)
            {
                frequency = (float)Math.Round(frequency);
            }
            else
            {
                frequency = (float)Math.Round(frequency / 10f) * 10f;
            }
            bands[index].FrequencyHz = Math.Clamp(frequency, 20f, 20000f);
        }
        if (Math.Abs(bands[index].FrequencyHz - center) > 0.001f)
        {
            InvalidateVisual();
        }
    }

    private void Select(int index)
    {
        _selected = index;
        SelectionChanged?.Invoke(this, new EqSelectionChangedEventArgs(index));
        InvalidateVisual();
    }
}

public sealed class EqSelectionChangedEventArgs(int index) : EventArgs
{
    public int Index { get; } = index;
}
