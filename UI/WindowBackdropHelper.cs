using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Workspaces.Core;

namespace Workspaces.UI;

/// <summary>
/// Single-pass hardware blur engine for non-layered WPF windows (Settings, Overview, Hover Preview).
/// Uses native Windows 11 DWMWA_SYSTEMBACKDROP_TYPE (Acrylic / Mica / Mica Alt) on Win11 22H2+
/// for active windows, and single-pass SetWindowCompositionAttribute (WCA_ACCENT_POLICY) for
/// Windows 10 or always-inactive click-through popups so blur stays visible without double-tinting.
/// </summary>
public static class WindowBackdropHelper
{
    private static readonly bool IsWin11 = Environment.OSVersion.Version.Build >= 22000;
    private static readonly bool SupportsSystemBackdrop = Environment.OSVersion.Version.Build >= 22621;

    /// <summary>
    /// Removes WS_SYSMENU from a WindowChrome window so DWM never paints duplicate native
    /// min/max/close glyphs while GlassFrameThickness = -1 stays active for real blur.
    /// </summary>
    public static void RemoveNativeCaptionButtons(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            long style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE).ToInt64();
            if ((style & NativeMethods.WS_SYSMENU) != 0)
            {
                NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE, (IntPtr)(style & ~NativeMethods.WS_SYSMENU));
                NativeMethods.SetWindowPos(
                    hwnd,
                    IntPtr.Zero,
                    0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_FRAMECHANGED);
            }
        }
        catch { }
    }

    /// <summary>
    /// Applies the selected backdrop blur and sets a single non-stacking window background tint.
    /// Returns true if a translucent blur backdrop is active; false if solid.
    /// </summary>
    public static bool Apply(
        IntPtr hwnd,
        Window window,
        ThemePalette theme,
        WindowBackdrop backdrop,
        int tintPercent,
        bool isAlwaysInactive = false)
    {
        if (hwnd == IntPtr.Zero)
        {
            window.Background = ThemePalette.Brush(theme.WindowBg);
            return false;
        }

        try
        {
            int dark = theme.IsLight ? 0 : 1;
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

            if (IsWin11)
            {
                int corner = NativeMethods.DWMWCP_ROUND;
                NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
            }

            if (backdrop == WindowBackdrop.Solid)
            {
                DisableSystemBackdrop(hwnd);
                DisableAccentPolicy(hwnd);
                window.Background = ThemePalette.Brush(theme.WindowBg);
                return false;
            }

            // Extend glass across full client area so DWM backdrop composites cleanly under WPF
            var margins = new NativeMethods.MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
            NativeMethods.DwmExtendFrameIntoClientArea(hwnd, ref margins);

            if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
                target.BackgroundColor = Colors.Transparent;

            double ratio = Math.Clamp(tintPercent, 0, 100) / 100.0;

            // Active windows on Win11 22H2+ use native DWMWA_SYSTEMBACKDROP_TYPE (zero drag lag, real Mica/Acrylic)
            if (SupportsSystemBackdrop && !isAlwaysInactive)
            {
                DisableAccentPolicy(hwnd);

                int dwmBackdrop = backdrop switch
                {
                    WindowBackdrop.Acrylic => NativeMethods.DWMSBT_TRANSIENTWINDOW,
                    WindowBackdrop.Mica => NativeMethods.DWMSBT_MAINWINDOW,
                    WindowBackdrop.MicaAlt => NativeMethods.DWMSBT_TABBEDWINDOW,
                    _ => NativeMethods.DWMSBT_NONE
                };

                int hr = NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE, ref dwmBackdrop, sizeof(int));
                if (hr == 0)
                {
                    // Single gentle theme tint over native DWM blur so blur stays clearly visible
                    int maxOverlay = backdrop == WindowBackdrop.Acrylic
                        ? (theme.IsLight ? 150 : 125)
                        : (theme.IsLight ? 135 : 105);
                    byte overlayAlpha = (byte)Math.Clamp((int)Math.Round(ratio * maxOverlay), 1, 200);
                    window.Background = ThemePalette.Brush(ThemePalette.WithAlpha(theme.WindowBg, overlayAlpha));
                    return true;
                }
            }

            // Fallback (Win10, older Win11, or always-inactive popups): single-pass AccentPolicy Acrylic/Blur
            DisableSystemBackdrop(hwnd);

            int accentState = backdrop == WindowBackdrop.Mica
                ? NativeMethods.ACCENT_ENABLE_BLURBEHIND
                : NativeMethods.ACCENT_ENABLE_ACRYLICBLURBEHIND;

            int minAlpha = theme.IsLight ? 95 : 42;
            int maxAlpha = theme.IsLight ? 215 : 195;
            byte accentAlpha = (byte)Math.Clamp((int)Math.Round(minAlpha + ratio * (maxAlpha - minAlpha)), 20, 225);

            ApplyAccentPolicy(hwnd, theme.WindowBg, accentState, accentAlpha);

            // Strictly alpha=1 on WPF Window.Background so WPF never double-tints on top of AccentPolicy!
            window.Background = ThemePalette.Brush(ThemePalette.WithAlpha(theme.WindowBg, 1));
            return true;
        }
        catch
        {
            window.Background = ThemePalette.Brush(theme.WindowBg);
            return false;
        }
    }

    private static void DisableSystemBackdrop(IntPtr hwnd)
    {
        if (!SupportsSystemBackdrop) return;
        try
        {
            int none = NativeMethods.DWMSBT_NONE;
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE, ref none, sizeof(int));
        }
        catch { }
    }

    private static void ApplyAccentPolicy(IntPtr hwnd, Color tintColor, int accentState, byte alpha)
    {
        var policy = new NativeMethods.AccentPolicy
        {
            AccentState = accentState,
            AccentFlags = 2,
            GradientColor = ToAbgr(ThemePalette.WithAlpha(tintColor, alpha))
        };
        SetAccentPolicy(hwnd, policy);
    }

    private static void DisableAccentPolicy(IntPtr hwnd)
    {
        SetAccentPolicy(hwnd, new NativeMethods.AccentPolicy
        {
            AccentState = NativeMethods.ACCENT_DISABLED,
            AccentFlags = 2
        });
    }

    private static void SetAccentPolicy(IntPtr hwnd, NativeMethods.AccentPolicy policy)
    {
        int size = Marshal.SizeOf<NativeMethods.AccentPolicy>();
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, ptr, false);
            var data = new NativeMethods.WindowCompositionAttributeData
            {
                Attribute = NativeMethods.WCA_ACCENT_POLICY,
                Data = ptr,
                SizeOfData = size
            };
            NativeMethods.SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    private static uint ToAbgr(Color c) =>
        ((uint)c.A << 24) | ((uint)c.B << 16) | ((uint)c.G << 8) | c.R;
}
