using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using WpfPath = System.Windows.Shapes.Path;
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
    private readonly Action<IntPtr>? _onToggleScratchpad;
    private readonly Func<IntPtr, int, SingleWorkspacePreviewData?>? _onGetWorkspacePreview;

    private readonly DispatcherTimer _hoverPollTimer;
    private readonly DispatcherTimer _hideDelayTimer;
    private readonly DispatcherTimer _previewShowTimer;
    private readonly DispatcherTimer _previewHideTimer;

    private readonly List<Border> _pillBorders = [];
    private readonly List<TextBlock> _pillLabels = [];
    private Border? _scratchpadBtn;
    private WpfPath? _scratchpadIcon;
    private TextBlock? _scratchpadCountText;
    private bool _scratchpadEnabled;
    private bool _scratchpadOpen;
    private int _scratchpadCount;
    private bool _scratchpadHovered;

    private WorkspaceHoverPreviewWindow? _hoverPreview;
    private int? _pendingPreviewWs;
    private Border? _pendingPreviewPill;
    private IntPtr _hwnd;
    private int _hoveredWorkspace = -1;

    private MonitorState _monitor;
    private int _activeWorkspace;
    private int _totalWorkspaces;
    private BarPosition _position;
    private bool _autoHide;
    private bool _showHoverPreview;
    private bool _isRevealed;
    private ThemePalette _theme;
    private WindowBackdrop _backdrop;
    private int _windowOpacity;

    public WorkspaceBarWindow(
        MonitorState monitor,
        int activeWorkspace,
        int totalWorkspaces,
        BarPosition position,
        bool autoHide,
        bool showHoverPreview,
        ThemePalette theme,
        WindowBackdrop backdrop,
        int windowOpacity,
        Action<IntPtr, int> onSelectWorkspace,
        Action<IntPtr> onOpenOverview,
        Action onOpenSettings,
        Func<IntPtr, int, SingleWorkspacePreviewData?>? onGetWorkspacePreview = null,
        Action<IntPtr>? onToggleScratchpad = null,
        bool scratchpadEnabled = false,
        bool scratchpadOpen = false,
        int scratchpadCount = 0)
    {
        _monitor = monitor;
        _activeWorkspace = activeWorkspace;
        _totalWorkspaces = totalWorkspaces;
        _position = position;
        _autoHide = autoHide;
        _showHoverPreview = showHoverPreview;
        _theme = theme;
        _backdrop = backdrop;
        _windowOpacity = windowOpacity;
        _onSelectWorkspace = onSelectWorkspace;
        _onOpenOverview = onOpenOverview;
        _onOpenSettings = onOpenSettings;
        _onGetWorkspacePreview = onGetWorkspacePreview;
        _onToggleScratchpad = onToggleScratchpad;
        _scratchpadEnabled = scratchpadEnabled;
        _scratchpadOpen = scratchpadOpen;
        _scratchpadCount = scratchpadCount;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = new FontFamily("Segoe UI Variable, Segoe UI");

        _pillsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        _slideTransform = new TranslateTransform(0, 0);

        _outerBorder = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(UiTokens.RadiusFloat),
            Padding = new Thickness(8, 5, 8, 5),
            Margin = new Thickness(10),
            RenderTransform = _slideTransform,
            Effect = new DropShadowEffect
            {
                BlurRadius = 18,
                ShadowDepth = 4,
                Opacity = 0.42,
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

        _previewShowTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        _previewShowTimer.Tick += (_, _) =>
        {
            _previewShowTimer.Stop();
            ShowPendingPreview();
        };

        _previewHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        _previewHideTimer.Tick += (_, _) =>
        {
            _previewHideTimer.Stop();
            _pendingPreviewWs = null;
            _pendingPreviewPill = null;
            _hoverPreview?.HideAnimated(_position);
        };

        Surfaces.Changed += OnSurfacesChanged;

        SourceInitialized += (_, _) => SetNoActivateStyle();
        RebuildPills();
        ApplyAutoHideMode();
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

    /// <summary>
    /// Fast zero-allocation in-place active workspace update used during switches
    /// so the bar never tears down its visual tree or stalls transition animations.
    /// </summary>
    public void UpdateActiveWorkspace(int activeWorkspace)
    {
        if (_activeWorkspace == activeWorkspace && _pillBorders.Count == _totalWorkspaces)
            return;

        _activeWorkspace = activeWorkspace;
        if (_pillBorders.Count == _totalWorkspaces)
            UpdatePillStylesInPlace();
        else
            RebuildPills();
    }


    public void UpdateScratchpadBadge(bool enabledForMonitor, bool isOpen, int count)
    {
        bool visibilityChanged = _scratchpadEnabled != enabledForMonitor;
        bool countPresenceChanged = (_scratchpadCount > 0) != (count > 0);
        _scratchpadEnabled = enabledForMonitor;
        _scratchpadOpen = isOpen;
        _scratchpadCount = Math.Max(0, count);

        if (_scratchpadBtn is null)
        {
            RebuildPills();
            Reposition();
            return;
        }

        UpdateScratchpadButtonVisuals();
        if (visibilityChanged || countPresenceChanged)
            Reposition();
    }

    private void UpdateScratchpadButtonVisuals()
    {
        if (_scratchpadBtn is null || _scratchpadIcon is null || _scratchpadCountText is null)
            return;

        if (!_scratchpadEnabled || _onToggleScratchpad is null)
        {
            _scratchpadBtn.Visibility = Visibility.Collapsed;
            return;
        }

        _scratchpadBtn.Visibility = Visibility.Visible;
        _scratchpadBtn.Background = _scratchpadOpen
            ? ThemePalette.Brush(_theme.Accent)
            : (_scratchpadHovered
                ? ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 75))
                : ThemePalette.Brush(_theme.PillInactive));

        var fgBrush = _scratchpadOpen
            ? ThemePalette.Brush(_theme.AccentText)
            : (_scratchpadCount > 0 ? ThemePalette.Brush(_theme.TextPrimary) : ThemePalette.Brush(_theme.TextSecondary));

        _scratchpadIcon.Stroke = fgBrush;
        _scratchpadCountText.Foreground = fgBrush;

        if (_scratchpadCount > 0)
        {
            _scratchpadCountText.Text = _scratchpadCount.ToString();
            _scratchpadCountText.Visibility = Visibility.Visible;
            _scratchpadBtn.Padding = new Thickness(6.5, 0, 6.5, 0);
            _scratchpadBtn.MinWidth = 34;
        }
        else
        {
            _scratchpadCountText.Text = string.Empty;
            _scratchpadCountText.Visibility = Visibility.Collapsed;
            _scratchpadBtn.Padding = new Thickness(0);
            _scratchpadBtn.MinWidth = 26;
        }

        _scratchpadBtn.ToolTip = _scratchpadOpen
            ? $"Scratchpad: Open ({_scratchpadCount} {(_scratchpadCount == 1 ? "app" : "apps")}) · Click to hide"
            : (_scratchpadCount > 0
                ? $"Scratchpad: {_scratchpadCount} {(_scratchpadCount == 1 ? "app" : "apps")} · Click to open"
                : "Scratchpad: Empty · Use Send/Remove hotkey to stash apps");
    }

    public void UpdateState(
        MonitorState monitor,
        int activeWorkspace,
        int totalWorkspaces,
        BarPosition position,
        bool autoHide,
        bool showHoverPreview,
        ThemePalette theme,
        WindowBackdrop backdrop,
        int windowOpacity)
    {
        bool countChanged = _totalWorkspaces != totalWorkspaces;
        bool posChanged = _position != position || !_monitor.WorkArea.Equals(monitor.WorkArea);
        bool themeChanged = _theme != theme;
        bool autoHideChanged = _autoHide != autoHide;

        _monitor = monitor;
        _activeWorkspace = activeWorkspace;
        _totalWorkspaces = totalWorkspaces;
        _position = position;
        _autoHide = autoHide;
        _showHoverPreview = showHoverPreview;
        _theme = theme;
        _backdrop = backdrop;
        _windowOpacity = windowOpacity;

        if (!_showHoverPreview)
            HideHoverPreviewImmediately();

        if (countChanged || themeChanged || _pillBorders.Count != _totalWorkspaces)
            RebuildPills();
        else
            UpdatePillStylesInPlace();

        if (posChanged || countChanged)
            Reposition();

        if (autoHideChanged)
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
            ? monTop + 4
            : monBottom - barHeight - 4;

        RefreshGlass();
    }

    private void RefreshGlass()
    {
        _outerBorder.Background = Surfaces.PanelBrush(_theme);
    }

    private void OnSurfacesChanged() => RefreshGlass();

    private void ScheduleHoverPreview(int workspace, Border pill)
    {
        if (!_showHoverPreview || _onGetWorkspacePreview is null || !IsVisible)
            return;

        _previewHideTimer.Stop();
        _pendingPreviewWs = workspace;
        _pendingPreviewPill = pill;

        if (_hoverPreview is { IsVisible: true, Opacity: > 0.2 })
        {
            _previewShowTimer.Stop();
            ShowPendingPreview();
        }
        else
        {
            _previewShowTimer.Stop();
            _previewShowTimer.Start();
        }
    }

    private void ScheduleHideHoverPreview()
    {
        _previewShowTimer.Stop();
        _previewHideTimer.Stop();
        _previewHideTimer.Start();
    }

    private void HideHoverPreviewImmediately()
    {
        _previewShowTimer.Stop();
        _previewHideTimer.Stop();
        _pendingPreviewWs = null;
        _pendingPreviewPill = null;
        _hoverPreview?.Hide();
    }

    private void ShowPendingPreview()
    {
        if (!_showHoverPreview || _onGetWorkspacePreview is null || !IsVisible)
            return;

        if (_pendingPreviewWs is not int ws || _pendingPreviewPill is null || !_pendingPreviewPill.IsLoaded)
            return;

        var data = _onGetWorkspacePreview(_monitor.Handle, ws);
        if (data is null)
            return;

        try
        {
            var pillCenterPx = _pendingPreviewPill.PointToScreen(new Point(_pendingPreviewPill.ActualWidth / 2.0, _pendingPreviewPill.ActualHeight / 2.0));
            var barEdgePx = _position == BarPosition.Top
                ? _outerBorder.PointToScreen(new Point(0, _outerBorder.ActualHeight))
                : _outerBorder.PointToScreen(new Point(0, 0));

            _hoverPreview ??= new WorkspaceHoverPreviewWindow();
            _hoverPreview.ShowPreview(data, _theme, _backdrop, _windowOpacity, pillCenterPx, barEdgePx.Y, _position);
        }
        catch { }
    }

    private void ApplyAutoHideMode()
    {
        if (_autoHide)
        {
            if (!_hoverPollTimer.IsEnabled)
                _hoverPollTimer.Start();

            if (!_isRevealed && IsVisible)
            {
                HideHoverPreviewImmediately();
                Hide();
            }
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
        int estW = (int)Math.Round(Math.Max(140, ActualWidth > 0 ? ActualWidth : 190) * scale);
        int estH = (int)Math.Round(Math.Max(46, ActualHeight > 0 ? ActualHeight : 50) * scale);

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
        HideHoverPreviewImmediately();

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
        _previewShowTimer.Stop();
        _previewHideTimer.Stop();
        _hoverPreview?.Close();
        _hoverPreview = null;
        Surfaces.Changed -= OnSurfacesChanged;
        base.OnClosed(e);
    }

    private void UpdatePillStylesInPlace()
    {
        var accentBrush = ThemePalette.Brush(_theme.Accent);
        var hoverBrush = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 75));
        var inactiveBrush = ThemePalette.Brush(_theme.PillInactive);
        var accentText = ThemePalette.Brush(_theme.AccentText);
        var primaryText = ThemePalette.Brush(_theme.TextPrimary);

        for (int i = 0; i < _pillBorders.Count; i++)
        {
            int ws = i + 1;
            bool isActive = ws == _activeWorkspace;
            bool isHovered = ws == _hoveredWorkspace;

            var pill = _pillBorders[i];
            var label = _pillLabels[i];

            pill.Width = isActive ? 32 : 24;
            pill.Background = isActive ? accentBrush : (isHovered ? hoverBrush : inactiveBrush);

            label.Foreground = isActive ? accentText : primaryText;
            label.FontWeight = isActive ? FontWeights.Bold : FontWeights.Medium;
        }
    }

    private void RebuildPills()
    {
        _outerBorder.Background = Surfaces.PanelBrush(_theme);
        _outerBorder.BorderBrush = Surfaces.EdgeBrush(_theme);

        _pillsPanel.Children.Clear();
        _pillBorders.Clear();
        _pillLabels.Clear();

        for (int i = 1; i <= _totalWorkspaces; i++)
        {
            int ws = i;
            var label = new TextBlock
            {
                Text = ws.ToString(),
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var pill = new Border
            {
                Height = 24,
                Margin = new Thickness(2.5, 0, 2.5, 0),
                CornerRadius = new CornerRadius(UiTokens.RadiusControl),
                Cursor = Cursors.Hand,
                Child = label
            };

            pill.MouseEnter += (_, _) =>
            {
                _hoveredWorkspace = ws;
                if (ws != _activeWorkspace)
                    pill.Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 75));
                ScheduleHoverPreview(ws, pill);
            };
            pill.MouseLeave += (_, _) =>
            {
                if (_hoveredWorkspace == ws)
                    _hoveredWorkspace = -1;
                if (ws != _activeWorkspace)
                    pill.Background = ThemePalette.Brush(_theme.PillInactive);
                ScheduleHideHoverPreview();
            };
            pill.MouseLeftButtonUp += (_, _) =>
            {
                HideHoverPreviewImmediately();
                _onSelectWorkspace(_monitor.Handle, ws);
            };

            _pillBorders.Add(pill);
            _pillLabels.Add(label);
            _pillsPanel.Children.Add(pill);
        }

        UpdatePillStylesInPlace();

        _pillsPanel.Children.Add(new Border
        {
            Width = 1,
            Height = 14,
            Margin = new Thickness(6, 0, 6, 0),
            Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.SurfaceBorder, 110))
        });

        var overviewBtn = new Border
        {
            Width = 26,
            Height = 24,
            CornerRadius = new CornerRadius(UiTokens.RadiusControl),
            Cursor = Cursors.Hand,
            ToolTip = "Workspace Overview (Right-click bar for Settings)",
            Background = ThemePalette.Brush(_theme.PillInactive),
            Child = VectorIcons.Create(VectorIcons.GridOverview, ThemePalette.Brush(_theme.TextSecondary), size: 12, strokeThickness: 1.5)
        };
        overviewBtn.MouseEnter += (_, _) =>
        {
            overviewBtn.Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 75));
            ScheduleHideHoverPreview();
        };
        overviewBtn.MouseLeave += (_, _) => overviewBtn.Background = ThemePalette.Brush(_theme.PillInactive);
        overviewBtn.MouseLeftButtonUp += (_, _) =>
        {
            HideHoverPreviewImmediately();
            _onOpenOverview(_monitor.Handle);
        };
        _pillsPanel.Children.Add(overviewBtn);

        _scratchpadIcon = VectorIcons.Create(VectorIcons.Scratchpad, ThemePalette.Brush(_theme.TextSecondary), size: 12, strokeThickness: 1.5);
        _scratchpadCountText = new TextBlock
        {
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };

        var spRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _scratchpadIcon, _scratchpadCountText }
        };

        _scratchpadBtn = new Border
        {
            Height = 24,
            MinWidth = 26,
            Margin = new Thickness(4, 0, 0, 0),
            CornerRadius = new CornerRadius(UiTokens.RadiusControl),
            Cursor = Cursors.Hand,
            Child = spRow
        };
        _scratchpadBtn.MouseEnter += (_, _) =>
        {
            _scratchpadHovered = true;
            ScheduleHideHoverPreview();
            UpdateScratchpadButtonVisuals();
        };
        _scratchpadBtn.MouseLeave += (_, _) =>
        {
            _scratchpadHovered = false;
            UpdateScratchpadButtonVisuals();
        };
        _scratchpadBtn.MouseLeftButtonUp += (_, _) =>
        {
            HideHoverPreviewImmediately();
            _onToggleScratchpad?.Invoke(_monitor.Handle);
        };

        UpdateScratchpadButtonVisuals();
        _pillsPanel.Children.Add(_scratchpadBtn);
    }

    private void SetNoActivateStyle()
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == IntPtr.Zero) return;

        long exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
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
