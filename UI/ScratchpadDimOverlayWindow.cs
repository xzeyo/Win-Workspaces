using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Workspaces.Core;

namespace Workspaces.UI;

/// <summary>
/// Full-monitor, non-activating overlay used when a Scratchpad is summoned:
/// - Visual dim mode (blockInput = false): click-through backdrop behind scratchpad windows or on non-active monitors.
/// - Input-blocking shield mode (blockInput = true): clears WS_EX_TRANSPARENT and covers the monitor WorkArea
///   (leaving the Windows taskbar/tray accessible) to block mouse clicks, hover, and scroll from reaching
///   non-scratchpad background apps — even when visual dim opacity is 0%.
/// Always inserts itself strictly below interactive topmost windows (Settings & open scratchpad apps)
/// so Settings never gets trapped behind the shield when focus changes.
/// </summary>
public sealed class ScratchpadDimOverlayWindow : Window
{
    private IntPtr _hwnd;
    private int _animGen;
    private bool _showing;
    private bool _blockingInput;
    private Action? _onBlockedClick;

    public IntPtr NativeHandle => _hwnd != IntPtr.Zero ? _hwnd : new WindowInteropHelper(this).Handle;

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

        PreviewMouseDown += (_, e) =>
        {
            if (_blockingInput)
            {
                e.Handled = true;
                _onBlockedClick?.Invoke();
            }
        };

        SourceInitialized += (_, _) => ApplyNativeStyles();
    }

    public void ShowOverlay(
        MonitorState monitor,
        ThemePalette theme,
        int dimPercent,
        bool blockInput,
        Action? onBlockedClick = null,
        IntPtr insertAfterHwnd = default)
    {
        _animGen++;
        _onBlockedClick = onBlockedClick;
        _blockingInput = blockInput;

        double targetAlpha = Math.Clamp(dimPercent, 0, 95) / 100.0;
        if (!blockInput && targetAlpha <= 0.005)
        {
            HideDim();
            return;
        }

        bool invisibleShieldOnly = blockInput && targetAlpha <= 0.005;
        if (invisibleShieldOnly)
        {
            // Alpha = 1/255 is visually invisible yet intercepts 100% of Win32 mouse hit-testing
            Background = ThemePalette.Brush(Color.FromArgb(1, 0, 0, 0));
            targetAlpha = 1.0;
        }
        else
        {
            Color baseColor = theme.IsLight
                ? ThemePalette.Blend(Color.FromRgb(12, 16, 24), theme.CanvasBg, 0.20)
                : ThemePalette.Blend(Color.FromRgb(6, 8, 13), theme.CanvasBg, 0.45);
            Background = ThemePalette.Brush(baseColor);
        }

        // Cover WorkArea when blocking input so the Windows Taskbar & System Tray remain reachable as an escape hatch
        var rect = blockInput ? monitor.WorkArea : monitor.Bounds;
        double scale = monitor.DpiScale > 0 ? monitor.DpiScale : 1.0;
        Left = rect.Left / scale;
        Top = rect.Top / scale;
        Width = rect.Width / scale;
        Height = rect.Height / scale;

        double startOpacity = IsVisible ? Opacity : (blockInput ? Math.Max(0.01, targetAlpha * 0.25) : 0.0);
        BeginAnimation(OpacityProperty, null);

        if (!IsVisible)
        {
            Opacity = startOpacity;
            Show();
        }

        ApplyClickThroughStyle(clickThrough: !blockInput);
        ApplyExactBounds(rect, insertAfterHwnd);

        _showing = true;
        if (invisibleShieldOnly)
        {
            Opacity = 1.0;
        }
        else
        {
            var dur = TimeSpan.FromMilliseconds(125);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(OpacityProperty, new DoubleAnimation(startOpacity, targetAlpha, dur) { EasingFunction = ease });
        }
    }

    public void PlaceBehind(IntPtr insertAfterHwnd)
    {
        if (!IsVisible)
            return;

        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;

        if (_hwnd == IntPtr.Zero || insertAfterHwnd == _hwnd)
            return;

        IntPtr target = insertAfterHwnd != IntPtr.Zero && NativeMethods.IsWindow(insertAfterHwnd)
            ? insertAfterHwnd
            : NativeMethods.HWND_TOPMOST;

        NativeMethods.SetWindowPos(
            _hwnd,
            target,
            0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    public void HideDim(bool immediate = false)
    {
        _animGen++;
        int gen = _animGen;
        _showing = false;
        _blockingInput = false;
        _onBlockedClick = null;

        if (!IsVisible)
            return;

        // Immediately restore click-through so background apps are responsive the instant scratchpad closes
        ApplyClickThroughStyle(clickThrough: true);
        BeginAnimation(OpacityProperty, null);

        if (immediate)
        {
            Opacity = 0.0;
            Hide();
            return;
        }

        var dur = TimeSpan.FromMilliseconds(105);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(Opacity, 0.0, dur) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            if (gen == _animGen && !_showing && IsVisible)
                Hide();
        };
        BeginAnimation(OpacityProperty, fade);
    }

    private void ApplyExactBounds(NativeMethods.RECT rect, IntPtr insertAfterHwnd)
    {
        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;

        if (_hwnd != IntPtr.Zero)
        {
            IntPtr target = insertAfterHwnd != IntPtr.Zero && insertAfterHwnd != _hwnd && NativeMethods.IsWindow(insertAfterHwnd)
                ? insertAfterHwnd
                : NativeMethods.HWND_TOPMOST;

            NativeMethods.SetWindowPos(
                _hwnd,
                target,
                rect.Left,
                rect.Top,
                rect.Width,
                rect.Height,
                NativeMethods.SWP_NOACTIVATE);
        }
    }

    private void ApplyClickThroughStyle(bool clickThrough)
    {
        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == IntPtr.Zero)
            return;

        long exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        if (clickThrough)
            exStyle |= NativeMethods.WS_EX_TRANSPARENT;
        else
            exStyle &= ~NativeMethods.WS_EX_TRANSPARENT;

        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)exStyle);
    }

    private void ApplyNativeStyles()
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == IntPtr.Zero) return;

        ApplyClickThroughStyle(clickThrough: !_blockingInput);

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
