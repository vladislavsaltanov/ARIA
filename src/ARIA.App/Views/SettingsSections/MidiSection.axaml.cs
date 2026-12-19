namespace Aria.App.Views.SettingsSections;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

public partial class MidiSection : UserControl
{
    private static readonly (string Label, string Message, bool Panic)[] Bindings =
    [
        ("Громкость мастера", "CC 7 · канал 1 · абсолютный", false),
        ("Громкость прослушки", "CC 8 · канал 1 · абсолютный", false),
        ("Play / пауза", "Note 41 · канал 1 · триггер", false),
        ("Предыдущий трек", "Note 59 · канал 1 · триггер", false),
        ("Следующий трек", "Note 60 · канал 1 · триггер", false),
        ("PANIC", "Note 64 · канал 1 · триггер", true),
    ];

    public MidiSection()
    {
        InitializeComponent();
        foreach (var binding in Bindings)
        {
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"),
                Margin = new Thickness(0, 0, 0, 2),
                MinHeight = 32,
            };
            row.Children.Add(new TextBlock
            {
                Text = binding.Label,
                FontSize = 12.5,
                Foreground = binding.Panic ? this.FindBrush("BrushFaulted") : this.FindBrush("BrushFg"),
                VerticalAlignment = VerticalAlignment.Center,
            });
            var message = new TextBlock
            {
                Text = binding.Message,
                FontFamily = this.FindResource("MonoFont") as FontFamily ?? FontFamily.Default,
                FontSize = 11.5,
                Foreground = this.FindBrush("BrushDim"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0),
            };
            Grid.SetColumn(message, 1);
            row.Children.Add(message);
            var learn = new Button
            {
                Content = "Учить",
                Classes = { "btn", "sm" },
                Width = 68,
                Margin = new Thickness(0, 2, 0, 2),
            };
            Grid.SetColumn(learn, 2);
            row.Children.Add(learn);
            BindingsHost.Children.Add(new Border
            {
                BorderBrush = this.FindBrush("BrushLineSoft"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = row,
            });
        }
    }

    private IBrush FindBrush(string key) =>
        this.TryFindResource(key, out var value) && value is IBrush brush ? brush : Brushes.Gray;
}
