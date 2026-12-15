using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Workspaces.Core;

namespace Workspaces.UI;

/// <summary>
/// Large, edge-anchored workspace peek drawer that slides smoothly out from the left or right side
/// of a monitor after hovering at the screen edge. Clicking anywhere on the preview immediately
/// shifts to that adjacent workspace.
/// Supports two distinct preview styles:
/// - StatePreview: crisp live-captured screenshot of the adjacent workspace peeking over at big scale.
/// - Privacy: large near-actual-scale layout blueprint showing exact window geometry, app icons,
///   and app names only (never exposing sensitive window titles or screen contents).
/// </summary>
public sealed class WorkspaceEdgePeekWindow : Window
{
    private readonly Border _rootFrame;
    private readonly StackPanel _contentStack;
    private readonly TranslateTransform _slideTransform;
    private readonly Action<IntPtr, int> _onShiftToWorkspace;

    private IntPtr _hwnd;
    private bool _backdropActive;
    private bool _isHovering;
    private bool _isShowing;
    private int _animGen;
    private ThemePalette? _lastTheme;

    public IntPtr MonitorHandle { get; private set; }
    public EdgePeekSide ActiveSide { get; private set; }
    public int TargetWorkspace { get; private set; }
    public bool IsPeeking => IsVisible && _isShowing;

