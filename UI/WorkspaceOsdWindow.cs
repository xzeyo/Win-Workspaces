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
    private readonly Border _outerBorder;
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
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0)
        };

        var container = new StackPanel { Orientation = Orientation.Vertical };
        container.Children.Add(_pillsPanel);
        container.Children.Add(_modeLabel);

        _outerBorder = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 10, 14, 10),
            Child = container
        };

        Content = _outerBorder;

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

    public void ShowIndicator(
        MonitorState monitor,
        int activeWorkspace,
        int totalWorkspaces,
        WorkspaceMode mode,
        OsdPosition position,
        OsdOrientation orientation,
        ThemePalette theme)
    {
        _hideTimer.Stop();
        BeginAnimation(OpacityProperty, null);

        bool isVertical = orientation switch
        {
            OsdOrientation.Vertical => true,
            OsdOrientation.Horizontal => false,
            _ => position is OsdPosition.Left or OsdPosition.Right
        };

        _outerBorder.Background = ThemePalette.Brush(theme.SurfaceBg);
        _outerBorder.BorderBrush = ThemePalette.Brush(theme.SurfaceBorder);
        _outerBorder.CornerRadius = isVertical ? new CornerRadius(10) : new CornerRadius(14);
        _outerBorder.Padding = isVertical ? new Thickness(5, 8, 5, 8) : new Thickness(14, 10, 14, 10);

        _pillsPanel.Orientation = isVertical ? Orientation.Vertical : Orientation.Horizontal;
        _pillsPanel.Children.Clear();

        for (int i = 1; i <= totalWorkspaces; i++)
        {
            bool isActive = i == activeWorkspace;
            var pill = new Border
            {
                Width = isVertical ? 22 : (isActive ? 36 : 28),
                Height = isVertical ? (isActive ? 26 : 20) : 28,
                Margin = isVertical ? new Thickness(0, 2.5, 0, 2.5) : new Thickness(4, 0, 4, 0),
                CornerRadius = isVertical ? new CornerRadius(6) : new CornerRadius(8),
                Background = ThemePalette.Brush(isActive ? theme.Accent : theme.PillInactive),
                Child = new TextBlock
                {
                    Text = i.ToString(),
                    Foreground = ThemePalette.Brush(isActive ? theme.AccentText : theme.TextPrimary),
                    FontSize = isVertical ? 11 : 13,
                    FontWeight = isActive ? FontWeights.Bold : FontWeights.Normal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            _pillsPanel.Children.Add(pill);
        }

        _modeLabel.Foreground = ThemePalette.Brush(theme.TextSecondary);
        _modeLabel.FontSize = isVertical ? 8.5 : 10.5;
        _modeLabel.Margin = isVertical ? new Thickness(0, 4, 0, 0) : new Thickness(0, 6, 0, 0);
        _modeLabel.Text = isVertical
            ? (mode == WorkspaceMode.Global ? "GLB" : "IND")
            : (mode == WorkspaceMode.Global ? "GLOBAL WORKSPACE" : "INDEPENDENT");

        Opacity = 1;
        Show();
        UpdateLayout();

        double scale = monitor.DpiScale > 0 ? monitor.DpiScale : 1.0;
        double monLeft = monitor.WorkArea.Left / scale;
        double monTop = monitor.WorkArea.Top / scale;
        double monWidth = monitor.WorkArea.Width / scale;
        double monHeight = monitor.WorkArea.Height / scale;
        double monRight = monitor.WorkArea.Right / scale;
        double monBottom = monitor.WorkArea.Bottom / scale;

        switch (position)
        {
            case OsdPosition.Top:
                Left = monLeft + (monWidth - ActualWidth) / 2.0;
                Top = monTop + 48;
                break;
            case OsdPosition.Left:
                Left = monLeft + 16;
                Top = monTop + (monHeight - ActualHeight) / 2.0;
                break;
            case OsdPosition.Right:
                Left = monRight - ActualWidth - 16;
                Top = monTop + (monHeight - ActualHeight) / 2.0;
                break;
            case OsdPosition.Center:
                Left = monLeft + (monWidth - ActualWidth) / 2.0;
                Top = monTop + (monHeight - ActualHeight) / 2.0;
                break;
            default: // Bottom
                Left = monLeft + (monWidth - ActualWidth) / 2.0;
                Top = monBottom - ActualHeight - 56;
                break;
        }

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
