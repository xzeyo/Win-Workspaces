using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Workspaces.Core;

namespace Workspaces.UI;

/// <summary>
/// Simple, flat, modern floating workspace overview with real native DWM blur
/// and interactive drag-and-drop window moving between workspaces.
/// </summary>
public sealed class WorkspaceOverviewWindow : Window
{
    private sealed record WorkspaceCardTarget(
        int Workspace,
        Border Card,
        bool IsActive,
        Brush IdleBg,
        Brush IdleBorder,
        TextBlock CountText,
        string OriginalCountText);

    private const double DragThresholdPx = 6.0;

    private readonly Action<int> _onSelectWorkspace;
    private readonly Action<IntPtr, int>? _onSelectWindow;
    private readonly Func<int, WorkspaceOverviewData?>? _onSwapWithActive;
    private readonly Func<IntPtr, int, WorkspaceOverviewData?>? _onMoveWindowToWorkspace;
    private readonly Func<IntPtr, WorkspaceOverviewData?>? _onTogglePinWindow;

    private readonly ThemePalette _theme;
    private readonly WindowBackdrop _backdrop;
    private readonly int _windowOpacity;
    private readonly double _availW;
    private readonly double _availH;
    private readonly MonitorState _monitor;

    private readonly Border _rootFrame;
    private readonly Grid _overlayHost;
    private readonly ContentPresenter _layoutPresenter;
    private readonly Canvas _dragLayer;

    private readonly List<WorkspaceCardTarget> _workspaceCards = [];

    private int _workspaceCount;
    private bool _backdropActive;

    // Pointer-captured drag state
    private WindowSnapshot? _pressedWindow;
    private int _pressedSourceWs;
    private Border? _pressedTile;
    private Point _pressPoint;
    private bool _isDragging;
    private bool _isClosing;
    private Border? _dragGhost;
    private int? _dropTargetWs;

    public WorkspaceOverviewWindow(
        WorkspaceOverviewData data,
        ThemePalette theme,
        WindowBackdrop backdrop,
        int windowOpacity,
        Action<int> onSelectWorkspace,
        Func<int, WorkspaceOverviewData?>? onSwapWithActive = null,
        Func<IntPtr, int, WorkspaceOverviewData?>? onMoveWindowToWorkspace = null,
        Action<IntPtr, int>? onSelectWindow = null,
        Func<IntPtr, WorkspaceOverviewData?>? onTogglePinWindow = null)
    {
        _onSelectWorkspace = onSelectWorkspace;
        _onSwapWithActive = onSwapWithActive;
        _onMoveWindowToWorkspace = onMoveWindowToWorkspace;
        _onSelectWindow = onSelectWindow;
        _onTogglePinWindow = onTogglePinWindow;

        _theme = theme;
        _backdrop = backdrop;
        _windowOpacity = windowOpacity;
        _monitor = data.Monitor;
        _workspaceCount = data.WorkspaceCount;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = false;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = new FontFamily("Segoe UI Variable, Segoe UI");

        double scale = data.Monitor.DpiScale > 0 ? data.Monitor.DpiScale : 1.0;
        _availW = data.Monitor.WorkArea.Width / scale;
        _availH = data.Monitor.WorkArea.Height / scale;

        MaxWidth = _availW * 0.90;
        MaxHeight = _availH * 0.86;

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (_isDragging)
                {
                    CancelDrag();
                    e.Handled = true;
                    return;
                }
                SafeClose();
                return;
            }

            if (_isDragging)
                return;

            int num = e.Key switch
            {
                >= Key.D1 and <= Key.D9 => (e.Key - Key.D1) + 1,
                >= Key.NumPad1 and <= Key.NumPad9 => (e.Key - Key.NumPad1) + 1,
                _ => 0
            };