    public WorkspaceEdgePeekWindow(Action<IntPtr, int> onShiftToWorkspace)
    {
        _onShiftToWorkspace = onShiftToWorkspace;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = false;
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
            BorderThickness = new Thickness(1.25),
            Padding = new Thickness(12, 10, 12, 11),
            Background = Brushes.Transparent,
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
            UpdateHoverBorder();
        };
        _rootFrame.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (MonitorHandle != IntPtr.Zero && TargetWorkspace >= 1)
            {
                IntPtr mon = MonitorHandle;
                int ws = TargetWorkspace;
                HidePeek(immediate: true);
                _onShiftToWorkspace(mon, ws);
            }
        };

        Content = _rootFrame;
        SourceInitialized += (_, _) => ApplyNativeStyles();
    }

    public void ShowPeek(
        SingleWorkspacePreviewData data,
        EdgePeekSide side,
        BitmapSource? cachedSnapshot,
        EdgePeekConfig peekCfg,
        ThemePalette theme,
        WindowBackdrop backdrop,
        int windowOpacity,
        int cursorScreenY,
        bool isPreviewDemo = false)
    {
        _animGen++;
        bool wasVisible = IsVisible && _isShowing && MonitorHandle == data.Monitor.Handle && ActiveSide == side;

        MonitorHandle = data.Monitor.Handle;
        ActiveSide = side;
        TargetWorkspace = data.Workspace;
        _lastTheme = theme;

        _rootFrame.BeginAnimation(OpacityProperty, null);
        _slideTransform.BeginAnimation(TranslateTransform.XProperty, null);

        if (_hwnd != IntPtr.Zero)
            _backdropActive = WindowBackdropHelper.Apply(_hwnd, this, theme, backdrop, windowOpacity, isAlwaysInactive: true);

        BuildPeekContent(data, side, cachedSnapshot, peekCfg, theme, isPreviewDemo);
        UpdateHoverBorder();

        SizeToContent = SizeToContent.Manual;
        SizeToContent = SizeToContent.WidthAndHeight;

        if (!IsVisible)
            Show();

        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;

        if (_hwnd != IntPtr.Zero)
            _backdropActive = WindowBackdropHelper.Apply(_hwnd, this, theme, backdrop, windowOpacity, isAlwaysInactive: true);

        UpdateLayout();
        PositionAtMonitorEdge(data.Monitor, side, cursorScreenY);

        _isShowing = true;

        if (!wasVisible)
        {
            double startX = side == EdgePeekSide.Left ? -26 : 26;
            _slideTransform.X = startX;
            var dur = TimeSpan.FromMilliseconds(135);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            _rootFrame.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease });
            _slideTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(startX, 0.0, dur) { EasingFunction = ease });
        }
        else
        {
            _rootFrame.Opacity = 1.0;
            _slideTransform.X = 0.0;
        }
    }

    public void HidePeek(bool immediate = false)
    {
        _animGen++;
        int gen = _animGen;
        _isShowing = false;
        _isHovering = false;

        if (!IsVisible)
            return;

        _rootFrame.BeginAnimation(OpacityProperty, null);
        _slideTransform.BeginAnimation(TranslateTransform.XProperty, null);

        if (immediate)
        {
            Hide();
            return;
        }

        double endX = ActiveSide == EdgePeekSide.Left ? -20 : 20;
        var dur = TimeSpan.FromMilliseconds(115);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(_rootFrame.Opacity, 0.0, dur) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            if (gen == _animGen && !_isShowing && IsVisible)
                Hide();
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
            ? ThemePalette.Brush(ThemePalette.WithAlpha(_lastTheme.Accent, 210))
            : ThemePalette.Brush(ThemePalette.WithAlpha(_lastTheme.SurfaceBorder, _lastTheme.IsLight ? (byte)130 : (byte)95));
    }

    private void BuildPeekContent(
        SingleWorkspacePreviewData data,
        EdgePeekSide side,
        BitmapSource? cachedSnapshot,
        EdgePeekConfig peekCfg,
        ThemePalette theme,
        bool isPreviewDemo)
    {
        _contentStack.Children.Clear();

        double scale = data.Monitor.DpiScale > 0 ? data.Monitor.DpiScale : 1.0;
        double workW = Math.Max(1, data.Monitor.WorkArea.Width / scale);
        double workH = Math.Max(1, data.Monitor.WorkArea.Height / scale);
        double aspect = workW / workH;

        // Compute large, near-actual-scale viewport sized by PeekWidthPercent and safely bounded on vertical/ultrawide monitors
        double targetPct = Math.Clamp(peekCfg.PeekWidthPercent, 25, 60) / 100.0;
        double maxCanvasW = Math.Max(260, workW * targetPct - 26);
        double maxCanvasH = Math.Max(220, workH * 0.76 - 84);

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
        var header = new DockPanel { Margin = new Thickness(1, 0, 1, 9), Width = canvasW };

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

        var shiftChip = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 2.5, 8, 2.5),
            Background = ThemePalette.Brush(ThemePalette.WithAlpha(theme.Accent, 36)),
            Child = new TextBlock
            {
                Text = isPreviewDemo ? "Preview · Click to shift" : "Click to shift",
                Foreground = ThemePalette.Brush(theme.Accent),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold
            }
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
            viewportChild = BuildScreenshotViewport(canvasW, canvasH, cachedSnapshot, data.Windows, theme);
        }
        else
        {
            viewportChild = BuildPrivacyLayoutViewport(canvasW, canvasH, data, theme, isFallbackFromSnapshot);
        }

        _contentStack.Children.Add(new Border
        {
            Width = canvasW,
            Height = canvasH,
            CornerRadius = new CornerRadius(8),
            BorderBrush = hairlineBrush,
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Child = viewportChild
        });
    }

    private UIElement BuildEmptyViewport(double canvasW, double canvasH, int workspace, ThemePalette theme)
    {
        var bg = ThemePalette.Brush(_backdropActive
            ? ThemePalette.WithAlpha(theme.CanvasBg, theme.IsLight ? (byte)195 : (byte)165)
            : theme.CanvasBg);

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
        List<WindowSnapshot> windows,
        ThemePalette theme)
    {
        var grid = new Grid { Width = canvasW, Height = canvasH, ClipToBounds = true };

        var img = new Image
        {
            Source = snapshot,
            Stretch = Stretch.UniformToFill,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        grid.Children.Add(img);

        // Subtle floating app chip bar along bottom so all apps on this workspace are scannable at a glance
        var chipRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };

        int shown = 0;
        var seenApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var win in windows)
        {
            string appName = FormatFriendlyAppName(win.ProcessName, win.Title);
            if (!seenApps.Add(appName))
                continue;

            if (shown >= 5)
                break;

            var inner = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (win.Icon is not null)
            {
                inner.Children.Add(new Image
                {
                    Source = win.Icon,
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

            chipRow.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 3, 8, 3),
                Margin = new Thickness(0, 0, 6, 0),
                Background = ThemePalette.Brush(ThemePalette.WithAlpha(theme.WindowBg, theme.IsLight ? (byte)228 : (byte)215)),
                BorderBrush = ThemePalette.Brush(ThemePalette.WithAlpha(theme.SurfaceBorder, 90)),
                BorderThickness = new Thickness(1),
                Child = inner
            });
            shown++;
        }

        int extra = windows.Count - shown;
        if (extra > 0)
        {
            chipRow.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 3, 7, 3),
                Background = ThemePalette.Brush(ThemePalette.WithAlpha(theme.WindowBg, theme.IsLight ? (byte)228 : (byte)215)),
                BorderBrush = ThemePalette.Brush(ThemePalette.WithAlpha(theme.SurfaceBorder, 90)),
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

        var canvasBg = ThemePalette.Brush(_backdropActive
            ? ThemePalette.WithAlpha(theme.CanvasBg, theme.IsLight ? (byte)205 : (byte)172)
            : theme.CanvasBg);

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

        // Render in back-to-front order (EnumWindows returns Z-order top-to-bottom, so reverse it)
        for (int i = data.Windows.Count - 1; i >= 0; i--)
        {
            var win = data.Windows[i];
            double relX = (win.Bounds.Left - workLeft) / workW;
            double relY = (win.Bounds.Top - workTop) / workH;
            double relW = win.Bounds.Width / workW;
            double relH = win.Bounds.Height / workH;

            double pad = 5;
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

            var winCard = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(8),
                Background = ThemePalette.Brush(win.IsPinned ? theme.PinnedBg : theme.WindowBoxBg),
                BorderBrush = ThemePalette.Brush(win.IsPinned
                    ? ThemePalette.WithAlpha(theme.PinnedBorder, 200)
                    : ThemePalette.WithAlpha(theme.WindowBoxBorder, 165)),
                BorderThickness = new Thickness(1),
                Child = cardGrid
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

    private void PositionAtMonitorEdge(MonitorState monitor, EdgePeekSide side, int cursorScreenY)
    {
        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;

        double scale = monitor.DpiScale > 0 ? monitor.DpiScale : 1.0;

        if (_hwnd != IntPtr.Zero && NativeMethods.GetWindowRect(_hwnd, out var rect) && rect.Width > 0 && rect.Height > 0)
        {
            int w = rect.Width;
            int h = rect.Height;
            int marginX = (int)Math.Round(6 * scale);
            int marginY = (int)Math.Round(12 * scale);

            int x = side == EdgePeekSide.Left
                ? monitor.WorkArea.Left + marginX
                : monitor.WorkArea.Right - w - marginX;

            // Anchor vertically around the cursor while clamping strictly inside the monitor WorkArea
            int desiredY = cursorScreenY > 0
                ? cursorScreenY - (h / 2)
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
        double monHeight = monitor.WorkArea.Height / scale;

        Left = side == EdgePeekSide.Left ? monLeft + 6 : monRight - ActualWidth - 6;
        Top = monTop + Math.Max(12, (monHeight - ActualHeight) / 2.0);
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
            src.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                if (msg == NativeMethods.WM_MOUSEACTIVATE)
                {
                    handled = true;
                    return (IntPtr)NativeMethods.MA_NOACTIVATE;
                }
                return IntPtr.Zero;
            });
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
}
