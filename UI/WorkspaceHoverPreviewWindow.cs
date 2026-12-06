using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Workspaces.Core;

namespace Workspaces.UI;

/// <summary>
/// Floating single-workspace mini-layout preview anchored right beneath (or above)
/// the hovered workspace pill on the persistent bar.
/// </summary>
public sealed class WorkspaceHoverPreviewWindow : Window
{
    private readonly Border _outerBorder;
    private readonly TranslateTransform _slideTransform;
    private readonly StackPanel _contentStack;
    private IntPtr _hwnd;

    public WorkspaceHoverPreviewWindow()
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

        _contentStack = new StackPanel { Orientation = Orientation.Vertical };
        _slideTransform = new TranslateTransform(0, 0);

        _outerBorder = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(UiTokens.RadiusCard),
            Padding = new Thickness(10),
            Margin = new Thickness(12),
            RenderTransform = _slideTransform,
            Effect = new DropShadowEffect
            {
                BlurRadius = 22,
                ShadowDepth = 6,
                Opacity = 0.5,
                Color = Colors.Black
            },
            Child = _contentStack
        };

        Content = _outerBorder;
        SourceInitialized += (_, _) => MakeClickThrough();
    }

    public void ShowPreview(
        SingleWorkspacePreviewData data,
        ThemePalette theme,
        Point anchorCenterScreenPx,
        double pillEdgeScreenY,
        BarPosition barPosition)
    {
        bool wasVisible = IsVisible && Opacity > 0.1;
        BeginAnimation(OpacityProperty, null);
        _slideTransform.BeginAnimation(TranslateTransform.YProperty, null);

        BuildPreviewContent(data, theme);

        SizeToContent = SizeToContent.Manual;
        SizeToContent = SizeToContent.WidthAndHeight;

        if (!IsVisible)
            Show();
        UpdateLayout();

        PositionNearPill(data.Monitor, anchorCenterScreenPx, pillEdgeScreenY, barPosition);

        if (!wasVisible)
        {
            double startY = barPosition == BarPosition.Top ? -6 : 6;
            _slideTransform.Y = startY;
            var dur = TimeSpan.FromMilliseconds(120);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease });
            _slideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(startY, 0, dur) { EasingFunction = ease });
        }
        else
        {
            Opacity = 1.0;
            _slideTransform.Y = 0;
        }
    }

    public void HideAnimated(BarPosition barPosition)
    {
        if (!IsVisible)
            return;

        double endY = barPosition == BarPosition.Top ? -5 : 5;
        var dur = TimeSpan.FromMilliseconds(100);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(Opacity, 0.0, dur) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            if (Opacity <= 0.05)
                Hide();
        };
        BeginAnimation(OpacityProperty, fade);
        _slideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(_slideTransform.Y, endY, dur) { EasingFunction = ease });
    }

    private void BuildPreviewContent(SingleWorkspacePreviewData data, ThemePalette theme)
    {
        _outerBorder.Background = Surfaces.PanelBrush(theme);
        _outerBorder.BorderBrush = data.IsActive
            ? ThemePalette.Brush(theme.Accent)
            : Surfaces.EdgeBrush(theme);

        _contentStack.Children.Clear();

        double monW = Math.Max(1, data.Monitor.Bounds.Width);
        double monH = Math.Max(1, data.Monitor.Bounds.Height);
        bool isPortrait = monH > monW;

        double aspect = monW / monH;
        double previewW = isPortrait ? 142 : 226;
        double previewH = Math.Clamp(previewW / aspect, 108, 224);
        if (isPortrait)
            previewW = Math.Clamp(previewH * aspect, 118, 165);

        // Header row: Workspace N + status/app count pill
        var header = new DockPanel { Margin = new Thickness(1, 0, 1, 7) };
        var title = new TextBlock
        {
            Text = $"Workspace {data.Workspace}",
            Foreground = ThemePalette.Brush(data.IsActive ? theme.Accent : theme.TextPrimary),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(title, Dock.Left);
        header.Children.Add(title);

        var badge = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6, 1.5, 6, 1.5),
            HorizontalAlignment = HorizontalAlignment.Right,
            Background = ThemePalette.Brush(data.IsActive
                ? ThemePalette.WithAlpha(theme.Accent, 42)
                : theme.PillInactive),
            Child = new TextBlock
            {
                Text = data.IsActive
                    ? $"ACTIVE · {data.Windows.Count}"
                    : $"{data.Windows.Count} {(data.Windows.Count == 1 ? "app" : "apps")}",
                Foreground = ThemePalette.Brush(data.IsActive ? theme.Accent : theme.TextSecondary),
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold
            }
        };
        header.Children.Add(badge);
        _contentStack.Children.Add(header);

        var canvasGradient = new LinearGradientBrush(
            theme.CanvasBg,
            ThemePalette.Blend(theme.CanvasBg, theme.Accent, 0.08),
            new Point(0, 0),
            new Point(1, 1));
        canvasGradient.Freeze();

        var canvas = new Canvas
        {
            Width = previewW,
            Height = previewH,
            Background = canvasGradient,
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

            var winInner = new DockPanel();
            if (h >= 26)
            {
                var topStrip = new Border
                {
                    Height = 3.5,
                    CornerRadius = new CornerRadius(3, 3, 0, 0),
                    Background = ThemePalette.Brush(ThemePalette.WithAlpha(win.IsPinned ? theme.PinnedBorder : theme.Accent, 95))
                };
                DockPanel.SetDock(topStrip, Dock.Top);
                winInner.Children.Add(topStrip);
            }

            var winContent = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (win.Icon is not null)
            {
                double iconSize = Math.Min(20, Math.Max(12, Math.Min(w, h) * 0.42));
                winContent.Children.Add(new Image
                {
                    Source = win.Icon,
                    Width = iconSize,
                    Height = iconSize,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
            }

            if (h >= 34 && w >= 42 && !string.IsNullOrWhiteSpace(win.Title))
            {
                winContent.Children.Add(new TextBlock
                {
                    Text = win.IsPinned ? $"PIN · {win.Title}" : win.Title,
                    Foreground = ThemePalette.Brush(win.IsPinned ? theme.PinnedText : theme.TextPrimary),
                    FontSize = 8.5,
                    FontWeight = FontWeights.Medium,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = Math.Max(16, w - 8),
                    Margin = new Thickness(0, 2, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
            }

            winInner.Children.Add(winContent);

            var winBox = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(5),
                Background = ThemePalette.Brush(win.IsPinned ? theme.PinnedBg : theme.WindowBoxBg),
                BorderBrush = ThemePalette.Brush(win.IsPinned ? theme.PinnedBorder : theme.WindowBoxBorder),
                BorderThickness = new Thickness(1),
                Child = winInner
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
                FontSize = 11,
                FontWeight = FontWeights.Medium
            };
            Canvas.SetLeft(emptyLabel, Math.Max(4, (previewW - 36) / 2));
            Canvas.SetTop(emptyLabel, Math.Max(4, (previewH - 16) / 2));
            canvas.Children.Add(emptyLabel);
        }

        _contentStack.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(UiTokens.RadiusControl),
            BorderBrush = ThemePalette.Brush(ThemePalette.WithAlpha(theme.SurfaceBorder, 80)),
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
            // Compensate for the 12 DIP DropShadow outer margin around _outerBorder so the visible card hugs cleanly
            int shadowPadPx = (int)Math.Round(12 * scale);
            int gapPx = (int)Math.Round(8 * scale);

            int targetX = (int)Math.Round(anchorCenterScreenPx.X - (rect.Width / 2.0));
            int minX = monitor.WorkArea.Left - shadowPadPx + marginPx;
            int maxX = monitor.WorkArea.Right - rect.Width + shadowPadPx - marginPx;
            if (maxX >= minX)
                targetX = Math.Clamp(targetX, minX, maxX);

            int targetY = barPosition == BarPosition.Top
                ? (int)Math.Round(pillEdgeScreenY + gapPx - shadowPadPx)
                : (int)Math.Round(pillEdgeScreenY - gapPx - rect.Height + shadowPadPx);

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
                ? (pillEdgeScreenY / scale) + 4
                : (pillEdgeScreenY / scale) - ActualHeight - 4;
        }
    }

    private void MakeClickThrough()
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        long exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)exStyle);
    }
}
