namespace Aria.App.Services;

using Avalonia;
using Avalonia.Controls;

internal static class WindowPlacement
{
    public const double DefaultFraction = 0.72;

    public static bool ApplyStartupPlacement(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var screen = window.Screens.Primary;
        if (screen is null)
        {
            return false;
        }
        var (width, height, position) = Compute(
            screen.WorkingArea,
            screen.Scaling,
            window.MinWidth,
            window.MinHeight,
            DefaultFraction);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Width = width;
        window.Height = height;
        window.Position = position;
        return true;
    }

    internal static (double Width, double Height, PixelPoint Position) Compute(
        PixelRect workingArea,
        double scaling,
        double minWidth,
        double minHeight,
        double fraction)
    {
        var scale = scaling > 0 ? scaling : 1.0;
        var share = Math.Clamp(fraction, 0.1, 1.0);
        var availableWidth = Math.Max(1.0, workingArea.Width / scale);
        var availableHeight = Math.Max(1.0, workingArea.Height / scale);
        var floorWidth = Math.Min(FiniteOrZero(minWidth), availableWidth);
        var floorHeight = Math.Min(FiniteOrZero(minHeight), availableHeight);
        var width = Math.Clamp(availableWidth * share, floorWidth, availableWidth);
        var height = Math.Clamp(availableHeight * share, floorHeight, availableHeight);
        var x = workingArea.X + (int)Math.Round((workingArea.Width - width * scale) / 2.0, MidpointRounding.AwayFromZero);
        var y = workingArea.Y + (int)Math.Round((workingArea.Height - height * scale) / 2.0, MidpointRounding.AwayFromZero);
        return (width, height, new PixelPoint(x, y));
    }

    private static double FiniteOrZero(double value) => double.IsFinite(value) && value > 0 ? value : 0.0;
}
