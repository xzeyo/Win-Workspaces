using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Workspaces.Core;

namespace Workspaces.UI;

/// <summary>
/// Large, edge-anchored workspace peek drawer that slides smoothly out from the left or right side
/// of a monitor after hovering at the screen edge. Clicking an app inside the preview shifts to that
/// workspace AND focuses that exact window; clicking empty space or the header shifts normally.
/// Supports two distinct preview styles:
/// - StatePreview: live-captured screenshot of the adjacent workspace with interactive per-app hover
///   highlight & click-to-focus hit-testing plus clickable app chips along the bottom.
/// - Privacy: large near-actual-scale layout blueprint showing exact window geometry, app icons,
///   and app names only (never exposing sensitive window titles or screen contents), with click-to-focus.
/// </summary>
public sealed class WorkspaceEdgePeekWindow : Window
{
    private readonly Border _rootFrame;
    private readonly StackPanel _contentStack;
    private readonly TranslateTransform _slideTransform;
    private readonly Action<IntPtr, int, IntPtr> _onShiftToWorkspace;

    private IntPtr _hwnd;
    private HwndSource? _hwndSource;
    private HwndSourceHook? _hwndHook;
    private double _lastDpiScale = 1.0;
    private bool _isHovering;
    private bool _isShowing;
    private bool _isClosed;
    private int _animGen;
    private ThemePalette? _lastTheme;
    private TextBlock? _shiftChipText;
    private string _defaultShiftText = "Click to shift";

    public IntPtr MonitorHandle { get; private set; }
    public EdgePeekSide ActiveSide { get; private set; }
    public int TargetWorkspace { get; private set; }
    public bool IsClosed => _isClosed;
    public bool IsPeeking => !_isClosed && IsVisible && _isShowing;

    public WorkspaceEdgePeekWindow(Action<IntPtr, int, IntPtr> onShiftToWorkspace)
    {
        _onShiftToWorkspace = onShiftToWorkspace;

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
        WindowStartupLocation = WindowStartupLocation.Manual;
        Cursor = Cursors.Hand;
        FontFamily = new FontFamily("Segoe UI Variable, Segoe UI");

        _contentStack = new StackPanel { Orientation = Orientation.Vertical };
        _slideTransform = new TranslateTransform(0, 0);

        _rootFrame = new Border
        {
            CornerRadius = new CornerRadius(UiTokens.RadiusFloat),
            BorderThickness = new Thickness(1.25),
            Padding = new Thickness(0, 9, 0, 0),
            Margin = new Thickness(0),
            RenderTransform = _slideTransform,
            Child = _contentStack
        };

        _rootFrame.MouseEnter += (_, _) =>
        {
            _isHovering = true;
            UpdateHoverBorder();
        };
        _rootFrame.MouseLeave += (_, _) =>
        {
            _isHovering = false;
            SetHoveredAppLabel(null);
            UpdateHoverBorder();
        };
        _rootFrame.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            TriggerShift(IntPtr.Zero);
        };

