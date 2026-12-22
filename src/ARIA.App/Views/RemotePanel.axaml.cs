namespace Aria.App.Views;

using Avalonia.Controls;
using Avalonia.Threading;
using Aria.App.ViewModels;

public partial class RemotePanel : UserControl
{
    private readonly DispatcherTimer _timer;

    public RemotePanel()
    {
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => (DataContext as RemotePanelViewModel)?.RefreshConnections();
        AttachedToVisualTree += (_, _) => _timer.Start();
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }
}