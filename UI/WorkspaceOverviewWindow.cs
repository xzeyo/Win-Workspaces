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
/// Simple, flat, modern floating workspace overview with real native DWM blur.
/// Zero heavy shadows, zero full-screen scrims, crisp 1px borders, responsive for
/// both horizontal and vertical (portrait) monitors.
/// </summary>
public sealed class WorkspaceOverviewWindow : Window
{
    private readonly Action<int> _onSelectWorkspace;
    private readonly Func<int, WorkspaceOverviewData?>? _onSwapWithActive;
    private readonly ThemePalette _theme;
    private readonly WindowBackdrop _backdrop;
    private readonly int _windowOpacity;
    private readonly double _availW;
    private readonly double _availH;
    private readonly MonitorState _monitor;
    private readonly Border _rootFrame;
    private int _workspaceCount;
    private bool _backdropActive;

    public WorkspaceOverviewWindow(
        WorkspaceOverviewData data,
        ThemePalette theme,
        WindowBackdrop backdrop,
        int windowOpacity,
        Action<int> onSelectWorkspace,
        Func<int, WorkspaceOverviewData?>? onSwapWithActive = null)
    {
        _onSelectWorkspace = onSelectWorkspace;
        _onSwapWithActive = onSwapWithActive;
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
                Close();
                return;
            }

            int num = e.Key switch
            {
                >= Key.D1 and <= Key.D9 => (e.Key - Key.D1) + 1,
                >= Key.NumPad1 and <= Key.NumPad9 => (e.Key - Key.NumPad1) + 1,
                _ => 0
            };

            if (num >= 1 && num <= _workspaceCount)
            {
                Close();
                _onSelectWorkspace(num);
            }
        };

        Deactivated += (_, _) =>
        {
            if (IsVisible)
                Close();
        };

        _rootFrame = new Border
        {
            BorderThickness = new Thickness(1),
            BorderBrush = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.SurfaceBorder, 75)),
            Padding = new Thickness(18, 16, 18, 16),
            Background = Brushes.Transparent
        };

        Content = _rootFrame;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            _backdropActive = WindowBackdropHelper.Apply(hwnd, this, _theme, _backdrop, _windowOpacity);
            _rootFrame.Child = BuildFlatLayout(data);
        };

        Loaded += (_, _) =>
        {
            if (_rootFrame.Child is null)
                _rootFrame.Child = BuildFlatLayout(data);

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

    private void CenterOnMonitor()
    {
        UpdateLayout();
        double scale = _monitor.DpiScale > 0 ? _monitor.DpiScale : 1.0;
        double monLeft = _monitor.WorkArea.Left / scale;
        double monTop = _monitor.WorkArea.Top / scale;

        Left = monLeft + (_availW - ActualWidth) / 2.0;
        Top = monTop + (_availH - ActualHeight) / 2.0;
    }

    private UIElement BuildFlatLayout(WorkspaceOverviewData data)
    {
        _workspaceCount = data.WorkspaceCount;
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

        previewW = Math.Clamp(previewW, 96, maxPreviewW);
        previewH = Math.Clamp(previewH, 82, maxPreviewH);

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

        if (!isPortrait)
        {
            headerBar.Children.Add(new TextBlock
            {
                Text = "1–9 switch  ·  Right-click swap  ·  Esc",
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
                Text = "1–9 switch  ·  Right-click swap  ·  Esc",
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

                if (win.IsPinned)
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

                var winBox = new Border
                {
                    Width = w,
                    Height = h,
                    CornerRadius = new CornerRadius(4),
                    Background = ThemePalette.Brush(win.IsPinned ? _theme.PinnedBg : _theme.WindowBoxBg),
                    BorderBrush = ThemePalette.Brush(win.IsPinned
                        ? ThemePalette.WithAlpha(_theme.PinnedBorder, 190)
                        : ThemePalette.WithAlpha(_theme.TextPrimary, _theme.IsLight ? (byte)32 : (byte)36)),
                    BorderThickness = new Thickness(1),
                    ToolTip = win.IsPinned ? $"{win.Title} (Pinned)" : win.Title,
                    Child = tileGrid
                };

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

            footer.Children.Add(new TextBlock
            {
                Text = windows.Count == 0 ? "—" : $"{windows.Count} {(windows.Count == 1 ? "app" : "apps")}",
                Foreground = ThemePalette.Brush(_theme.TextMuted),
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            });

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

            var idleBorder = isActive ? ThemePalette.Brush(_theme.Accent) : hairlineBrush;
            var card = new Border
            {
                Margin = new Thickness(5),
                Padding = new Thickness(8),
                CornerRadius = new CornerRadius(8),
                Cursor = Cursors.Hand,
                Background = isActive ? cardActiveBg : cardIdleBg,
                BorderBrush = idleBorder,
                BorderThickness = new Thickness(isActive ? 1.5 : 1),
                Child = cardBody
            };

            card.MouseEnter += (_, _) =>
            {
                if (!isActive)
                {
                    card.BorderBrush = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 180));
                    card.Background = cardHoverBg;
                }
            };
            card.MouseLeave += (_, _) =>
            {
                if (!isActive)
                {
                    card.BorderBrush = hairlineBrush;
                    card.Background = cardIdleBg;
                }
            };
            card.MouseLeftButtonUp += (_, _) =>
            {
                Close();
                _onSelectWorkspace(wsIndex);
            };
            card.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (isActive || _onSwapWithActive is null)
                    return;

                var updated = _onSwapWithActive(wsIndex);
                if (updated is not null)
                {
                    _rootFrame.Child = BuildFlatLayout(updated);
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
}
