using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Workspaces.Core;

namespace Workspaces.UI;

public sealed class WorkspaceBarWindow : Window
{
    private readonly Border _outerBorder;
    private readonly StackPanel _pillsPanel;
    private readonly TranslateTransform _slideTransform;
    private readonly Action<IntPtr, int> _onSelectWorkspace;
    private readonly Action<IntPtr> _onOpenOverview;
    private readonly Action _onOpenSettings;

    private readonly DispatcherTimer _hoverPollTimer;
    private readonly DispatcherTimer _hideDelayTimer;

    private MonitorState _monitor;
    private int _activeWorkspace;
    private int _totalWorkspaces;
    private BarPosition _position;
    private bool _autoHide;
    private bool _isRevealed;
    private ThemePalette _theme;

    public WorkspaceBarWindow(
        MonitorState monitor,
        int activeWorkspace,
        int totalWorkspaces,
        BarPosition position,
        bool autoHide,
        ThemePalette theme,
        Action<IntPtr, int> onSelectWorkspace,
        Action<IntPtr> onOpenOverview,
        Action onOpenSettings)
    {
        _monitor = monitor;
        _activeWorkspace = activeWorkspace;
        _totalWorkspaces = totalWorkspaces;
        _position = position;
        _autoHide = autoHide;
        _theme = theme;
        _onSelectWorkspace = onSelectWorkspace;
        _onOpenOverview = onOpenOverview;
        _onOpenSettings = onOpenSettings;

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
            VerticalAlignment = VerticalAlignment.Center
        };

        _slideTransform = new TranslateTransform(0, 0);

