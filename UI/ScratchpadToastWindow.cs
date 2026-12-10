using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WpfPath = System.Windows.Shapes.Path;
using Workspaces.Core;

namespace Workspaces.UI;

/// <summary>
/// Flat modern, click-through, non-activating mini notification toast backed by real native
/// DWM Acrylic / Mica / Solid blur (via WindowBackdropHelper), sharing the exact surface,
/// border, corner, and palette language of Settings, Workspace Overview, and Hover Preview.
/// </summary>
public sealed class ScratchpadToastWindow : Window
{
    private readonly Border _rootFrame;
    private readonly Border _iconBadge;
    private readonly WpfPath _iconPath;
    private readonly TextBlock _titleText;
    private readonly TextBlock _detailText;
    private readonly StackPanel _textStack;
    private readonly TranslateTransform _slideTransform;
    private readonly DispatcherTimer _hideTimer;

    private IntPtr _hwnd;
    private int _animGen;
    private bool _isShowing;

    public ScratchpadToastWindow()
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

        _iconPath = VectorIcons.Create(VectorIcons.Scratchpad, Brushes.White, size: 14, strokeThickness: 1.65);

        _iconBadge = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(UiTokens.RadiusControl),
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _iconPath
        };

        _titleText = new TextBlock
        {
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        _detailText = new TextBlock
        {
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        _textStack = new StackPanel
        {
            Orientation = Orientation.Vertical,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _titleText, _detailText }
        };

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        row.Children.Add(_iconBadge);
        row.Children.Add(_textStack);

        _slideTransform = new TranslateTransform(0, 0);

        _rootFrame = new Border
        {
            BorderThickness = new Thickness(1),
            Padding = new Thickness(11, 9, 14, 9),
            Background = Brushes.Transparent,
            RenderTransform = _slideTransform,
            Child = row
        };

        Content = _rootFrame;

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
        _hideTimer.Tick += (_, _) => HideToast();

        SourceInitialized += (_, _) => ApplyNativeStyles();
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

    public void HideToast()
    {
        _hideTimer.Stop();
        _animGen++;
        _isShowing = false;
        _rootFrame.BeginAnimation(OpacityProperty, null);
        _slideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        if (IsVisible)
            Hide();
    }

    public void ShowToast(
        MonitorState monitor,
        string title,
        string detail,
        bool isWarning,
        ScratchpadConfig spCfg,
        ThemePalette theme,
        WindowBackdrop backdrop,
        string? iconPathData = null)
    {
        _hideTimer.Stop();
        _animGen++;

        bool wasVisible = IsVisible && _isShowing;
        bool anchoredTop = spCfg.ToastPosition is ToastPosition.TopLeft or ToastPosition.TopCenter or ToastPosition.TopRight;

        // Derive every single color from the active ThemePalette (no hardcoded off-theme colors)
        Color rawAccent = isWarning ? theme.PinnedBorder : theme.Accent;
        Color indicatorColor = Color.FromRgb(rawAccent.R, rawAccent.G, rawAccent.B);
        byte badgeAlpha = theme.IsLight ? (byte)30 : (byte)38;

        _iconPath.Data = Geometry.Parse(string.IsNullOrWhiteSpace(iconPathData) ? VectorIcons.Scratchpad : iconPathData);
        _iconPath.Stroke = ThemePalette.Brush(indicatorColor);
        _iconBadge.Background = ThemePalette.Brush(ThemePalette.WithAlpha(indicatorColor, badgeAlpha));

        _titleText.Foreground = ThemePalette.Brush(theme.TextPrimary);
        _detailText.Foreground = ThemePalette.Brush(theme.TextSecondary);

        _rootFrame.BorderBrush = isWarning
            ? ThemePalette.Brush(ThemePalette.WithAlpha(indicatorColor, theme.IsLight ? (byte)135 : (byte)115))
            : ThemePalette.Brush(ThemePalette.WithAlpha(theme.SurfaceBorder, theme.IsLight ? (byte)115 : (byte)85));

        ApplySizeLayout(spCfg.ToastSize, title, detail);

        int tintPercent = Math.Clamp(spCfg.ToastOpacity, 0, 100);
        if (_hwnd != IntPtr.Zero)
            WindowBackdropHelper.Apply(_hwnd, this, theme, backdrop, tintPercent, isAlwaysInactive: true);

        SizeToContent = SizeToContent.Manual;
        SizeToContent = SizeToContent.WidthAndHeight;

        _rootFrame.BeginAnimation(OpacityProperty, null);
        _slideTransform.BeginAnimation(TranslateTransform.YProperty, null);

        if (!IsVisible)
            Show();

        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;

        if (_hwnd != IntPtr.Zero)
            WindowBackdropHelper.Apply(_hwnd, this, theme, backdrop, tintPercent, isAlwaysInactive: true);

        UpdateLayout();
        PositionOnMonitor(monitor, spCfg.ToastPosition);

        _isShowing = true;

        if (!wasVisible)
        {
            double startY = anchoredTop ? -5 : 5;
            _slideTransform.Y = startY;
            var dur = TimeSpan.FromMilliseconds(115);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            _rootFrame.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease });
            _slideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(startY, 0.0, dur) { EasingFunction = ease });
        }
        else
        {
            _rootFrame.Opacity = 1.0;
            _slideTransform.Y = 0.0;
        }

        _hideTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(spCfg.ToastDurationMs, 600, 5000));
        _hideTimer.Start();
    }

    private void ApplySizeLayout(ToastSize size, string title, string detail)
    {
        bool hasDetail = !string.IsNullOrWhiteSpace(detail);

        switch (size)
        {
            case ToastSize.Compact:
                _rootFrame.Padding = new Thickness(9, 7, 12, 7);
                _iconBadge.Width = 22;
                _iconBadge.Height = 22;
                _iconBadge.CornerRadius = new CornerRadius(6);
                _iconBadge.Margin = new Thickness(0, 0, 8, 0);
                _iconPath.Width = 12;
                _iconPath.Height = 12;
                _textStack.Orientation = Orientation.Horizontal;
                _titleText.FontSize = 11.5;
                _titleText.Text = hasDetail ? $"{title}  ·  " : title;
                _titleText.MaxWidth = 190;
                _detailText.FontSize = 11;
                _detailText.Text = detail;
                _detailText.Margin = new Thickness(0);
                _detailText.MaxWidth = 220;
                _detailText.Visibility = hasDetail ? Visibility.Visible : Visibility.Collapsed;
                break;

            case ToastSize.Large:
                _rootFrame.Padding = new Thickness(14, 11, 18, 11);
                _iconBadge.Width = 32;
                _iconBadge.Height = 32;
                _iconBadge.CornerRadius = new CornerRadius(UiTokens.RadiusControl);
                _iconBadge.Margin = new Thickness(0, 0, 12, 0);
                _iconPath.Width = 16;
                _iconPath.Height = 16;
                _textStack.Orientation = Orientation.Vertical;
                _titleText.FontSize = 13.5;
                _titleText.Text = title;
                _titleText.MaxWidth = 320;
                _detailText.FontSize = 12;
                _detailText.Text = detail;
                _detailText.Margin = new Thickness(0, 2, 0, 0);
                _detailText.MaxWidth = 320;
                _detailText.Visibility = hasDetail ? Visibility.Visible : Visibility.Collapsed;
                break;

            default: // Medium
                _rootFrame.Padding = new Thickness(11, 9, 15, 9);
                _iconBadge.Width = 26;
                _iconBadge.Height = 26;
                _iconBadge.CornerRadius = new CornerRadius(UiTokens.RadiusControl);
                _iconBadge.Margin = new Thickness(0, 0, 10, 0);
                _iconPath.Width = 13.5;
                _iconPath.Height = 13.5;
                _textStack.Orientation = Orientation.Vertical;
                _titleText.FontSize = 12;
                _titleText.Text = title;
                _titleText.MaxWidth = 260;
                _detailText.FontSize = 11;
                _detailText.Text = detail;
                _detailText.Margin = new Thickness(0, 1.5, 0, 0);
                _detailText.MaxWidth = 260;
                _detailText.Visibility = hasDetail ? Visibility.Visible : Visibility.Collapsed;
                break;
        }
    }

    private void PositionOnMonitor(MonitorState monitor, ToastPosition position)
    {
        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;

        double scale = monitor.DpiScale > 0 ? monitor.DpiScale : 1.0;

        if (_hwnd != IntPtr.Zero && NativeMethods.GetWindowRect(_hwnd, out var rect) && rect.Width > 0 && rect.Height > 0)
        {
            int w = rect.Width;
            int h = rect.Height;
            int padX = (int)Math.Round(16 * scale);
            int padTop = (int)Math.Round(18 * scale);
            int padBottom = (int)Math.Round(20 * scale);

            int x = position switch
            {
                ToastPosition.TopLeft or ToastPosition.BottomLeft => monitor.WorkArea.Left + padX,
                ToastPosition.TopRight or ToastPosition.BottomRight => monitor.WorkArea.Right - w - padX,
                _ => monitor.WorkArea.Left + (monitor.WorkArea.Width - w) / 2
            };

            int y = position is ToastPosition.TopLeft or ToastPosition.TopCenter or ToastPosition.TopRight
                ? monitor.WorkArea.Top + padTop
                : monitor.WorkArea.Bottom - h - padBottom;

            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                x, y, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            return;
        }

        double monLeft = monitor.WorkArea.Left / scale;
        double monTop = monitor.WorkArea.Top / scale;
        double monRight = monitor.WorkArea.Right / scale;
        double monBottom = monitor.WorkArea.Bottom / scale;
        double monWidth = monitor.WorkArea.Width / scale;

        Left = position switch
        {
            ToastPosition.TopLeft or ToastPosition.BottomLeft => monLeft + 16,
            ToastPosition.TopRight or ToastPosition.BottomRight => monRight - ActualWidth - 16,
            _ => monLeft + (monWidth - ActualWidth) / 2.0
        };
        Top = position is ToastPosition.TopLeft or ToastPosition.TopCenter or ToastPosition.TopRight
            ? monTop + 18
            : monBottom - ActualHeight - 20;
    }

    private void ApplyNativeStyles()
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

            int excludePeek = 1;
            NativeMethods.DwmSetWindowAttribute(_hwnd, NativeMethods.DWMWA_EXCLUDED_FROM_PEEK, ref excludePeek, sizeof(int));

            if (Environment.OSVersion.Version.Build >= 19041)
                NativeMethods.SetWindowDisplayAffinity(_hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
        }
        catch { }
    }
}
