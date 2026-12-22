namespace Aria.App.Views;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.Immutable;

public sealed class FaderSlider : Slider
{
    private static readonly IBrush TrackBrush = new ImmutableSolidColorBrush(Color.Parse("#2A2B2C"));
    private static readonly IBrush FillBrush = new ImmutableSolidColorBrush(Color.Parse("#E7E8E8"));

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty || change.Property == MinimumProperty || change.Property == MaximumProperty)
        {
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 8 || height <= 0)
        {
            return;
        }
        var span = Maximum - Minimum;
        var fraction = span > 0 ? Math.Clamp((Value - Minimum) / span, 0, 1) : 0;
        var y = height / 2 - 1.5;
        var start = 4.0;
        var usable = width - 8.0;
        context.FillRectangle(TrackBrush, new Rect(start, y, usable, 3));
        var fill = usable * fraction;
        if (fill > 0)
        {
            context.FillRectangle(FillBrush, new Rect(start, y, fill, 3));
        }
    }
}