        _outerBorder = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(7, 5, 7, 5),
            Margin = new Thickness(8),
            RenderTransform = _slideTransform,
            Effect = new DropShadowEffect
            {
                BlurRadius = 14,
                ShadowDepth = 3,
                Opacity = 0.35,
                Color = Colors.Black
            },
            Child = _pillsPanel
        };

        _outerBorder.MouseRightButtonUp += (_, _) => _onOpenSettings();
        Content = _outerBorder;

        _hoverPollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _hoverPollTimer.Tick += (_, _) => CheckCursorHover();

        _hideDelayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        _hideDelayTimer.Tick += (_, _) =>
        {
            _hideDelayTimer.Stop();
            if (_autoHide && _isRevealed)
                AnimateHide();
        };

        SourceInitialized += (_, _) => SetNoActivateStyle();
        RebuildPills();
        ApplyAutoHideMode();
    }

    public void UpdateState(
        MonitorState monitor,
        int activeWorkspace,
        int totalWorkspaces,
        BarPosition position,
        bool autoHide,
        ThemePalette theme)
    {
        _monitor = monitor;
        _activeWorkspace = activeWorkspace;
        _totalWorkspaces = totalWorkspaces;
        _position = position;
        _autoHide = autoHide;
        _theme = theme;

        RebuildPills();
        Reposition();
        ApplyAutoHideMode();
    }

    public void Reposition()
    {
        UpdateLayout();
        double scale = _monitor.DpiScale > 0 ? _monitor.DpiScale : 1.0;
        double monLeft = _monitor.WorkArea.Left / scale;
        double monTop = _monitor.WorkArea.Top / scale;
        double monWidth = _monitor.WorkArea.Width / scale;
        double monBottom = _monitor.WorkArea.Bottom / scale;

        double barWidth = ActualWidth > 0 ? ActualWidth : _outerBorder.DesiredSize.Width;
        double barHeight = ActualHeight > 0 ? ActualHeight : _outerBorder.DesiredSize.Height;

        Left = monLeft + (monWidth - barWidth) / 2.0;
        Top = _position == BarPosition.Top
            ? monTop + 6
            : monBottom - barHeight - 6;
    }

    private void ApplyAutoHideMode()
    {
        if (_autoHide)
        {
            if (!_hoverPollTimer.IsEnabled)
                _hoverPollTimer.Start();

            if (!_isRevealed && IsVisible)
                Hide();
        }
        else
        {
            _hoverPollTimer.Stop();
            _hideDelayTimer.Stop();
            _isRevealed = true;
            BeginAnimation(OpacityProperty, null);
            _slideTransform.BeginAnimation(TranslateTransform.YProperty, null);
            Opacity = 1.0;
            _slideTransform.Y = 0;

            if (!IsVisible)
                Show();
            Reposition();
        }
    }

    private void CheckCursorHover()
    {
        if (!_autoHide)
            return;

        if (!NativeMethods.GetCursorPos(out var pt))
            return;

        double scale = _monitor.DpiScale > 0 ? _monitor.DpiScale : 1.0;
        int estW = (int)Math.Round(Math.Max(140, ActualWidth > 0 ? ActualWidth : 180) * scale);
        int estH = (int)Math.Round(Math.Max(44, ActualHeight > 0 ? ActualHeight : 48) * scale);

        int centerX = _monitor.WorkArea.Left + (_monitor.WorkArea.Width / 2);
        int padX = (int)Math.Round(48 * scale);
        int minX = centerX - (estW / 2) - padX;
        int maxX = centerX + (estW / 2) + padX;

        bool inHorizontalRange = pt.X >= minX && pt.X <= maxX;

        bool inZone;
        if (_position == BarPosition.Top)
        {
            int triggerDepth = _isRevealed
                ? estH + (int)Math.Round(18 * scale)
                : (int)Math.Round(14 * scale);
            inZone = inHorizontalRange && pt.Y >= _monitor.Bounds.Top && pt.Y <= _monitor.Bounds.Top + triggerDepth;
        }
        else
        {
            int triggerDepth = _isRevealed
                ? estH + (int)Math.Round(18 * scale)
                : (int)Math.Round(14 * scale);
            inZone = inHorizontalRange && pt.Y <= _monitor.WorkArea.Bottom && pt.Y >= _monitor.WorkArea.Bottom - triggerDepth;
        }

        if (inZone)
        {
            _hideDelayTimer.Stop();
            if (!_isRevealed)
                AnimateReveal();
        }
        else if (_isRevealed && !_hideDelayTimer.IsEnabled)
        {
            _hideDelayTimer.Start();
        }
    }

    private void AnimateReveal()
    {
        _isRevealed = true;
        BeginAnimation(OpacityProperty, null);
        _slideTransform.BeginAnimation(TranslateTransform.YProperty, null);

        double startY = _position == BarPosition.Top ? -14 : 14;
        _slideTransform.Y = startY;
        Opacity = 0;

        if (!IsVisible)
            Show();
        Reposition();

        var dur = TimeSpan.FromMilliseconds(150);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
        _slideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(startY, 0, dur) { EasingFunction = ease });
    }

    private void AnimateHide()
    {
        _isRevealed = false;
        double endY = _position == BarPosition.Top ? -14 : 14;
        var dur = TimeSpan.FromMilliseconds(160);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };

        var fade = new DoubleAnimation(Opacity, 0, dur) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            if (_autoHide && !_isRevealed)
                Hide();
        };

        BeginAnimation(OpacityProperty, fade);
        _slideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(_slideTransform.Y, endY, dur) { EasingFunction = ease });
    }

    protected override void OnClosed(EventArgs e)
    {
        _hoverPollTimer.Stop();
        _hideDelayTimer.Stop();
        base.OnClosed(e);
    }

    private void RebuildPills()
    {
        _outerBorder.Background = ThemePalette.Brush(_theme.SurfaceBg);
        _outerBorder.BorderBrush = ThemePalette.Brush(_theme.SurfaceBorder);

        _pillsPanel.Children.Clear();

        for (int i = 1; i <= _totalWorkspaces; i++)
        {
            int ws = i;
            bool isActive = ws == _activeWorkspace;

            var pill = new Border
            {
                Width = isActive ? 30 : 24,
                Height = 22,
                Margin = new Thickness(2.5, 0, 2.5, 0),
                CornerRadius = new CornerRadius(6),
                Cursor = Cursors.Hand,
                Background = ThemePalette.Brush(isActive ? _theme.Accent : _theme.PillInactive),
                Child = new TextBlock
                {
                    Text = ws.ToString(),
                    Foreground = ThemePalette.Brush(isActive ? _theme.AccentText : _theme.TextPrimary),
                    FontSize = 11.5,
                    FontWeight = isActive ? FontWeights.Bold : FontWeights.Normal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };

            pill.MouseEnter += (_, _) => { if (!isActive) pill.Opacity = 0.85; };
            pill.MouseLeave += (_, _) => { pill.Opacity = 1.0; };
            pill.MouseLeftButtonUp += (_, _) => _onSelectWorkspace(_monitor.Handle, ws);
            _pillsPanel.Children.Add(pill);
        }

        _pillsPanel.Children.Add(new Border
        {
            Width = 1,
            Height = 14,
            Margin = new Thickness(5, 0, 5, 0),
            Background = ThemePalette.Brush(_theme.SurfaceBorder)
        });

        var overviewBtn = new Border
        {
            Width = 24,
            Height = 22,
            CornerRadius = new CornerRadius(6),
            Cursor = Cursors.Hand,
            ToolTip = "Workspace Overview (Right-click bar for Settings)",
            Background = ThemePalette.Brush(_theme.PillInactive),
            Child = new TextBlock
            {
                Text = "⊞",
                Foreground = ThemePalette.Brush(_theme.TextSecondary),
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        overviewBtn.MouseLeftButtonUp += (_, _) => _onOpenOverview(_monitor.Handle);
        _pillsPanel.Children.Add(overviewBtn);
    }

    private void SetNoActivateStyle()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        long exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)exStyle);
    }
}