        Content = new Grid { ClipToBounds = true, Children = { _rootFrame } };
        SourceInitialized += (_, _) => ApplyNativeStyles();
    }

    private void TriggerShift(IntPtr focusHwnd)
    {
        if (MonitorHandle == IntPtr.Zero || TargetWorkspace < 1)
            return;

        IntPtr mon = MonitorHandle;
        int ws = TargetWorkspace;
        HidePeek(immediate: true);
        _onShiftToWorkspace(mon, ws, focusHwnd);
    }

    private void SetHoveredAppLabel(string? appName)
    {
        if (_shiftChipText is null)
            return;

        _shiftChipText.Text = string.IsNullOrWhiteSpace(appName)
            ? _defaultShiftText
            : $"Focus {appName}";
    }

    public void ShowPeek(
        SingleWorkspacePreviewData data,
        EdgePeekSide side,
        BitmapSource? cachedSnapshot,
        EdgePeekConfig peekCfg,
        ThemePalette theme,
        WindowBackdrop backdrop,
        int windowOpacity,
        int? cursorScreenY,
        bool isPreviewDemo = false)
    {
        if (_isClosed)
            return;

        _animGen++;
        int gen = _animGen;
        bool wasVisible = IsVisible && _isShowing && MonitorHandle == data.Monitor.Handle && ActiveSide == side;

        MonitorHandle = data.Monitor.Handle;
        ActiveSide = side;
        TargetWorkspace = data.Workspace;
        _lastTheme = theme;
        _lastDpiScale = data.Monitor.DpiScale > 0 ? data.Monitor.DpiScale : 1.0;
        _defaultShiftText = isPreviewDemo ? "Preview · Click to shift" : "Click to shift";

        _rootFrame.BeginAnimation(OpacityProperty, null);
        _slideTransform.BeginAnimation(TranslateTransform.XProperty, null);

        // Smooth translucent surface matching the active theme without legacy ACCENT_ENABLE_ACRYLICBLURBEHIND DWM lag
        byte topAlpha = backdrop == WindowBackdrop.Solid
            ? (byte)255
            : (byte)Math.Clamp(Math.Max(Surfaces.PanelAlpha + 26, theme.IsLight ? 236 : 218), 190, 250);
        byte bottomAlpha = (byte)Math.Min(255, topAlpha + 18);
        var bgBrush = new LinearGradientBrush(
            ThemePalette.WithAlpha(theme.WindowBg, topAlpha),
            ThemePalette.WithAlpha(theme.WindowBg, bottomAlpha),
            new Point(0, 0),
            new Point(0, 1));
        bgBrush.Freeze();
        _rootFrame.Background = bgBrush;

        BuildPeekContent(data, side, cachedSnapshot, peekCfg, theme);
        UpdateHoverBorder();

        SizeToContent = SizeToContent.Manual;
        SizeToContent = SizeToContent.WidthAndHeight;

        double startX = side == EdgePeekSide.Left ? -28 : 28;
        if (!wasVisible)
        {
            _rootFrame.Opacity = 0.0;
            _slideTransform.X = startX;
            _rootFrame.CacheMode = new BitmapCache { RenderAtScale = _lastDpiScale };
        }
        else
        {
            _rootFrame.CacheMode = null;
            _rootFrame.Opacity = 1.0;
            _slideTransform.X = 0.0;
        }

        if (!IsVisible)
            Show();

        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;

        UpdateLayout();
        PositionAtMonitorEdge(data.Monitor, side, cursorScreenY);

        _isShowing = true;

        if (!wasVisible)
        {
            // Defer animation start by one Render frame so layout + GPU BitmapCache upload complete before frame 1
            Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
            {
                if (_isClosed || gen != _animGen || !_isShowing || !IsVisible)
                    return;

                var dur = TimeSpan.FromMilliseconds(150);
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

                var fadeIn = new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease };
                var slideIn = new DoubleAnimation(startX, 0.0, dur) { EasingFunction = ease };
                fadeIn.Completed += (_, _) =>
                {
                    if (gen == _animGen && _isShowing)
                        _rootFrame.CacheMode = null;
                };

                _rootFrame.BeginAnimation(OpacityProperty, fadeIn);
                _slideTransform.BeginAnimation(TranslateTransform.XProperty, slideIn);
            });
        }
    }

    public void HidePeek(bool immediate = false)
    {
        _animGen++;
        int gen = _animGen;
        _isShowing = false;
        _isHovering = false;

        if (_isClosed || !IsVisible)
            return;

        _rootFrame.BeginAnimation(OpacityProperty, null);
        _slideTransform.BeginAnimation(TranslateTransform.XProperty, null);

        if (immediate)
        {
            _rootFrame.CacheMode = null;
            Hide();
            return;
        }

        _rootFrame.CacheMode = new BitmapCache { RenderAtScale = _lastDpiScale };
        double endX = ActiveSide == EdgePeekSide.Left ? -22 : 22;
        var dur = TimeSpan.FromMilliseconds(120);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(_rootFrame.Opacity, 0.0, dur) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            if (!_isClosed && gen == _animGen && !_isShowing && IsVisible)
            {
                _rootFrame.CacheMode = null;
                Hide();
            }
        };
        _rootFrame.BeginAnimation(OpacityProperty, fade);
        _slideTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(_slideTransform.X, endX, dur) { EasingFunction = ease });
    }

    public bool ContainsScreenPoint(int x, int y, int padPx = 14)
    {
        if (!IsVisible || !_isShowing)
            return false;

        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;

        if (_hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(_hwnd, out var rect))
            return false;

        return x >= rect.Left - padPx
            && x <= rect.Right + padPx
            && y >= rect.Top - padPx
            && y <= rect.Bottom + padPx;
    }

    private void UpdateHoverBorder()
    {
        if (_lastTheme is null)
            return;

        _rootFrame.BorderBrush = _isHovering
            ? ThemePalette.Brush(ThemePalette.WithAlpha(_lastTheme.Accent, 215))
            : Surfaces.EdgeBrush(_lastTheme);
    }

    private void BuildPeekContent(
        SingleWorkspacePreviewData data,
        EdgePeekSide side,
        BitmapSource? cachedSnapshot,
        EdgePeekConfig peekCfg,
        ThemePalette theme)
    {
        _contentStack.Children.Clear();

        double scale = data.Monitor.DpiScale > 0 ? data.Monitor.DpiScale : 1.0;
        double workW = Math.Max(1, data.Monitor.WorkArea.Width / scale);
        double workH = Math.Max(1, data.Monitor.WorkArea.Height / scale);
        double aspect = workW / workH;

        // Flush against the docked monitor edge (flat edge on monitor side, rounded on inner side)
        double r = UiTokens.RadiusFloat;
        _rootFrame.CornerRadius = side == EdgePeekSide.Left
            ? new CornerRadius(0, r, r, 0)
            : new CornerRadius(r, 0, 0, r);
        _rootFrame.BorderThickness = side == EdgePeekSide.Left
            ? new Thickness(0, 1.25, 1.25, 1.25)
            : new Thickness(1.25, 1.25, 0, 1.25);

        double targetPct = Math.Clamp(peekCfg.PeekWidthPercent, 25, 60) / 100.0;
        double maxCanvasW = Math.Max(260, workW * targetPct);
        double maxCanvasH = Math.Max(220, workH * 0.76 - 56);

        double canvasW = maxCanvasW;
        double canvasH = canvasW / aspect;
        if (canvasH > maxCanvasH)
        {
            canvasH = maxCanvasH;
            canvasW = canvasH * aspect;
        }

        bool useStateScreenshot = peekCfg.PreviewMode == EdgePeekPreviewMode.StatePreview
            && cachedSnapshot is not null
            && data.Windows.Count > 0;
        bool isFallbackFromSnapshot = peekCfg.PreviewMode == EdgePeekPreviewMode.StatePreview
            && cachedSnapshot is null
            && data.Windows.Count > 0;

        var hairlineBrush = ThemePalette.Brush(ThemePalette.WithAlpha(theme.TextPrimary, theme.IsLight ? (byte)26 : (byte)24));

        // --- Header ---
        var header = new DockPanel { Margin = new Thickness(10, 0, 10, 8), Width = Math.Max(120, canvasW - 20) };

        var leftHeader = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        string arrowPrefix = side == EdgePeekSide.Left ? "← " : "";
        string arrowSuffix = side == EdgePeekSide.Right ? " →" : "";

        leftHeader.Children.Add(new Border
        {
            Width = 7,
            Height = 7,
            CornerRadius = new CornerRadius(3.5),
            Background = ThemePalette.Brush(theme.Accent),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0)
        });
        leftHeader.Children.Add(new TextBlock
        {
            Text = $"{arrowPrefix}Workspace {data.Workspace}{arrowSuffix}",
            Foreground = ThemePalette.Brush(theme.TextPrimary),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        leftHeader.Children.Add(new TextBlock
        {
            Text = data.Windows.Count == 0
                ? "  ·  Empty"
                : $"  ·  {data.Windows.Count} {(data.Windows.Count == 1 ? "app" : "apps")}",
            Foreground = ThemePalette.Brush(theme.TextSecondary),
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center
        });
        DockPanel.SetDock(leftHeader, Dock.Left);
        header.Children.Add(leftHeader);

        var rightHeader = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };

        string modeLabel = peekCfg.PreviewMode == EdgePeekPreviewMode.Privacy
            ? "Privacy"
            : (useStateScreenshot ? "State Preview" : "Layout");

        var modeBadge = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 2.5, 7, 2.5),
            Margin = new Thickness(0, 0, 6, 0),
            Background = ThemePalette.Brush(ThemePalette.WithAlpha(theme.TextPrimary, theme.IsLight ? (byte)16 : (byte)20)),
            Child = new TextBlock
            {
                Text = modeLabel,
                Foreground = ThemePalette.Brush(theme.TextSecondary),
                FontSize = 10.5,
                FontWeight = FontWeights.Medium
            }
        };

        _shiftChipText = new TextBlock
        {
            Text = _defaultShiftText,
            Foreground = ThemePalette.Brush(theme.Accent),
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            MaxWidth = 155,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var shiftChip = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 2.5, 8, 2.5),
            Background = ThemePalette.Brush(ThemePalette.WithAlpha(theme.Accent, 36)),
            Child = _shiftChipText
        };

        rightHeader.Children.Add(modeBadge);
        rightHeader.Children.Add(shiftChip);
        header.Children.Add(rightHeader);
        _contentStack.Children.Add(header);

        // --- Main Viewport ---
        UIElement viewportChild;
        if (data.Windows.Count == 0)
        {
            viewportChild = BuildEmptyViewport(canvasW, canvasH, data.Workspace, theme);
        }
        else if (useStateScreenshot && cachedSnapshot is not null)
        {
            viewportChild = BuildScreenshotViewport(canvasW, canvasH, cachedSnapshot, data, theme);
        }
        else
        {
            viewportChild = BuildPrivacyLayoutViewport(canvasW, canvasH, data, theme, isFallbackFromSnapshot);
        }

        double innerBottomRadius = Math.Max(0, r - 1.25);
        _contentStack.Children.Add(new Border
        {
            Width = canvasW,
            Height = canvasH,
            CornerRadius = side == EdgePeekSide.Left
                ? new CornerRadius(0, 0, innerBottomRadius, 0)
                : new CornerRadius(0, 0, 0, innerBottomRadius),
            BorderBrush = hairlineBrush,
            BorderThickness = new Thickness(0, 1, 0, 0),
            ClipToBounds = true,
            Child = viewportChild
        });
    }

    private UIElement BuildEmptyViewport(double canvasW, double canvasH, int workspace, ThemePalette theme)
    {
        var bg = ThemePalette.Brush(ThemePalette.WithAlpha(theme.CanvasBg, theme.IsLight ? (byte)220 : (byte)205));

        var stack = new StackPanel
        {
            Orientation = Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        stack.Children.Add(new TextBlock
        {
            Text = $"Workspace {workspace} is empty",
            Foreground = ThemePalette.Brush(theme.TextSecondary),
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        stack.Children.Add(new TextBlock
        {
            Text = "Click anywhere to switch here",
            Foreground = ThemePalette.Brush(theme.TextMuted),
            FontSize = 11.5,
            Margin = new Thickness(0, 4, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center
        });

        return new Grid
        {
            Width = canvasW,
            Height = canvasH,
            Background = bg,
            Children = { stack }
        };
    }

    private UIElement BuildScreenshotViewport(
        double canvasW,
        double canvasH,
        BitmapSource snapshot,
        SingleWorkspacePreviewData data,
        ThemePalette theme)
    {
        var grid = new Grid { Width = canvasW, Height = canvasH, ClipToBounds = true };

        var img = new Image
        {
            Source = snapshot,
            Stretch = Stretch.Fill,
            Width = canvasW,
            Height = canvasH
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.Linear);
        grid.Children.Add(img);

        // Interactive hover highlight overlay showing which window under the cursor will be focused on click
        var hitOverlayCanvas = new Canvas
        {
            Width = canvasW,
            Height = canvasH,
            Background = Brushes.Transparent,
            IsHitTestVisible = true,
            ClipToBounds = true
        };

        var hoverHighlight = new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(2),
            BorderBrush = ThemePalette.Brush(ThemePalette.WithAlpha(theme.Accent, 230)),
            Background = ThemePalette.Brush(ThemePalette.WithAlpha(theme.Accent, 32)),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        hitOverlayCanvas.Children.Add(hoverHighlight);

        double workLeft = data.Monitor.WorkArea.Left;
        double workTop = data.Monitor.WorkArea.Top;
        double workW = Math.Max(1, data.Monitor.WorkArea.Width);
        double workH = Math.Max(1, data.Monitor.WorkArea.Height);

        WindowSnapshot? HitTestWindowAt(Point canvasPt)
        {
            double relX = Math.Clamp(canvasPt.X / canvasW, 0.0, 1.0);
            double relY = Math.Clamp(canvasPt.Y / canvasH, 0.0, 1.0);
            int screenX = (int)Math.Round(workLeft + relX * workW);
            int screenY = (int)Math.Round(workTop + relY * workH);

            // data.Windows is sorted front-to-back in Z-order
            foreach (var win in data.Windows)
            {
                if (screenX >= win.Bounds.Left && screenX <= win.Bounds.Right &&
                    screenY >= win.Bounds.Top && screenY <= win.Bounds.Bottom)
                {
                    return win;
                }
            }
            return null;
        }

        hitOverlayCanvas.MouseMove += (_, e) =>
        {
            try
            {
                var pt = e.GetPosition(hitOverlayCanvas);
                var hit = HitTestWindowAt(pt);
                if (hit is not null && canvasW > 1 && canvasH > 1)
                {
                    double rawLeft = (hit.Bounds.Left - workLeft) / workW * canvasW;
                    double rawTop = (hit.Bounds.Top - workTop) / workH * canvasH;
                    double rawRight = (hit.Bounds.Right - workLeft) / workW * canvasW;
                    double rawBottom = (hit.Bounds.Bottom - workTop) / workH * canvasH;

                    double minBoxW = Math.Min(12.0, canvasW);
                    double minBoxH = Math.Min(12.0, canvasH);

                    double x = Math.Clamp(rawLeft, 0.0, Math.Max(0.0, canvasW - minBoxW));
                    double y = Math.Clamp(rawTop, 0.0, Math.Max(0.0, canvasH - minBoxH));
                    double maxW = Math.Max(minBoxW, canvasW - x);
                    double maxH = Math.Max(minBoxH, canvasH - y);

                    double clippedW = rawRight - Math.Max(0.0, rawLeft);
                    double clippedH = rawBottom - Math.Max(0.0, rawTop);

                    double w = Math.Clamp(clippedW, minBoxW, maxW);
                    double h = Math.Clamp(clippedH, minBoxH, maxH);

                    Canvas.SetLeft(hoverHighlight, x);
                    Canvas.SetTop(hoverHighlight, y);
                    hoverHighlight.Width = w;
                    hoverHighlight.Height = h;
                    hoverHighlight.Visibility = Visibility.Visible;
                    SetHoveredAppLabel(FormatFriendlyAppName(hit.ProcessName, hit.Title));
                }
                else
                {
                    hoverHighlight.Visibility = Visibility.Collapsed;
                    SetHoveredAppLabel(null);
                }
            }
            catch (Exception ex)
            {
                CrashLogger.Log("WorkspaceEdgePeekWindow.MouseMove", ex);
                hoverHighlight.Visibility = Visibility.Collapsed;
                SetHoveredAppLabel(null);
            }
        };

        hitOverlayCanvas.MouseLeave += (_, _) =>
        {
            hoverHighlight.Visibility = Visibility.Collapsed;
            SetHoveredAppLabel(null);
        };

        hitOverlayCanvas.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            var hit = HitTestWindowAt(e.GetPosition(hitOverlayCanvas));
            TriggerShift(hit?.Handle ?? IntPtr.Zero);
        };

        grid.Children.Add(hitOverlayCanvas);

        // Clickable floating app chips along the bottom — clicking a chip shifts AND focuses that specific app
        var chipRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };

        var chipNormalBg = ThemePalette.Brush(ThemePalette.WithAlpha(theme.WindowBg, theme.IsLight ? (byte)230 : (byte)218));
        var chipHoverBg = ThemePalette.Brush(ThemePalette.WithAlpha(theme.Accent, theme.IsLight ? (byte)45 : (byte)65));
        var chipNormalBorder = ThemePalette.Brush(ThemePalette.WithAlpha(theme.SurfaceBorder, 95));
        var chipHoverBorder = ThemePalette.Brush(ThemePalette.WithAlpha(theme.Accent, 215));

        int shown = 0;
        foreach (var win in data.Windows)
        {
            if (shown >= 5)
                break;

            var captured = win;
            string appName = FormatFriendlyAppName(captured.ProcessName, captured.Title);

            var inner = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (captured.Icon is not null)
            {
                inner.Children.Add(new Image
                {
                    Source = captured.Icon,
                    Width = 13,
                    Height = 13,
                    Margin = new Thickness(0, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            inner.Children.Add(new TextBlock
            {
                Text = appName,
                Foreground = ThemePalette.Brush(theme.TextPrimary),
                FontSize = 10.5,
                FontWeight = FontWeights.Medium,
                MaxWidth = 95,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });

            var chip = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 3, 8, 3),
                Margin = new Thickness(0, 0, 6, 0),
                Background = chipNormalBg,
                BorderBrush = chipNormalBorder,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = $"Switch to Workspace {data.Workspace} and focus {appName}",
                Child = inner
            };
            chip.MouseEnter += (_, _) =>
            {
                chip.Background = chipHoverBg;
                chip.BorderBrush = chipHoverBorder;
                hoverHighlight.Visibility = Visibility.Collapsed;
                SetHoveredAppLabel(appName);
            };
            chip.MouseLeave += (_, _) =>
            {
                chip.Background = chipNormalBg;
                chip.BorderBrush = chipNormalBorder;
                SetHoveredAppLabel(null);
            };
            chip.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                TriggerShift(captured.Handle);
            };

            chipRow.Children.Add(chip);
            shown++;
        }

        int extra = data.Windows.Count - shown;
        if (extra > 0)
        {
            chipRow.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 3, 7, 3),
                Background = chipNormalBg,
                BorderBrush = chipNormalBorder,
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = $"+{extra}",
                    Foreground = ThemePalette.Brush(theme.TextSecondary),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold
                }
            });
        }

        var footerBar = new Border
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 12, 8, 8),
            Background = new LinearGradientBrush(
                Color.FromArgb(0, 0, 0, 0),
                Color.FromArgb(theme.IsLight ? (byte)110 : (byte)165, 0, 0, 0),
                new Point(0, 0),
                new Point(0, 1)),
            Child = chipRow
        };
        grid.Children.Add(footerBar);

        return grid;
    }

    private UIElement BuildPrivacyLayoutViewport(
        double canvasW,
        double canvasH,
        SingleWorkspacePreviewData data,
        ThemePalette theme,
        bool isFallbackFromSnapshot)
    {
        var host = new Grid { Width = canvasW, Height = canvasH, ClipToBounds = true };

        var canvasBg = ThemePalette.Brush(ThemePalette.WithAlpha(theme.CanvasBg, theme.IsLight ? (byte)225 : (byte)210));

        var canvas = new Canvas
        {
            Width = canvasW,
            Height = canvasH,
            Background = canvasBg,
            ClipToBounds = true
        };

        double workLeft = data.Monitor.WorkArea.Left;
        double workTop = data.Monitor.WorkArea.Top;
        double workW = Math.Max(1, data.Monitor.WorkArea.Width);
        double workH = Math.Max(1, data.Monitor.WorkArea.Height);

        var hoverFill = ThemePalette.Brush(ThemePalette.WithAlpha(theme.Accent, theme.IsLight ? (byte)38 : (byte)48));
        var hoverBorder = ThemePalette.Brush(ThemePalette.WithAlpha(theme.Accent, 235));

        // Render back-to-front so topmost Z-order window sits on top and intercepts clicks first
        for (int i = data.Windows.Count - 1; i >= 0; i--)
        {
            var win = data.Windows[i];
            double relX = (win.Bounds.Left - workLeft) / workW;
            double relY = (win.Bounds.Top - workTop) / workH;
            double relW = win.Bounds.Width / workW;
            double relH = win.Bounds.Height / workH;

            double pad = 3;
            double x = Math.Clamp(relX * canvasW, pad, Math.Max(pad, canvasW - 44));
            double y = Math.Clamp(relY * canvasH, pad, Math.Max(pad, canvasH - 36));
            double w = Math.Clamp(relW * canvasW, 42, Math.Max(42, canvasW - x - pad));
            double h = Math.Clamp(relH * canvasH, 34, Math.Max(34, canvasH - y - pad));

            // Privacy mode shows ONLY the friendly app name + icon (never private tab/chat/document titles)
            string appName = FormatFriendlyAppName(win.ProcessName, fallback: "App");

            var cardGrid = new Grid();
            var centerStack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6)
            };

            if (win.Icon is not null)
            {
                double iconSize = Math.Clamp(Math.Min(w, h) * 0.28, 18, 38);
                centerStack.Children.Add(new Image
                {
                    Source = win.Icon,
                    Width = iconSize,
                    Height = iconSize,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
            }

            if (h >= 46 && w >= 64)
            {
                double fontSize = Math.Clamp(Math.Min(w, h) * 0.085, 11, 14.5);
                centerStack.Children.Add(new TextBlock
                {
                    Text = appName,
                    Foreground = ThemePalette.Brush(win.IsPinned ? theme.PinnedText : theme.TextPrimary),
                    FontSize = fontSize,
                    FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = Math.Max(40, w - 16),
                    Margin = new Thickness(0, 5, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
            }

            cardGrid.Children.Add(centerStack);

            if (win.IsPinned)
            {
                var pinBadge = new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(5, 1.5, 5, 1.5),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 5, 5, 0),
                    Background = ThemePalette.Brush(ThemePalette.WithAlpha(theme.PinnedBorder, 45)),
                    Child = new TextBlock
                    {
                        Text = "Pinned",
                        Foreground = ThemePalette.Brush(theme.PinnedText),
                        FontSize = 9,
                        FontWeight = FontWeights.SemiBold
                    }
                };
                cardGrid.Children.Add(pinBadge);
            }

            var normalFill = ThemePalette.Brush(win.IsPinned ? theme.PinnedBg : theme.WindowBoxBg);
            var normalBorder = ThemePalette.Brush(win.IsPinned
                ? ThemePalette.WithAlpha(theme.PinnedBorder, 200)
                : ThemePalette.WithAlpha(theme.WindowBoxBorder, 165));

            var winCard = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(8),
                Background = normalFill,
                BorderBrush = normalBorder,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = $"Switch to Workspace {data.Workspace} and focus {appName}",
                Child = cardGrid
            };

            IntPtr capturedHwnd = win.Handle;
            string capturedName = appName;

            winCard.MouseEnter += (_, _) =>
            {
                winCard.Background = hoverFill;
                winCard.BorderBrush = hoverBorder;
                winCard.BorderThickness = new Thickness(1.5);
                SetHoveredAppLabel(capturedName);
            };
            winCard.MouseLeave += (_, _) =>
            {
                winCard.Background = normalFill;
                winCard.BorderBrush = normalBorder;
                winCard.BorderThickness = new Thickness(1);
                SetHoveredAppLabel(null);
            };
            winCard.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                TriggerShift(capturedHwnd);
            };

            Canvas.SetLeft(winCard, x);
            Canvas.SetTop(winCard, y);
            canvas.Children.Add(winCard);
        }

        host.Children.Add(canvas);

        if (isFallbackFromSnapshot)
        {
            var note = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 8),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(9, 3.5, 9, 3.5),
                IsHitTestVisible = false,
                Background = ThemePalette.Brush(ThemePalette.WithAlpha(theme.WindowBg, 225)),
                BorderBrush = ThemePalette.Brush(ThemePalette.WithAlpha(theme.SurfaceBorder, 95)),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = "Visit workspace once to capture live snapshot",
                    Foreground = ThemePalette.Brush(theme.TextSecondary),
                    FontSize = 10.5
                }
            };
            host.Children.Add(note);
        }

        return host;
    }

    private static string FormatFriendlyAppName(string? processName, string? fallback = null)
    {
        string raw = (processName ?? string.Empty).Trim();
        if (raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            raw = raw[..^4].Trim();

        if (string.IsNullOrWhiteSpace(raw))
        {
            if (!string.IsNullOrWhiteSpace(fallback))
                return fallback;
            return "App";
        }

        return raw.ToLowerInvariant() switch
        {
            "explorer" => "File Explorer",
            "code" => "VS Code",
            "chrome" => "Chrome",
            "msedge" => "Microsoft Edge",
            "firefox" => "Firefox",
            "brave" => "Brave",
            "windowsterminal" => "Terminal",
            "wt" => "Terminal",
            "powershell" or "pwsh" => "PowerShell",
            "cmd" => "Command Prompt",
            "spotify" => "Spotify",
            "discord" => "Discord",
            "steam" or "steamwebhelper" => "Steam",
            "notepad" => "Notepad",
            "obsidian" => "Obsidian",
            "slack" => "Slack",
            "teams" or "ms-teams" => "Teams",
            "vlc" => "VLC",
            "obs64" => "OBS Studio",
            _ => raw.Length == 1
                ? raw.ToUpper(CultureInfo.InvariantCulture)
                : char.ToUpper(raw[0], CultureInfo.InvariantCulture) + raw[1..]
        };
    }

    private void PositionAtMonitorEdge(MonitorState monitor, EdgePeekSide side, int? cursorScreenY)
    {
        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;

        double scale = monitor.DpiScale > 0 ? monitor.DpiScale : 1.0;

        if (_hwnd != IntPtr.Zero && NativeMethods.GetWindowRect(_hwnd, out var rect) && rect.Width > 0 && rect.Height > 0)
        {
            int w = rect.Width;
            int h = rect.Height;
            int marginY = (int)Math.Round(10 * scale);

            int x = side == EdgePeekSide.Left
                ? monitor.WorkArea.Left
                : monitor.WorkArea.Right - w;

            // Use nullable cursorScreenY (NOT > 0) because portrait/offset monitors routinely have negative Y coordinates!
            int desiredY = cursorScreenY.HasValue
                ? cursorScreenY.Value - (h / 2)
                : monitor.WorkArea.Top + (monitor.WorkArea.Height - h) / 2;

            int minY = monitor.WorkArea.Top + marginY;
            int maxY = Math.Max(minY, monitor.WorkArea.Bottom - h - marginY);
            int y = Math.Clamp(desiredY, minY, maxY);

            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                x, y, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            return;
        }

        double monLeft = monitor.WorkArea.Left / scale;
        double monRight = monitor.WorkArea.Right / scale;
        double monTop = monitor.WorkArea.Top / scale;
        double monBottom = monitor.WorkArea.Bottom / scale;
        double monHeight = monitor.WorkArea.Height / scale;
        double winW = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
        double winH = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;

        double desiredTop = cursorScreenY.HasValue
            ? (cursorScreenY.Value / scale) - (winH / 2.0)
            : monTop + (monHeight - winH) / 2.0;

        Left = side == EdgePeekSide.Left ? monLeft : monRight - winW;
        Top = Math.Clamp(desiredTop, monTop + 10, Math.Max(monTop + 10, monBottom - winH - 10));
    }

    private void ApplyNativeStyles()
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == IntPtr.Zero) return;

        long exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)exStyle);

        if (HwndSource.FromHwnd(_hwnd) is { } src)
        {
            _hwndSource = src;
            _hwndHook = (IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                if (msg == NativeMethods.WM_MOUSEACTIVATE)
                {
                    handled = true;
                    return (IntPtr)NativeMethods.MA_NOACTIVATE;
                }
                return IntPtr.Zero;
            };
            src.AddHook(_hwndHook);
        }

        try
        {
            int disableTransitions = 1;
            NativeMethods.DwmSetWindowAttribute(_hwnd, NativeMethods.DWMWA_TRANSITIONS_FORCEDISABLED, ref disableTransitions, sizeof(int));

            int excludePeek = 1;
            NativeMethods.DwmSetWindowAttribute(_hwnd, NativeMethods.DWMWA_EXCLUDED_FROM_PEEK, ref excludePeek, sizeof(int));

            if (Environment.OSVersion.Version.Build >= 19041)
                NativeMethods.SetWindowDisplayAffinity(_hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
        }
        catch { }
    }

    protected override void OnClosed(EventArgs e)
    {
        _isClosed = true;
        _isShowing = false;
        _animGen++;
        _rootFrame.BeginAnimation(OpacityProperty, null);
        _slideTransform.BeginAnimation(TranslateTransform.XProperty, null);
        _rootFrame.CacheMode = null;

        if (_hwndSource is not null && _hwndHook is not null)
        {
            try { _hwndSource.RemoveHook(_hwndHook); } catch { }
            _hwndHook = null;
            _hwndSource = null;
        }
        base.OnClosed(e);
    }
}
