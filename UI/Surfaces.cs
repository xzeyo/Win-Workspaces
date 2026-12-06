using System.Windows;
using System.Windows.Media;

namespace Workspaces.UI;

/// <summary>Shared sizing tokens so every window uses the same corner language.</summary>
public static class UiTokens
{
    public const double RadiusWindow = 18;   // big panels (overview)
    public const double RadiusFloat = 14;    // floating pills (OSD, bar)
    public const double RadiusCard = 12;     // setting cards, theme / animation tiles
    public const double RadiusControl = 8;   // buttons, inputs, segmented pills
}

/// <summary>
/// Translucent surface fills for layered (AllowsTransparency) windows.
/// Plain per-pixel-alpha brushes: the DWM composites them live, so the desktop
/// really shows through and stays current as windows move underneath.
/// No screen capture, no timer refresh, zero CPU cost.
/// </summary>
public static class Surfaces
{
    /// <summary>Live panel opacity (OSD + bar), 0-255. Driven by AppConfig.PanelOpacity.</summary>
    public static int PanelAlpha { get; set; } = 178;

    /// <summary>Live overview dim level, 0-255. Driven by AppConfig.ScrimOpacity.</summary>
    public static int ScrimAlpha { get; set; } = 153;

    /// <summary>Raised when opacity values change so visible surfaces can repaint live.</summary>
    public static event Action? Changed;

    public static void NotifyChanged() => Changed?.Invoke();

    /// <summary>
    /// Vertical translucent panel fill with a subtle top-to-bottom deepening.
    /// Light themes run more opaque so text stays readable over bright desktops.
    /// </summary>
    public static Brush PanelBrush(ThemePalette theme)
    {
        int baseAlpha = theme.IsLight ? Math.Min(250, PanelAlpha + 40) : PanelAlpha;
        return Gradient(
            ThemePalette.WithAlpha(theme.WindowBg, (byte)baseAlpha),
            ThemePalette.WithAlpha(theme.WindowBg, (byte)Math.Min(250, baseAlpha + 24)));
    }

    /// <summary>Uniform translucent dim layer — desktop stays visible, just darker.</summary>
    public static Brush ScrimBrush(ThemePalette theme) =>
        ThemePalette.Brush(ThemePalette.WithAlpha(theme.CanvasBg,
            (byte)(theme.IsLight ? Math.Min(250, ScrimAlpha + 20) : ScrimAlpha)));

    /// <summary>Thin light-catching edge: bright top-left fading to a faint bottom-right.</summary>
    public static Brush EdgeBrush(ThemePalette theme, bool strong = true)
    {
        Color from, to;
        if (theme.IsLight)
        {
            from = Color.FromArgb(strong ? (byte)235 : (byte)205, 255, 255, 255);
            to = Color.FromArgb(strong ? (byte)80 : (byte)55, 100, 115, 140);
        }
        else
        {
            from = Color.FromArgb(strong ? (byte)100 : (byte)62, 255, 255, 255);
            to = Color.FromArgb(strong ? (byte)24 : (byte)12, 255, 255, 255);
        }

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1)
        };
        brush.GradientStops.Add(new GradientStop(from, 0));
        brush.GradientStops.Add(new GradientStop(to, 1));
        brush.Freeze();
        return brush;
    }

    /// <summary>Soft accent glow used as an ambient light behind content.</summary>
    public static Brush AmbientGlow(ThemePalette theme, byte alpha = 54)
    {
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.85, 0.0),
            GradientOrigin = new Point(0.85, 0.0),
            RadiusX = 0.85,
            RadiusY = 0.95
        };
        brush.GradientStops.Add(new GradientStop(ThemePalette.WithAlpha(theme.Accent, alpha), 0));
        brush.GradientStops.Add(new GradientStop(ThemePalette.WithAlpha(theme.Accent, 0), 1));
        brush.Freeze();
        return brush;
    }

    private static Brush Gradient(Color top, Color bottom)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1)
        };
        brush.GradientStops.Add(new GradientStop(top, 0));
        brush.GradientStops.Add(new GradientStop(bottom, 1));
        brush.Freeze();
        return brush;
    }
}
