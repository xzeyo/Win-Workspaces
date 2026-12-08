using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Workspaces.Core;

namespace Workspaces.UI;

/// <summary>
/// Full-monitor, click-through, non-activating dim overlay used when a Scratchpad is summoned:
/// - On the active monitor (optional): sits immediately behind topmost scratchpad windows to visually separate
///   the floating mini desktop from the regular workspace beneath it.
/// - On other monitors (optional): gently dims non-active displays to keep focus on the active scratchpad.
/// </summary>
public sealed class ScratchpadDimOverlayWindow : Window
{
    private IntPtr _hwnd;
    private int _animGen;
    private bool _showing;

    public ScratchpadDimOverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Opacity = 0.0;

        SourceInitialized += (_, _) => ApplyNativeStyles();
    }

    public void ShowDim(MonitorState monitor, ThemePalette theme, int dimPercent)
    {
        _animGen++;
        double targetAlpha = Math.Clamp(dimPercent, 0, 95) / 100.0;
        if (targetAlpha <= 0.005)
        {
            HideDim();
            return;
        }

        Color baseColor = theme.IsLight
            ? ThemePalette.Blend(Color.FromRgb(12, 16, 24), theme.CanvasBg, 0.20)
            : ThemePalette.Blend(Color.FromRgb(6, 8, 13), theme.CanvasBg, 0.45);
        Background = ThemePalette.Brush(baseColor);

        double scale = monitor.DpiScale > 0 ? monitor.DpiScale : 1.0;
        Left = monitor.Bounds.Left / scale;
        Top = monitor.Bounds.Top / scale;
        Width = monitor.Bounds.Width / scale;
        Height = monitor.Bounds.Height / scale;

        double startOpacity = IsVisible ? Opacity : 0.0;
        BeginAnimation(OpacityProperty, null);

        if (!IsVisible)
        {
            Opacity = 0.0;
            Show();
        }

        ApplyExactBounds(monitor);

        _showing = true;
        var dur = TimeSpan.FromMilliseconds(125);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty, new DoubleAnimation(startOpacity, targetAlpha, dur) { EasingFunction = ease });
    }

    public void HideDim(bool immediate = false)
    {
        _animGen++;
        int gen = _animGen;
        _showing = false;

        if (!IsVisible)
            return;

        BeginAnimation(OpacityProperty, null);

        if (immediate)
        {
            Opacity = 0.0;
            Hide();
            return;
        }

        var dur = TimeSpan.FromMilliseconds(110);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(Opacity, 0.0, dur) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            if (gen == _animGen && !_showing && IsVisible)
                Hide();
        };
        BeginAnimation(OpacityProperty, fade);
    }

    private void ApplyExactBounds(MonitorState monitor)
    {
        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                monitor.Bounds.Left,
                monitor.Bounds.Top,
                monitor.Bounds.Width,
                monitor.Bounds.Height,
                NativeMethods.SWP_NOACTIVATE);
        }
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

            if (Environment.OSVersion.Version.Build >= 22000)
            {
                int noRound = NativeMethods.DWMWCP_DONOTROUND;
                NativeMethods.DwmSetWindowAttribute(_hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref noRound, sizeof(int));
            }

            if (Environment.OSVersion.Version.Build >= 19041)
                NativeMethods.SetWindowDisplayAffinity(_hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
        }
        catch { }
    }
}
