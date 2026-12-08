using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using WpfPath = System.Windows.Shapes.Path;
using Workspaces.Core;

namespace Workspaces.UI;

/// <summary>
/// Customizable, non-activating, click-through mini toast shown on a monitor when the Scratchpad
/// cannot open (e.g. fullscreen app/game, excluded program, disabled monitor, or empty scratchpad).
/// </summary>
public sealed class ScratchpadToastWindow : Window
{
    private readonly Border _outerBorder;
    private readonly Border _accentBar;
    private readonly WpfPath _iconPath;
    private readonly TextBlock _titleText;
    private readonly TextBlock _detailText;
    private readonly StackPanel _textStack;
    private readonly TranslateTransform _slideTransform;
    private readonly DispatcherTimer _hideTimer;

    private IntPtr _hwnd;
    private int _animGen;
    private bool _isShowing;
    private bool _anchoredTop = true;

    public ScratchpadToastWindow()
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

        _accentBar = new Border
        {
            Width = 3,
            CornerRadius = new CornerRadius(1.5),
            Margin = new Thickness(0, 1, 9, 1),
            VerticalAlignment = VerticalAlignment.Stretch
        };

        _iconPath = VectorIcons.Create(VectorIcons.Scratchpad, Brushes.White, size: 14, strokeThickness: 1.7);
        _iconPath.Margin = new Thickness(0, 0, 8, 0);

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
        row.Children.Add(_accentBar);
        row.Children.Add(_iconPath);
        row.Children.Add(_textStack);

        _slideTransform = new TranslateTransform(0, 0);

