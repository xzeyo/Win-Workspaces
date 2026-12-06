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
    private readonly ScaleTransform _scaleTransform;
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
        FontFamily = new FontFamily("Segoe UI Variable, Segoe UI");

        _pillsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        _modeLabel = new TextBlock
        {
            FontSize = 10,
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

        _scaleTransform = new ScaleTransform(1.0, 1.0);

        _outerBorder = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 9, 12, 9),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = _scaleTransform,
            Effect = new DropShadowEffect
            {
                BlurRadius = 22,
                ShadowDepth = 5,
                Opacity = 0.48,
                Color = Colors.Black
            },
            Child = container
        };

        Content = _outerBorder;

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(950) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            var dur = TimeSpan.FromMilliseconds(200);
            var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            var fade = new DoubleAnimation(Opacity, 0, dur) { EasingFunction = ease };
            var shrink = new DoubleAnimation(1.0, 0.94, dur) { EasingFunction = ease };
            fade.Completed += (_, _) => Hide();
            BeginAnimation(OpacityProperty, fade);
            _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
            _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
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
        _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, null);

        bool isVertical = orientation switch
        {
            OsdOrientation.Vertical => true,
            OsdOrientation.Horizontal => false,
            _ => position is OsdPosition.Left or OsdPosition.Right
        };

        _outerBorder.Background = ThemePalette.Brush(ThemePalette.WithAlpha(theme.SurfaceBg, 240));
        _outerBorder.BorderBrush = ThemePalette.Brush(ThemePalette.WithAlpha(theme.SurfaceBorder, 120));
        _outerBorder.CornerRadius = new CornerRadius(isVertical ? 12 : 14);
        _outerBorder.Padding = isVertical ? new Thickness(6, 8, 6, 8) : new Thickness(12, 9, 12, 9);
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
                Width = isVertical ? 28 : (isActive ? 36 : 28),
                Height = isVertical ? (isActive ? 34 : 26) : 28,
                Margin = isVertical ? new Thickness(0, 2.5, 0, 2.5) : new Thickness(3, 0, 3, 0),
                CornerRadius = new CornerRadius(8),
                Background = ThemePalette.Brush(isActive ? theme.Accent : theme.PillInactive),
                Effect = isActive
                    ? new DropShadowEffect { BlurRadius = 10, ShadowDepth = 0, Opacity = 0.45, Color = theme.Accent }
                    : null,
                Child = new TextBlock
                {
                    Text = i.ToString(),
                    Foreground = ThemePalette.Brush(isActive ? theme.AccentText : theme.TextPrimary),
                    FontSize = 13,
                    FontWeight = isActive ? FontWeights.Bold : FontWeights.Medium,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            _pillsPanel.Children.Add(pill);
        }

        _modeLabel.Foreground = ThemePalette.Brush(theme.TextSecondary);
        _modeLabel.FontSize = isVertical ? 9 : 10;
        _modeLabel.Margin = new Thickness(0, 5, 0, 0);
        _modeLabel.Text = isVertical
            ? (mode == WorkspaceMode.Global ? "GLB" : "IND")
            : (mode == WorkspaceMode.Global ? "GLOBAL WORKSPACE" : "INDEPENDENT");

        SizeToContent = SizeToContent.Manual;
        SizeToContent = SizeToContent.WidthAndHeight;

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
                Top = monTop + 44;
                break;
            case OsdPosition.Left:
                Left = monLeft + 10;
                Top = monTop + (monHeight - ActualHeight) / 2.0;
                break;
            case OsdPosition.Right:
                Left = monRight - ActualWidth - 10;
                Top = monTop + (monHeight - ActualHeight) / 2.0;
                break;
            case OsdPosition.Center:
                Left = monLeft + (monWidth - ActualWidth) / 2.0;
                Top = monTop + (monHeight - ActualHeight) / 2.0;
                break;
            default:
                Left = monLeft + (monWidth - ActualWidth) / 2.0;
                Top = monBottom - ActualHeight - 52;
                break;
        }

        var inDur = TimeSpan.FromMilliseconds(140);
        var inEase = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, inDur) { EasingFunction = inEase });
        _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.92, 1.0, inDur) { EasingFunction = inEase });
        _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.92, 1.0, inDur) { EasingFunction = inEase });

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
