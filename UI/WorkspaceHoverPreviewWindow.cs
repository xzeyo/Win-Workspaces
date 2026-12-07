using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Workspaces.Core;

namespace Workspaces.UI;

/// <summary>
/// Flat modern single-workspace preview popup anchored directly beneath (or above)
/// the hovered pill on the persistent bar, backed by real DWM Acrylic blur.
/// </summary>
public sealed class WorkspaceHoverPreviewWindow : Window
{
    private readonly Border _rootFrame;
    private readonly TranslateTransform _slideTransform;
    private readonly StackPanel _contentStack;
    private IntPtr _hwnd;
    private bool _backdropActive;

    public WorkspaceHoverPreviewWindow()
    {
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
        FontFamily = new FontFamily("Segoe UI Variable, Segoe UI");

        _contentStack = new StackPanel { Orientation = Orientation.Vertical };
        _slideTransform = new TranslateTransform(0, 0);

        _rootFrame = new Border
        {
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 9, 10, 10),
            Background = Brushes.Transparent,
            RenderTransform = _slideTransform,
            Child = _contentStack
        };

        Content = _rootFrame;
        SourceInitialized += (_, _) => MakeClickThrough();
    }

    public void ShowPreview(
        SingleWorkspacePreviewData data,
        ThemePalette theme,
        WindowBackdrop backdrop,
        int windowOpacity,
        Point anchorCenterScreenPx,
        double pillEdgeScreenY,
        BarPosition barPosition)
    {
        bool wasVisible = IsVisible;
        _rootFrame.BeginAnimation(OpacityProperty, null);
        _slideTransform.BeginAnimation(TranslateTransform.YProperty, null);

        if (_hwnd != IntPtr.Zero)
            _backdropActive = WindowBackdropHelper.Apply(_hwnd, this, theme, backdrop, windowOpacity, isAlwaysInactive: true);

        BuildFlatPreviewContent(data, theme);

        SizeToContent = SizeToContent.Manual;
        SizeToContent = SizeToContent.WidthAndHeight;

        if (!IsVisible)
            Show();

        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;

        if (_hwnd != IntPtr.Zero)
            _backdropActive = WindowBackdropHelper.Apply(_hwnd, this, theme, backdrop, windowOpacity, isAlwaysInactive: true);

        UpdateLayout();
        PositionNearPill(data.Monitor, anchorCenterScreenPx, pillEdgeScreenY, barPosition);

        if (!wasVisible)
        {
            double startY = barPosition == BarPosition.Top ? -4 : 4;
            _slideTransform.Y = startY;
            var dur = TimeSpan.FromMilliseconds(110);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            _rootFrame.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease });
            _slideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(startY, 0, dur) { EasingFunction = ease });
        }
        else
        {
            _rootFrame.Opacity = 1.0;
            _slideTransform.Y = 0;
        }
    }

    public void HideAnimated(BarPosition barPosition)
    {
        if (IsVisible)
            Hide();
    }

    private void BuildFlatPreviewContent(SingleWorkspacePreviewData data, ThemePalette theme)
    {
        var hairlineBrush = ThemePalette.Brush(ThemePalette.WithAlpha(theme.TextPrimary, theme.IsLight ? (byte)24 : (byte)22));
        _rootFrame.BorderBrush = data.IsActive
            ? ThemePalette.Brush(ThemePalette.WithAlpha(theme.Accent, 185))
            : hairlineBrush;

        _contentStack.Children.Clear();

        double monW = Math.Max(1, data.Monitor.Bounds.Width);
        double monH = Math.Max(1, data.Monitor.Bounds.Height);
        bool isPortrait = monH > monW;

        double aspect = monW / monH;
        double previewW = isPortrait ? 146 : 228;
        double previewH = Math.Clamp(previewW / aspect, 108, 224);
        if (isPortrait)
            previewW = Math.Clamp(previewH * aspect, 126, 168);

        // Minimal flat header
        var header = new DockPanel { Margin = new Thickness(1, 0, 1, 7) };
        var leftTitle = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (data.IsActive)
        {
            leftTitle.Children.Add(new Border
            {
                Width = 6,
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Background = ThemePalette.Brush(theme.Accent),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });
        }
        leftTitle.Children.Add(new TextBlock
        {
            Text = $"Workspace {data.Workspace}",
            Foreground = ThemePalette.Brush(data.IsActive ? theme.Accent : theme.TextPrimary),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        DockPanel.SetDock(leftTitle, Dock.Left);
        header.Children.Add(leftTitle);

        header.Children.Add(new TextBlock
        {
            Text = data.Windows.Count == 0 ? "Empty" : $"{data.Windows.Count} {(data.Windows.Count == 1 ? "app" : "apps")}",
            Foreground = ThemePalette.Brush(theme.TextMuted),
            FontSize = 10,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        });
        _contentStack.Children.Add(header);

        var canvasBg = ThemePalette.Brush(_backdropActive
            ? ThemePalette.WithAlpha(theme.CanvasBg, theme.IsLight ? (byte)200 : (byte)165)
            : theme.CanvasBg);

        var canvas = new Canvas
        {
            Width = previewW,
            Height = previewH,
            Background = canvasBg,
            ClipToBounds = true
        };

        foreach (var win in data.Windows)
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
                double iconSize = Math.Min(18, Math.Max(12, Math.Min(w, h) * 0.42));
                contentStack.Children.Add(new Image
                {
                    Source = win.Icon,
                    Width = iconSize,
                    Height = iconSize,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
            }

            if (h >= 32 && w >= 42 && !string.IsNullOrWhiteSpace(win.Title))
            {
                contentStack.Children.Add(new TextBlock
                {
                    Text = win.Title,
                    Foreground = ThemePalette.Brush(win.IsPinned ? theme.PinnedText : theme.TextPrimary),
                    FontSize = 8.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = Math.Max(16, w - 8),
                    Margin = new Thickness(0, 2, 0, 0),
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
                    Background = ThemePalette.Brush(theme.PinnedBorder),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 3, 3, 0)
                });
            }

            var winBox = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(4),
                Background = ThemePalette.Brush(win.IsPinned ? theme.PinnedBg : theme.WindowBoxBg),
                BorderBrush = ThemePalette.Brush(win.IsPinned
                    ? ThemePalette.WithAlpha(theme.PinnedBorder, 190)
                    : ThemePalette.WithAlpha(theme.TextPrimary, theme.IsLight ? (byte)32 : (byte)36)),
                BorderThickness = new Thickness(1),
                Child = tileGrid
            };

            Canvas.SetLeft(winBox, x);
            Canvas.SetTop(winBox, y);
            canvas.Children.Add(winBox);
        }

        if (data.Windows.Count == 0)
        {
            var emptyLabel = new TextBlock
            {
                Text = "Empty",
                Foreground = ThemePalette.Brush(theme.TextMuted),
                FontSize = 10.5
            };
            Canvas.SetLeft(emptyLabel, Math.Max(4, (previewW - 32) / 2));
            Canvas.SetTop(emptyLabel, Math.Max(4, (previewH - 14) / 2));
            canvas.Children.Add(emptyLabel);
        }

        _contentStack.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderBrush = hairlineBrush,
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Child = canvas
        });
    }

    private void PositionNearPill(MonitorState monitor, Point anchorCenterScreenPx, double pillEdgeScreenY, BarPosition barPosition)
    {
        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;

        double scale = monitor.DpiScale > 0 ? monitor.DpiScale : 1.0;

        if (_hwnd != IntPtr.Zero && NativeMethods.GetWindowRect(_hwnd, out var rect) && rect.Width > 0 && rect.Height > 0)
        {
            int marginPx = (int)Math.Round(6 * scale);
            int gapPx = (int)Math.Round(8 * scale);

            int targetX = (int)Math.Round(anchorCenterScreenPx.X - (rect.Width / 2.0));
            int minX = monitor.WorkArea.Left + marginPx;
            int maxX = monitor.WorkArea.Right - rect.Width - marginPx;
            if (maxX >= minX)
                targetX = Math.Clamp(targetX, minX, maxX);

            int targetY = barPosition == BarPosition.Top
                ? (int)Math.Round(pillEdgeScreenY + gapPx)
                : (int)Math.Round(pillEdgeScreenY - gapPx - rect.Height);

            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                targetX,
                targetY,
                0,
                0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
        else
        {
            double x = (anchorCenterScreenPx.X / scale) - (ActualWidth / 2.0);
            double monLeft = monitor.WorkArea.Left / scale;
            double monRight = monitor.WorkArea.Right / scale;
            Left = Math.Clamp(x, monLeft + 4, Math.Max(monLeft + 4, monRight - ActualWidth - 4));
            Top = barPosition == BarPosition.Top
                ? (pillEdgeScreenY / scale) + 6
                : (pillEdgeScreenY / scale) - ActualHeight - 6;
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