        _outerBorder = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(12, 8, 14, 8),
            Margin = new Thickness(12),
            RenderTransform = _slideTransform,
            Effect = new DropShadowEffect
            {
                BlurRadius = 18,
                ShadowDepth = 4,
                Opacity = 0.42,
                Color = Colors.Black
            },
            Child = row
        };

        Content = _outerBorder;

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
        _hideTimer.Tick += (_, _) => StartHideAnimation();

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

    public void ShowToast(
        MonitorState monitor,
        string title,
        string detail,
        bool isWarning,
        ScratchpadConfig spCfg,
        ThemePalette theme)
    {
        _hideTimer.Stop();
        _animGen++;

        bool wasVisible = IsVisible && _isShowing;
        _anchoredTop = spCfg.ToastPosition is ToastPosition.TopLeft or ToastPosition.TopCenter or ToastPosition.TopRight;

        Color indicatorColor = isWarning
            ? Color.FromRgb(245, 166, 62)
            : theme.Accent;

        int opacityPct = Math.Clamp(spCfg.ToastOpacity, 40, 100);
        byte bgAlpha = (byte)Math.Clamp((int)Math.Round(opacityPct * 2.55), 102, 255);
        if (theme.IsLight)
            bgAlpha = (byte)Math.Min(252, bgAlpha + 18);

        _outerBorder.Background = ThemePalette.Brush(ThemePalette.WithAlpha(theme.WindowBg, bgAlpha));
        _outerBorder.BorderBrush = Surfaces.EdgeBrush(theme);

        _accentBar.Background = ThemePalette.Brush(indicatorColor);
        _iconPath.Stroke = ThemePalette.Brush(indicatorColor);
        _titleText.Foreground = ThemePalette.Brush(theme.TextPrimary);
        _detailText.Foreground = ThemePalette.Brush(theme.TextSecondary);

        ApplySizeLayout(spCfg.ToastSize, title, detail);

        SizeToContent = SizeToContent.Manual;
        SizeToContent = SizeToContent.WidthAndHeight;

        double startOffsetY = _anchoredTop ? -10 : 10;

        if (!wasVisible)
        {
            BeginAnimation(OpacityProperty, null);
            _slideTransform.BeginAnimation(TranslateTransform.YProperty, null);

            Opacity = 0.0;
            _slideTransform.Y = startOffsetY;

            if (!IsVisible)
                Show();
            UpdateLayout();
            PositionOnMonitor(monitor, spCfg.ToastPosition);

            _isShowing = true;
            var inDur = TimeSpan.FromMilliseconds(125);
            var inEase = new CubicEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, inDur) { EasingFunction = inEase });
            _slideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(startOffsetY, 0.0, inDur) { EasingFunction = inEase });
        }
        else
        {
            double curOpacity = Opacity;
            double curY = _slideTransform.Y;

            BeginAnimation(OpacityProperty, null);
            _slideTransform.BeginAnimation(TranslateTransform.YProperty, null);

            UpdateLayout();
            PositionOnMonitor(monitor, spCfg.ToastPosition);

            if (curOpacity < 0.98 || Math.Abs(curY) > 0.5)
            {
                var recDur = TimeSpan.FromMilliseconds(85);
                var recEase = new CubicEase { EasingMode = EasingMode.EaseOut };
                BeginAnimation(OpacityProperty, new DoubleAnimation(curOpacity, 1.0, recDur) { EasingFunction = recEase });
                _slideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(curY, 0.0, recDur) { EasingFunction = recEase });
            }
            else
            {
                Opacity = 1.0;
                _slideTransform.Y = 0.0;
            }
        }

        _hideTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(spCfg.ToastDurationMs, 600, 5000));
        _hideTimer.Start();
    }

    private void ApplySizeLayout(ToastSize size, string title, string detail)
    {
        switch (size)
        {
            case ToastSize.Compact:
                _outerBorder.CornerRadius = new CornerRadius(9);
                _outerBorder.Padding = new Thickness(10, 6, 12, 6);
                _accentBar.Width = 2.5;
                _accentBar.Margin = new Thickness(0, 1, 7, 1);
                _iconPath.Width = 12;
                _iconPath.Height = 12;
                _iconPath.Margin = new Thickness(0, 0, 7, 0);
                _textStack.Orientation = Orientation.Horizontal;
                _titleText.FontSize = 11.5;
                _titleText.Text = string.IsNullOrWhiteSpace(detail) ? title : $"{title}  ·  ";
                _titleText.MaxWidth = 190;
                _detailText.FontSize = 11;
                _detailText.Text = detail;
                _detailText.Margin = new Thickness(0);
                _detailText.MaxWidth = 220;
                _detailText.Visibility = string.IsNullOrWhiteSpace(detail) ? Visibility.Collapsed : Visibility.Visible;
                break;

            case ToastSize.Large:
                _outerBorder.CornerRadius = new CornerRadius(13);
                _outerBorder.Padding = new Thickness(15, 11, 18, 11);
                _accentBar.Width = 3.5;
                _accentBar.Margin = new Thickness(0, 1, 11, 1);
                _iconPath.Width = 16;
                _iconPath.Height = 16;
                _iconPath.Margin = new Thickness(0, 0, 10, 0);
                _textStack.Orientation = Orientation.Vertical;
                _titleText.FontSize = 13.5;
                _titleText.Text = title;
                _titleText.MaxWidth = 320;
                _detailText.FontSize = 12;
                _detailText.Text = detail;
                _detailText.Margin = new Thickness(0, 2, 0, 0);
                _detailText.MaxWidth = 320;
                _detailText.Visibility = string.IsNullOrWhiteSpace(detail) ? Visibility.Collapsed : Visibility.Visible;
                break;

            default: // Medium
                _outerBorder.CornerRadius = new CornerRadius(11);
                _outerBorder.Padding = new Thickness(12, 8, 15, 8);
                _accentBar.Width = 3;
                _accentBar.Margin = new Thickness(0, 1, 9, 1);
                _iconPath.Width = 14;
                _iconPath.Height = 14;
                _iconPath.Margin = new Thickness(0, 0, 8, 0);
                _textStack.Orientation = Orientation.Vertical;
                _titleText.FontSize = 12;
                _titleText.Text = title;
                _titleText.MaxWidth = 260;
                _detailText.FontSize = 11;
                _detailText.Text = detail;
                _detailText.Margin = new Thickness(0, 1.5, 0, 0);
                _detailText.MaxWidth = 260;
                _detailText.Visibility = string.IsNullOrWhiteSpace(detail) ? Visibility.Collapsed : Visibility.Visible;
                break;
        }
    }

    private void StartHideAnimation()
    {
        _hideTimer.Stop();
        int gen = _animGen;
        double endOffsetY = _anchoredTop ? -8 : 8;

        var dur = TimeSpan.FromMilliseconds(150);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(Opacity, 0.0, dur) { EasingFunction = ease };
        var slide = new DoubleAnimation(_slideTransform.Y, endOffsetY, dur) { EasingFunction = ease };

        fade.Completed += (_, _) =>
        {
            if (gen != _animGen)
                return;

            _isShowing = false;
            Hide();
        };

        BeginAnimation(OpacityProperty, fade);
        _slideTransform.BeginAnimation(TranslateTransform.YProperty, slide);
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
            int padX = (int)Math.Round(12 * scale);
            int padTop = (int)Math.Round(16 * scale);
            int padBottom = (int)Math.Round(18 * scale);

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
            ToastPosition.TopLeft or ToastPosition.BottomLeft => monLeft + 12,
            ToastPosition.TopRight or ToastPosition.BottomRight => monRight - ActualWidth - 12,
            _ => monLeft + (monWidth - ActualWidth) / 2.0
        };
        Top = position is ToastPosition.TopLeft or ToastPosition.TopCenter or ToastPosition.TopRight
            ? monTop + 16
            : monBottom - ActualHeight - 18;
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
