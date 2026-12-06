using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Workspaces.Core;

namespace Workspaces.UI;

public sealed class WorkspaceOsdWindow : Window
{
    private readonly StackPanel _pillsPanel;
    private readonly TextBlock _modeLabel;
    private readonly DispatcherTimer _hideTimer;

    public WorkspaceOsdWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;

        _pillsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        _modeLabel = new TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(170, 178, 192)),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0)
        };

        var container = new StackPanel { Orientation = Orientation.Vertical };
        container.Children.Add(_pillsPanel);
        container.Children.Add(_modeLabel);

        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(228, 22, 25, 32)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 10, 14, 10),
            Child = container
        };

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(950) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(220));
            fade.Completed += (_, _) => Hide();
            BeginAnimation(OpacityProperty, fade);
        };

        SourceInitialized += (_, _) => MakeClickThrough();
    }

    public void ShowIndicator(MonitorState monitor, int activeWorkspace, int totalWorkspaces, WorkspaceMode mode)
    {
        _hideTimer.Stop();
        BeginAnimation(OpacityProperty, null);

        _pillsPanel.Children.Clear();
        for (int i = 1; i <= totalWorkspaces; i++)
        {
            bool isActive = i == activeWorkspace;
            var pill = new Border
            {
                Width = isActive ? 36 : 28,
                Height = 28,
                Margin = new Thickness(4, 0, 4, 0),
                CornerRadius = new CornerRadius(8),
                Background = isActive
                    ? new SolidColorBrush(Color.FromRgb(79, 140, 255))
                    : new SolidColorBrush(Color.FromArgb(45, 255, 255, 255)),
                Child = new TextBlock
                {
                    Text = i.ToString(),
                    Foreground = Brushes.White,
                    FontSize = 13,
                    FontWeight = isActive ? FontWeights.Bold : FontWeights.Normal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            _pillsPanel.Children.Add(pill);
        }

        _modeLabel.Text = mode == WorkspaceMode.Global ? "GLOBAL WORKSPACE" : "INDEPENDENT";

        Opacity = 1;
        Show();
        UpdateLayout();

        double scale = monitor.DpiScale > 0 ? monitor.DpiScale : 1.0;
        double monLeft = monitor.WorkArea.Left / scale;
        double monWidth = monitor.WorkArea.Width / scale;
        double monBottom = monitor.WorkArea.Bottom / scale;

        Left = monLeft + (monWidth - ActualWidth) / 2.0;
        Top = monBottom - ActualHeight - 56;

        _hideTimer.Start();
    }

    private void MakeClickThrough()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        long exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)exStyle);
    }
}
