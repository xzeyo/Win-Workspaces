using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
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
        MinWidth = 0;
        MinHeight = 0;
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

        var container = new StackPanel
        {
            Orientation = Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        container.Children.Add(_pillsPanel);
        container.Children.Add(_modeLabel);

        _outerBorder = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 8, 12, 8),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12),
            Effect = new DropShadowEffect
            {
                BlurRadius = 18,
                ShadowDepth = 4,
                Opacity = 0.42,
                Color = Colors.Black
            },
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
        _outerBorder.CornerRadius = new CornerRadius(12);
        _outerBorder.Padding = isVertical ? new Thickness(6, 8, 6, 8) : new Thickness(12, 8, 12, 8);
        _outerBorder.HorizontalAlignment = position switch
        {
            OsdPosition.Left => HorizontalAlignment.Left,
            OsdPosition.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center
        };

        _pillsPanel.Orientation = isVertical ? Orientation.Vertical : Orientation.Horizontal;
        _pillsPanel.Children.Clear();

        for (int i = 1; i <= totalWorkspaces; i++)
        {
            bool isActive = i == activeWorkspace;
            var pill = new Border
            {
                Width = isVertical ? 28 : (isActive ? 34 : 28),
                Height = isVertical ? (isActive ? 34 : 28) : 28,
                Margin = isVertical ? new Thickness(0, 3, 0, 3) : new Thickness(3, 0, 3, 0),
                CornerRadius = new CornerRadius(8),
                Background = ThemePalette.Brush(isActive ? theme.Accent : theme.PillInactive),
                Child = new TextBlock
                {
                    Text = i.ToString(),
                    Foreground = ThemePalette.Brush(isActive ? theme.AccentText : theme.TextPrimary),
                    FontSize = 13,
                    FontWeight = isActive ? FontWeights.Bold : FontWeights.Normal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            _pillsPanel.Children.Add(pill);
        }

        _modeLabel.Foreground = ThemePalette.Brush(theme.TextSecondary);
        _modeLabel.FontSize = isVertical ? 9.5 : 10.5;
        _modeLabel.Margin = new Thickness(0, 5, 0, 0);
        _modeLabel.Text = isVertical
            ? (mode == WorkspaceMode.Global ? "GLB" : "IND")
            : (mode == WorkspaceMode.Global ? "GLOBAL WORKSPACE" : "INDEPENDENT");

        SizeToContent = SizeToContent.Manual;
        SizeToContent = SizeToContent.WidthAndHeight;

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