            if (num >= 1 && num <= _workspaceCount)
            {
                SafeClose();
                _onSelectWorkspace(num);
            }
        };

        Closing += (_, _) => _isClosing = true;

        Deactivated += (_, _) =>
        {
            CancelDrag();
            SafeClose();
        };

        _layoutPresenter = new ContentPresenter();
        _dragLayer = new Canvas
        {
            IsHitTestVisible = false,
            ClipToBounds = false
        };

        _overlayHost = new Grid();
        _overlayHost.Children.Add(_layoutPresenter);
        _overlayHost.Children.Add(_dragLayer);

        _overlayHost.MouseMove += OnOverlayMouseMove;
        _overlayHost.MouseLeftButtonUp += OnOverlayMouseLeftButtonUp;
        _overlayHost.LostMouseCapture += (_, _) => CancelDrag();

        _rootFrame = new Border
        {
            BorderThickness = new Thickness(1),
            BorderBrush = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.SurfaceBorder, 75)),
            Padding = new Thickness(18, 16, 18, 16),
            Background = Brushes.Transparent,
            Child = _overlayHost
        };

        Content = _rootFrame;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            _backdropActive = WindowBackdropHelper.Apply(hwnd, this, _theme, _backdrop, _windowOpacity);
            RebuildOverview(data);
        };

        Loaded += (_, _) =>
        {
            if (_layoutPresenter.Content is null)
                RebuildOverview(data);

            CenterOnMonitor();
            Activate();

            var st = new ScaleTransform(0.97, 0.97);
            _rootFrame.RenderTransformOrigin = new Point(0.5, 0.5);
            _rootFrame.RenderTransform = st;

            var dur = TimeSpan.FromMilliseconds(130);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            _rootFrame.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease });
            st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.97, 1.0, dur) { EasingFunction = ease });
            st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.97, 1.0, dur) { EasingFunction = ease });
        };
    }

    private void RebuildOverview(WorkspaceOverviewData data)
    {
        CancelDrag();
        _layoutPresenter.Content = BuildFlatLayout(data);
    }

    private void CenterOnMonitor()
    {
        UpdateLayout();
        double scale = _monitor.DpiScale > 0 ? _monitor.DpiScale : 1.0;
        double monLeft = _monitor.WorkArea.Left / scale;
        double monTop = _monitor.WorkArea.Top / scale;

        Left = monLeft + (_availW - ActualWidth) / 2.0;
        Top = monTop + (_availH - ActualHeight) / 2.0;
    }

    private void BeginWindowTilePress(WindowSnapshot win, int sourceWs, Border tile, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _pressedWindow = win;
        _pressedSourceWs = sourceWs;
        _pressedTile = tile;
        _pressPoint = e.GetPosition(_overlayHost);
        _isDragging = false;
        _dropTargetWs = null;
        _overlayHost.CaptureMouse();
    }

    private void OnOverlayMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressedWindow is null)
            return;

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            CancelDrag();
            return;
        }

        Point pos = e.GetPosition(_overlayHost);

        if (!_isDragging)
        {
            // Pinned windows appear on every workspace, so only non-pinned tiles drag between workspaces
            if (_pressedWindow.IsPinned || _onMoveWindowToWorkspace is null)
                return;

            double dx = pos.X - _pressPoint.X;
            double dy = pos.Y - _pressPoint.Y;
            if ((dx * dx) + (dy * dy) < DragThresholdPx * DragThresholdPx)
                return;

            StartDragVisuals(_pressedWindow, pos);
        }

        UpdateDragGhostPosition(pos);
        UpdateDropTargetHighlight(pos);
    }

    private void OnOverlayMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_pressedWindow is null)
            return;

        e.Handled = true;

        var win = _pressedWindow;
        int sourceWs = _pressedSourceWs;
        bool wasDragging = _isDragging;
        int? destWs = _dropTargetWs;

        ClearDragState();

        if (wasDragging)
        {
            if (destWs is int targetWs && targetWs != sourceWs && _onMoveWindowToWorkspace is not null)
            {
                var updated = _onMoveWindowToWorkspace(win.Handle, targetWs);
                if (updated is not null)
                {
                    RebuildOverview(updated);
                    CenterOnMonitor();
                }
            }
            return;
        }

        // Plain click on a window tile: switch to its workspace and focus that window
        SafeClose();
        if (_onSelectWindow is not null)
            _onSelectWindow(win.Handle, sourceWs);
        else
            _onSelectWorkspace(sourceWs);
    }

    private void StartDragVisuals(WindowSnapshot win, Point pos)
    {
        _isDragging = true;

        if (_pressedTile is not null)
            _pressedTile.Opacity = 0.28;

        var ghostRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        if (win.Icon is not null)
        {
            ghostRow.Children.Add(new Image
            {
                Source = win.Icon,
                Width = 16,
                Height = 16,
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        ghostRow.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(win.Title) ? "Window" : win.Title,
            Foreground = ThemePalette.Brush(_theme.TextPrimary),
            FontSize = 11,
            FontWeight = FontWeights.Medium,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 150,
            VerticalAlignment = VerticalAlignment.Center
        });

        _dragGhost = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(9, 6, 10, 6),
            Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.WindowBg, 238)),
            BorderBrush = ThemePalette.Brush(_theme.Accent),
            BorderThickness = new Thickness(1.5),
            Opacity = 0.94,
            IsHitTestVisible = false,
            Child = ghostRow
        };

        _dragLayer.Children.Add(_dragGhost);
        _dragGhost.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        UpdateDragGhostPosition(pos);
        Cursor = Cursors.Hand;
    }

    private void UpdateDragGhostPosition(Point pos)
    {
        if (_dragGhost is null)
            return;

        double w = _dragGhost.DesiredSize.Width > 0 ? _dragGhost.DesiredSize.Width : 120;
        double h = _dragGhost.DesiredSize.Height > 0 ? _dragGhost.DesiredSize.Height : 30;
        Canvas.SetLeft(_dragGhost, pos.X - (w * 0.5));
        Canvas.SetTop(_dragGhost, pos.Y - (h * 0.5));
    }

    private void UpdateDropTargetHighlight(Point hostPos)
    {
        int? hoveredWs = null;
        foreach (var target in _workspaceCards)
        {
            try
            {
                Point local = _overlayHost.TranslatePoint(hostPos, target.Card);
                if (local.X >= 0 && local.Y >= 0
                    && local.X <= target.Card.ActualWidth
                    && local.Y <= target.Card.ActualHeight)
                {
                    hoveredWs = target.Workspace;
                    break;
                }
            }
            catch { }
        }

        int? nextDropWs = (hoveredWs is int ws && ws != _pressedSourceWs) ? ws : null;
        if (nextDropWs == _dropTargetWs)
            return;

        _dropTargetWs = nextDropWs;
        ApplyDropHighlights();
    }

    private void ApplyDropHighlights()
    {
        var dropBg = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, _theme.IsLight ? (byte)42 : (byte)52));
        var accentBrush = ThemePalette.Brush(_theme.Accent);
        var mutedBrush = ThemePalette.Brush(_theme.TextMuted);

        foreach (var target in _workspaceCards)
        {
            bool isDropTarget = _dropTargetWs == target.Workspace;
            if (isDropTarget)
            {
                target.Card.Background = dropBg;
                target.Card.BorderBrush = accentBrush;
                target.Card.BorderThickness = new Thickness(2);
                target.CountText.Text = "Drop to move";
                target.CountText.Foreground = accentBrush;
                target.CountText.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                target.Card.Background = target.IdleBg;
                target.Card.BorderBrush = target.IdleBorder;
                target.Card.BorderThickness = new Thickness(target.IsActive ? 1.5 : 1);
                target.CountText.Text = target.OriginalCountText;
                target.CountText.Foreground = mutedBrush;
                target.CountText.FontWeight = FontWeights.Normal;
            }
        }
    }

    private void CancelDrag()
    {
        if (_pressedWindow is null && !_isDragging)
            return;

        ClearDragState();
    }

    private void ClearDragState()
    {
        if (_overlayHost.IsMouseCaptured)
            _overlayHost.ReleaseMouseCapture();

        if (_pressedTile is not null)
            _pressedTile.Opacity = 1.0;

        _dragLayer.Children.Clear();
        _dragGhost = null;
        _pressedWindow = null;
        _pressedTile = null;
        _isDragging = false;
        _dropTargetWs = null;
        Cursor = Cursors.Arrow;

        ApplyDropHighlights();
    }

    private UIElement BuildFlatLayout(WorkspaceOverviewData data)
    {
        _workspaceCount = data.WorkspaceCount;
        _workspaceCards.Clear();

        double monW = Math.Max(1, data.Monitor.Bounds.Width);
        double monH = Math.Max(1, data.Monitor.Bounds.Height);
        bool isPortrait = monH > monW;

        int cols = isPortrait
            ? (data.WorkspaceCount <= 2 ? 1 : 2)
            : Math.Min(data.WorkspaceCount, data.WorkspaceCount <= 4 ? 4 : 3);
        int rows = (int)Math.Ceiling(data.WorkspaceCount / (double)cols);

        double maxGridW = (_availW * 0.86) - 44;
        double maxGridH = (_availH * 0.80) - 86;

        double cardOverheadW = 30;
        double cardOverheadH = 54;

        double maxPreviewW = Math.Max(110, (maxGridW / cols) - cardOverheadW);
        double maxPreviewH = Math.Max(88, (maxGridH / rows) - cardOverheadH);

        double aspect = monW / monH;
        double previewW = Math.Min(maxPreviewW, isPortrait ? 195 : 246);
        double previewH = previewW / aspect;

        if (previewH > maxPreviewH)
        {
            previewH = maxPreviewH;
            previewW = previewH * aspect;
        }

        previewW = Math.Clamp(previewW, Math.Min(96, maxPreviewW), Math.Max(96, maxPreviewW));
        previewH = Math.Clamp(previewH, Math.Min(82, maxPreviewH), Math.Max(82, maxPreviewH));

        var hairlineBrush = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.TextPrimary, _theme.IsLight ? (byte)24 : (byte)22));
        var cardIdleBg = ThemePalette.Brush(_backdropActive
            ? ThemePalette.WithAlpha(_theme.CardBg, _theme.IsLight ? (byte)175 : (byte)125)
            : _theme.CardBg);
        var cardHoverBg = ThemePalette.Brush(_backdropActive
            ? ThemePalette.WithAlpha(ThemePalette.Blend(_theme.CardBg, _theme.TextPrimary, 0.06), _theme.IsLight ? (byte)205 : (byte)165)
            : ThemePalette.Blend(_theme.CardBg, _theme.TextPrimary, 0.05));
        var cardActiveBg = ThemePalette.Brush(_backdropActive
            ? ThemePalette.WithAlpha(_theme.Accent, _theme.IsLight ? (byte)28 : (byte)32)
            : ThemePalette.Blend(_theme.CardBg, _theme.Accent, 0.12));

        var canvasBg = ThemePalette.Brush(_backdropActive
            ? ThemePalette.WithAlpha(_theme.CanvasBg, _theme.IsLight ? (byte)205 : (byte)170)
            : _theme.CanvasBg);

        var tileNormalBorder = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.TextPrimary, _theme.IsLight ? (byte)32 : (byte)36));
        var tileHoverBorder = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 210));
        var tilePinnedBorder = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.PinnedBorder, 190));

        var root = new DockPanel();

        // Minimal flat header
        var headerBar = new DockPanel { Margin = new Thickness(4, 0, 4, 10) };

        var leftTitle = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        leftTitle.Children.Add(new TextBlock
        {
            Text = "Workspaces",
            Foreground = ThemePalette.Brush(_theme.TextPrimary),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        leftTitle.Children.Add(new TextBlock
        {
            Text = $"  ·  {(data.Mode == WorkspaceMode.Global ? "Global" : "Independent")}",
            Foreground = ThemePalette.Brush(_theme.TextSecondary),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        });
        DockPanel.SetDock(leftTitle, Dock.Left);
        headerBar.Children.Add(leftTitle);

        const string fullHint = "Drag app to move  ·  1–9 switch  ·  Right-click swap  ·  Esc";
        const string compactHint = "Drag app  ·  1–9 switch  ·  Right-click swap";

        if (!isPortrait)
        {
            headerBar.Children.Add(new TextBlock
            {
                Text = fullHint,
                Foreground = ThemePalette.Brush(_theme.TextMuted),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            });
        }

        DockPanel.SetDock(headerBar, Dock.Top);
        root.Children.Add(headerBar);

        if (isPortrait)
        {
            var hint = new TextBlock
            {
                Text = compactHint,
                Foreground = ThemePalette.Brush(_theme.TextMuted),
                FontSize = 10.5,
                Margin = new Thickness(4, -4, 4, 8)
            };
            DockPanel.SetDock(hint, Dock.Top);
            root.Children.Add(hint);
        }

        // Crisp 1px hairline separator
        var divider = new Border
        {
            Height = 1,
            Background = hairlineBrush,
            Margin = new Thickness(4, 0, 4, 10)
        };
        DockPanel.SetDock(divider, Dock.Top);
        root.Children.Add(divider);

        var grid = new UniformGrid
        {
            Columns = cols,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        for (int ws = 1; ws <= data.WorkspaceCount; ws++)
        {
            int wsIndex = ws;
            bool isActive = ws == data.ActiveWorkspace;
            var windows = data.WindowsByWorkspace.GetValueOrDefault(ws) ?? [];

            var canvas = new Canvas
            {
                Width = previewW,
                Height = previewH,
                Background = canvasBg,
                ClipToBounds = true
            };

            foreach (var win in windows)
            {
                var capturedWin = win;
                double relX = (win.Bounds.Left - data.Monitor.Bounds.Left) / monW;
                double relY = (win.Bounds.Top - data.Monitor.Bounds.Top) / monH;
                double relW = win.Bounds.Width / monW;
                double relH = win.Bounds.Height / monH;

                double x = Math.Clamp(relX * previewW, 3, Math.Max(3, previewW - 22));
                double y = Math.Clamp(relY * previewH, 3, Math.Max(3, previewH - 18));
                double w = Math.Clamp(relW * previewW, 20, Math.Max(20, previewW - x - 3));
                double h = Math.Clamp(relH * previewH, 18, Math.Max(18, previewH - y - 3));

                var tileGrid = new Grid();

                var contentStack = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };

                if (win.Icon is not null)
                {
                    double iconSize = Math.Min(20, Math.Max(12, Math.Min(w, h) * 0.42));
                    contentStack.Children.Add(new Image
                    {
                        Source = win.Icon,
                        Width = iconSize,
                        Height = iconSize,
                        HorizontalAlignment = HorizontalAlignment.Center
                    });
                }

                if (h >= 34 && w >= 46 && !string.IsNullOrWhiteSpace(win.Title))
                {
                    contentStack.Children.Add(new TextBlock
                    {
                        Text = win.Title,
                        Foreground = ThemePalette.Brush(win.IsPinned ? _theme.PinnedText : _theme.TextPrimary),
                        FontSize = 8.5,
                        FontWeight = FontWeights.Normal,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = Math.Max(18, w - 10),
                        Margin = new Thickness(0, 3, 0, 0),
                        HorizontalAlignment = HorizontalAlignment.Center
                    });
                }

                tileGrid.Children.Add(contentStack);

                Border? pinButton = null;
                if (_onTogglePinWindow is not null && w >= 34 && h >= 26)
                {
                    pinButton = new Border
                    {
                        Width = 16,
                        Height = 16,
                        CornerRadius = new CornerRadius(4),
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Top,
                        Margin = new Thickness(0, 3, 3, 0),
                        Cursor = Cursors.Hand,
                        Background = ThemePalette.Brush(win.IsPinned
                            ? ThemePalette.WithAlpha(_theme.PinnedBorder, 48)
                            : ThemePalette.WithAlpha(_theme.WindowBg, 175)),
                        Visibility = win.IsPinned ? Visibility.Visible : Visibility.Hidden,
                        ToolTip = win.IsPinned ? "Unpin window" : "Pin window across all workspaces",
                        Child = VectorIcons.Create(
                            VectorIcons.Pin,
                            ThemePalette.Brush(win.IsPinned ? _theme.PinnedBorder : _theme.TextSecondary),
                            size: 9,
                            strokeThickness: 1.6)
                    };

                    pinButton.MouseLeftButtonDown += (_, e) => e.Handled = true;
                    pinButton.MouseLeftButtonUp += (_, e) =>
                    {
                        e.Handled = true;
                        var updated = _onTogglePinWindow(capturedWin.Handle);
                        if (updated is not null)
                        {
                            RebuildOverview(updated);
                            CenterOnMonitor();
                        }
                    };
                    tileGrid.Children.Add(pinButton);
                }
                else if (win.IsPinned)
                {
                    tileGrid.Children.Add(new Border
                    {
                        Width = 5,
                        Height = 5,
                        CornerRadius = new CornerRadius(2.5),
                        Background = ThemePalette.Brush(_theme.PinnedBorder),
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Top,
                        Margin = new Thickness(0, 4, 4, 0)
                    });
                }

                var idleTileBorder = win.IsPinned ? tilePinnedBorder : tileNormalBorder;
                var winBox = new Border
                {
                    Width = w,
                    Height = h,
                    CornerRadius = new CornerRadius(4),
                    Cursor = Cursors.Hand,
                    Background = ThemePalette.Brush(win.IsPinned ? _theme.PinnedBg : _theme.WindowBoxBg),
                    BorderBrush = idleTileBorder,
                    BorderThickness = new Thickness(1),
                    ToolTip = win.IsPinned
                        ? $"{win.Title} (Pinned — click pin icon to unpin)"
                        : $"{win.Title} (Click to focus · Drag to move)",
                    Child = tileGrid
                };

                var localPinBtn = pinButton;
                winBox.MouseEnter += (_, _) =>
                {
                    if (_isDragging) return;
                    if (!capturedWin.IsPinned)
                        winBox.BorderBrush = tileHoverBorder;
                    if (localPinBtn is not null)
                        localPinBtn.Visibility = Visibility.Visible;
                };
                winBox.MouseLeave += (_, _) =>
                {
                    winBox.BorderBrush = idleTileBorder;
                    if (localPinBtn is not null && !capturedWin.IsPinned)
                        localPinBtn.Visibility = Visibility.Hidden;
                };
                winBox.MouseLeftButtonDown += (_, e) => BeginWindowTilePress(capturedWin, wsIndex, winBox, e);

                Canvas.SetLeft(winBox, x);
                Canvas.SetTop(winBox, y);
                canvas.Children.Add(winBox);
            }

            if (windows.Count == 0)
            {
                var emptyLabel = new TextBlock
                {
                    Text = "Empty",
                    Foreground = ThemePalette.Brush(_theme.TextMuted),
                    FontSize = 10.5
                };
                Canvas.SetLeft(emptyLabel, Math.Max(4, (previewW - 32) / 2));
                Canvas.SetTop(emptyLabel, Math.Max(4, (previewH - 14) / 2));
                canvas.Children.Add(emptyLabel);
            }

            // Minimal flat footer
            var footer = new DockPanel { Margin = new Thickness(2, 7, 2, 0) };

            var leftLabel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (isActive)
            {
                leftLabel.Children.Add(new Border
                {
                    Width = 6,
                    Height = 6,
                    CornerRadius = new CornerRadius(3),
                    Background = ThemePalette.Brush(_theme.Accent),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0)
                });
            }
            leftLabel.Children.Add(new TextBlock
            {
                Text = $"Workspace {ws}",
                Foreground = ThemePalette.Brush(isActive ? _theme.Accent : _theme.TextPrimary),
                FontSize = 11.5,
                FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center
            });
            DockPanel.SetDock(leftLabel, Dock.Left);
            footer.Children.Add(leftLabel);

            string countLabelText = windows.Count == 0 ? "—" : $"{windows.Count} {(windows.Count == 1 ? "app" : "apps")}";
            var countText = new TextBlock
            {
                Text = countLabelText,
                Foreground = ThemePalette.Brush(_theme.TextMuted),
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            footer.Children.Add(countText);

            var cardBody = new StackPanel { Orientation = Orientation.Vertical };
            cardBody.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderBrush = hairlineBrush,
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                Child = canvas
            });
            cardBody.Children.Add(footer);

            var idleCardBg = isActive ? cardActiveBg : cardIdleBg;
            var idleCardBorder = isActive ? ThemePalette.Brush(_theme.Accent) : hairlineBrush;
            var card = new Border
            {
                Margin = new Thickness(5),
                Padding = new Thickness(8),
                CornerRadius = new CornerRadius(8),
                Cursor = Cursors.Hand,
                Background = idleCardBg,
                BorderBrush = idleCardBorder,
                BorderThickness = new Thickness(isActive ? 1.5 : 1),
                Child = cardBody
            };

            _workspaceCards.Add(new WorkspaceCardTarget(wsIndex, card, isActive, idleCardBg, idleCardBorder, countText, countLabelText));

            card.MouseEnter += (_, _) =>
            {
                if (_isDragging) return;
                if (!isActive)
                {
                    card.BorderBrush = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 180));
                    card.Background = cardHoverBg;
                }
            };
            card.MouseLeave += (_, _) =>
            {
                if (_isDragging) return;
                if (!isActive)
                {
                    card.BorderBrush = hairlineBrush;
                    card.Background = cardIdleBg;
                }
            };
            card.MouseLeftButtonUp += (_, _) =>
            {
                if (_isDragging || _pressedWindow is not null)
                    return;

                SafeClose();
                _onSelectWorkspace(wsIndex);
            };
            card.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (_isDragging)
                {
                    CancelDrag();
                    return;
                }

                if (isActive || _onSwapWithActive is null)
                    return;

                var updated = _onSwapWithActive(wsIndex);
                if (updated is not null)
                {
                    RebuildOverview(updated);
                    CenterOnMonitor();
                }
            };

            grid.Children.Add(card);
        }

        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = grid
        };
        root.Children.Add(scroller);
        return root;
    }

    public void SafeClose()
    {
        if (_isClosing)
            return;

        _isClosing = true;
        try
        {
            Close();
        }
        catch (InvalidOperationException)
        {
            // Already closing or closed
        }
    }
}
