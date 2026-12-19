namespace Aria.App.Views.SettingsSections;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

public sealed class SpectroPreview : Control
{
    private static readonly Color Low = Color.Parse("#0C0D0E");
    private static readonly Color Mid = Color.Parse("#5E2E5C");
    private static readonly Color Hot = Color.Parse("#C8643A");
    private static readonly Color Peak = Color.Parse("#FFBC52");
    private static readonly IBrush BackBrush = new ImmutableSolidColorBrush(Low);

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
        const int columns = 96;
        const int rows = 44;
        var cellW = width / columns;
        var cellH = height / rows;
        for (var c = 0; c < columns; c++)
        {
            var tx = c / (double)(columns - 1);
            for (var r = 0; r < rows; r++)
            {
                var fy = 1 - r / (double)(rows - 1);
                var noise = Hash(c, r) * 0.22;
                var low = Math.Exp(-Math.Pow((fy - 0.16) / 0.09, 2)) * (0.45 + 0.25 * Math.Sin(tx * 9.0));
                var mid = Math.Exp(-Math.Pow((fy - 0.5 - 0.08 * Math.Sin(tx * 5.0)) / 0.14, 2)) * (0.30 + 0.18 * Math.Sin(tx * 13.0 + 1.2));
                var high = Math.Exp(-Math.Pow((fy - 0.86) / 0.06, 2)) * Math.Exp(-Math.Pow((tx - 0.72) / 0.13, 2)) * 0.9;
                var impulse = Math.Exp(-Math.Pow((tx - 0.31) / 0.015, 2)) * Math.Exp(-Math.Pow((fy - 0.3) / 0.18, 2)) * 0.55;
                var value = Math.Clamp(noise + low + mid + high + impulse, 0, 1);
                if (value < 0.08)
                {
                    continue;
                }
                var color = value < 0.42
                    ? Lerp(Low, Mid, value / 0.42)
                    : value < 0.74
                        ? Lerp(Mid, Hot, (value - 0.42) / 0.32)
                        : Lerp(Hot, Peak, (value - 0.74) / 0.26);
                var brush = new ImmutableSolidColorBrush(color);
                context.FillRectangle(brush, new Rect(c * cellW, r * cellH, cellW + 0.6, cellH + 0.6));
            }
        }
        var gridPen = new Pen(new ImmutableSolidColorBrush(Color.Parse("#26FFFFFF")), 1);
        for (var i = 1; i < 5; i++)
        {
            var y = Math.Round(height * i / 5.0) + 0.5;
            context.DrawLine(gridPen, new Point(0, y), new Point(width, y));
        }
    }

    private static double Hash(int x, int y)
    {
        unchecked
        {
            var n = x * 374761393 + y * 668265263;
            n = (n ^ (n >> 13)) * 1274126177;
            return ((n ^ (n >> 16)) & 0x7fffffff) / (double)0x7fffffff;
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
