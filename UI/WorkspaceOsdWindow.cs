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

    private readonly List<Border> _pillBorders = [];
    private readonly List<TextBlock> _pillLabels = [];

    private IntPtr _hwnd;
    private int _builtCount = -1;
    private bool _builtVertical;
    private int _animGeneration;
    private bool _isShowing;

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
            CornerRadius = new CornerRadius(UiTokens.RadiusFloat),
            Padding = new Thickness(12, 9, 12, 9),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = _scaleTransform,
            Effect = new DropShadowEffect
            {
                BlurRadius = 20,
                ShadowDepth = 4,
                Opacity = 0.44,
                Color = Colors.Black
            },
            Child = container
        };

        Content = _outerBorder;

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(950) };
        _hideTimer.Tick += (_, _) => StartHideAnimation();

        SourceInitialized += (_, _) => MakeClickThrough();
    }

    public void BringToTopNoActivate()
    {
        if (!IsVisible) return;
        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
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
        _animGeneration++;

        bool isVertical = orientation switch
        {
            OsdOrientation.Vertical => true,
            OsdOrientation.Horizontal => false,
            _ => position is OsdPosition.Left or OsdPosition.Right
        };

        bool structureChanged = _builtCount != totalWorkspaces || _builtVertical != isVertical;
        bool wasVisible = IsVisible && _isShowing;

        _outerBorder.Background = Surfaces.PanelBrush(theme);
        _outerBorder.BorderBrush = Surfaces.EdgeBrush(theme);
        _outerBorder.CornerRadius = new CornerRadius(isVertical ? 12 : UiTokens.RadiusFloat);
        _outerBorder.Padding = isVertical ? new Thickness(6, 8, 6, 8) : new Thickness(12, 9, 12, 9);
        _outerBorder.HorizontalAlignment = position switch
        {
            OsdPosition.Left => HorizontalAlignment.Left,
            OsdPosition.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center
        };

        if (structureChanged)
        {
            RebuildPillTree(totalWorkspaces, isVertical);
        }

        UpdatePillVisuals(activeWorkspace, isVertical, theme);

        _modeLabel.Foreground = ThemePalette.Brush(theme.TextSecondary);
        _modeLabel.FontSize = isVertical ? 9 : 10;
        _modeLabel.Margin = new Thickness(0, 5, 0, 0);
        _modeLabel.Text = isVertical
            ? (mode == WorkspaceMode.Global ? "GLB" : "IND")
            : (mode == WorkspaceMode.Global ? "GLOBAL WORKSPACE" : "INDEPENDENT");

        if (structureChanged)
        {
            SizeToContent = SizeToContent.Manual;
            SizeToContent = SizeToContent.WidthAndHeight;
        }

        if (!wasVisible)
        {
            // Enter cleanly from hidden: start invisible so Show() + positioning never flashes
            BeginAnimation(OpacityProperty, null);
            _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, null);

            Opacity = 0.0;
            _scaleTransform.ScaleX = 0.95;
            _scaleTransform.ScaleY = 0.95;

            if (!IsVisible)
                Show();
            UpdateLayout();
            PositionOnMonitor(monitor, position);

            _isShowing = true;

            var inDur = TimeSpan.FromMilliseconds(110);
            var inEase = new CubicEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, inDur) { EasingFunction = inEase });
            _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.95, 1.0, inDur) { EasingFunction = inEase });
            _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.95, 1.0, inDur) { EasingFunction = inEase });
        }
        else
        {
            // Already visible: NEVER drop opacity back to 0 or pop out/in!
            double currentOpacity = Opacity;
            double currentScale = _scaleTransform.ScaleX;

            BeginAnimation(OpacityProperty, null);
            _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, null);

            if (structureChanged)
                UpdateLayout();

            PositionOnMonitor(monitor, position);

            if (currentOpacity < 0.98)
            {
                var recoverDur = TimeSpan.FromMilliseconds(75);
                var recoverEase = new CubicEase { EasingMode = EasingMode.EaseOut };
                BeginAnimation(OpacityProperty, new DoubleAnimation(currentOpacity, 1.0, recoverDur) { EasingFunction = recoverEase });
                _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(currentScale, 1.0, recoverDur) { EasingFunction = recoverEase });
                _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(currentScale, 1.0, recoverDur) { EasingFunction = recoverEase });
            }
            else
            {
                Opacity = 1.0;
                _scaleTransform.ScaleX = 1.0;
                _scaleTransform.ScaleY = 1.0;
            }
        }

        _hideTimer.Start();
    }

    private void StartHideAnimation()
    {
        _hideTimer.Stop();
        int gen = _animGeneration;

        var dur = TimeSpan.FromMilliseconds(170);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(Opacity, 0.0, dur) { EasingFunction = ease };
        var shrink = new DoubleAnimation(_scaleTransform.ScaleX, 0.95, dur) { EasingFunction = ease };

        fade.Completed += (_, _) =>
        {
            if (gen != _animGeneration)
                return;

            _isShowing = false;
            Hide();
        };

        BeginAnimation(OpacityProperty, fade);
        _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
        _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
    }

    private void RebuildPillTree(int totalWorkspaces, bool isVertical)
    {
        _pillsPanel.Orientation = isVertical ? Orientation.Vertical : Orientation.Horizontal;
        _pillsPanel.Children.Clear();
        _pillBorders.Clear();
        _pillLabels.Clear();

        for (int i = 1; i <= totalWorkspaces; i++)
        {
            var label = new TextBlock
            {
                Text = i.ToString(),
                FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var pill = new Border
            {
                Margin = isVertical ? new Thickness(0, 2.5, 0, 2.5) : new Thickness(3, 0, 3, 0),
                CornerRadius = new CornerRadius(8),
                Child = label
            };

            _pillBorders.Add(pill);
            _pillLabels.Add(label);
            _pillsPanel.Children.Add(pill);
        }

        _builtCount = totalWorkspaces;
        _builtVertical = isVertical;
    }

    private void UpdatePillVisuals(int activeWorkspace, bool isVertical, ThemePalette theme)
    {
        var accentBrush = ThemePalette.Brush(theme.Accent);
        var inactiveBrush = ThemePalette.Brush(theme.PillInactive);
        var accentText = ThemePalette.Brush(theme.AccentText);
        var primaryText = ThemePalette.Brush(theme.TextPrimary);

        for (int i = 0; i < _pillBorders.Count; i++)
        {
            bool isActive = (i + 1) == activeWorkspace;
            var pill = _pillBorders[i];
            var label = _pillLabels[i];

            pill.Width = isVertical ? 28 : (isActive ? 36 : 28);
            pill.Height = isVertical ? (isActive ? 34 : 26) : 28;
            pill.Background = isActive ? accentBrush : inactiveBrush;

            label.Foreground = isActive ? accentText : primaryText;
            label.FontWeight = isActive ? FontWeights.Bold : FontWeights.Medium;
        }
    }

    private void PositionOnMonitor(MonitorState monitor, OsdPosition position)
    {
        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;

        double scale = monitor.DpiScale > 0 ? monitor.DpiScale : 1.0;

        if (_hwnd != IntPtr.Zero && NativeMethods.GetWindowRect(_hwnd, out var rect) && rect.Width > 0 && rect.Height > 0)
        {
            int w = rect.Width;
            int h = rect.Height;
            int x;
            int y;

            switch (position)
            {
                case OsdPosition.Top:
                    x = monitor.WorkArea.Left + (monitor.WorkArea.Width - w) / 2;
                    y = monitor.WorkArea.Top + (int)Math.Round(36 * scale);
                    break;
                case OsdPosition.Left:
                    x = monitor.WorkArea.Left + (int)Math.Round(6 * scale);
                    y = monitor.WorkArea.Top + (monitor.WorkArea.Height - h) / 2;
                    break;
                case OsdPosition.Right:
                    x = monitor.WorkArea.Right - w - (int)Math.Round(6 * scale);
                    y = monitor.WorkArea.Top + (monitor.WorkArea.Height - h) / 2;
                    break;
                case OsdPosition.Center:
                    x = monitor.WorkArea.Left + (monitor.WorkArea.Width - w) / 2;
                    y = monitor.WorkArea.Top + (monitor.WorkArea.Height - h) / 2;
                    break;
                default:
                    x = monitor.WorkArea.Left + (monitor.WorkArea.Width - w) / 2;
                    y = monitor.WorkArea.Bottom - h - (int)Math.Round(44 * scale);
                    break;
            }

            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                x, y, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            return;
        }

        // Fallback if HWND rect is not ready yet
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
                Top = monTop + 36;
                break;
            case OsdPosition.Left:
                Left = monLeft + 6;
                Top = monTop + (monHeight - ActualHeight) / 2.0;
                break;
            case OsdPosition.Right:
                Left = monRight - ActualWidth - 6;
                Top = monTop + (monHeight - ActualHeight) / 2.0;
                break;
            case OsdPosition.Center:
                Left = monLeft + (monWidth - ActualWidth) / 2.0;
                Top = monTop + (monHeight - ActualHeight) / 2.0;
                break;
            default:
                Left = monLeft + (monWidth - ActualWidth) / 2.0;
                Top = monBottom - ActualHeight - 44;
                break;
        }
    }

    private void MakeClickThrough()
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == IntPtr.Zero) return;

        long exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)exStyle);

        try
        {
            int disableTransitions = 1;
            NativeMethods.DwmSetWindowAttribute(_hwnd, NativeMethods.DWMWA_TRANSITIONS_FORCEDISABLED, ref disableTransitions, sizeof(int));

            if (Environment.OSVersion.Version.Build >= 19041)
                NativeMethods.SetWindowDisplayAffinity(_hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
        }
        catch { }
    }
}
