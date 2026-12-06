using System.Windows;
using System.Windows.Media;
using Workspaces.Core;

namespace Workspaces.UI;

public sealed record ThemePalette(
    Color WindowBg,
    Color SurfaceBg,
    Color SurfaceBorder,
    Color CardBg,
    Color ActiveCardBg,
    Color CanvasBg,
    Color TextPrimary,
    Color TextSecondary,
    Color TextMuted,
    Color Accent,
    Color AccentText,
    Color PillInactive,
    Color WindowBoxBg,
    Color WindowBoxBorder,
    Color PinnedBg,
    Color PinnedBorder,
    Color PinnedText,
    Color ControlBg,
    Color ControlBorder,
    Color SecondaryButtonBg)
{
    /// <summary>True for light palettes; glass tint, edges and saturation adapt to it.</summary>
    public bool IsLight => (0.299 * WindowBg.R + 0.587 * WindowBg.G + 0.114 * WindowBg.B) > 150;

    public static SolidColorBrush Brush(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    public static Color WithAlpha(Color color, byte alpha) =>
        Color.FromArgb(alpha, color.R, color.G, color.B);

    public static Color Blend(Color baseColor, Color overlay, double amount)
    {
        byte r = (byte)Math.Clamp(baseColor.R + (overlay.R - baseColor.R) * amount, 0, 255);
        byte g = (byte)Math.Clamp(baseColor.G + (overlay.G - baseColor.G) * amount, 0, 255);
        byte b = (byte)Math.Clamp(baseColor.B + (overlay.B - baseColor.B) * amount, 0, 255);
        return Color.FromRgb(r, g, b);
    }
}

public static class ThemeManager
{
    /// <summary>User-editable Custom theme seeds, driven from AppConfig.CustomTheme.</summary>
    public static (Color Base, Color Canvas, Color Text, Color Accent) CustomColors { get; set; } =
        (Color.FromRgb(16, 20, 28), Color.FromRgb(11, 15, 22), Color.FromRgb(242, 245, 251), Color.FromRgb(79, 140, 255));

    public static void SetCustomColors(string? baseHex, string? canvasHex, string? textHex, string? accentHex)
    {
        CustomColors = (
            ParseHex(baseHex, CustomColors.Base),
            ParseHex(canvasHex, CustomColors.Canvas),
            ParseHex(textHex, CustomColors.Text),
            ParseHex(accentHex, CustomColors.Accent));
    }

    private static Color ParseHex(string? hex, Color fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex) && ColorConverter.ConvertFromString(hex.Trim()) is Color c)
                return c;
        }
        catch { }
        return fallback;
    }

    private static ThemePalette BuildCustomPalette()
    {
        var (bg, canvas, text, accent) = CustomColors;
        bool light = (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) > 150;
        Color accentText = (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B) > 160
            ? Color.FromRgb(16, 18, 24)
            : Colors.White;

        return new ThemePalette(
            WindowBg: bg,
            SurfaceBg: ThemePalette.WithAlpha(ThemePalette.Blend(bg, text, light ? 0.05 : 0.10), 240),
            SurfaceBorder: ThemePalette.WithAlpha(accent, (byte)(light ? 110 : 100)),
            CardBg: ThemePalette.WithAlpha(ThemePalette.Blend(bg, text, light ? 0.06 : 0.13), 228),
            ActiveCardBg: ThemePalette.WithAlpha(ThemePalette.Blend(bg, accent, 0.18), 236),
            CanvasBg: canvas,
            TextPrimary: text,
            TextSecondary: ThemePalette.Blend(text, bg, 0.35),
            TextMuted: ThemePalette.Blend(text, bg, 0.60),
            Accent: accent,
            AccentText: accentText,
            PillInactive: ThemePalette.WithAlpha(text, (byte)(light ? 40 : 45)),
            WindowBoxBg: ThemePalette.WithAlpha(ThemePalette.Blend(bg, accent, 0.10), 215),
            WindowBoxBorder: ThemePalette.WithAlpha(accent, 185),
            PinnedBg: ThemePalette.WithAlpha(ThemePalette.Blend(bg, text, 0.12), 205),
            PinnedBorder: ThemePalette.WithAlpha(text, 200),
            PinnedText: ThemePalette.Blend(text, bg, 0.10),
            ControlBg: ThemePalette.Blend(bg, text, light ? 0.05 : 0.10),
            ControlBorder: ThemePalette.Blend(bg, text, light ? 0.16 : 0.22),
            SecondaryButtonBg: ThemePalette.Blend(bg, text, light ? 0.05 : 0.10));
    }

    public static void ApplyToApplicationResources(AppTheme theme)
    {
        var app = Application.Current;
        if (app is null) return;

        var p = GetPalette(theme);
        bool isLight = p.IsLight;

        var res = app.Resources;
        res["BrushWindowBg"] = ThemePalette.Brush(p.WindowBg);
        res["BrushSurfaceBg"] = ThemePalette.Brush(p.SurfaceBg);
        res["BrushPopupBg"] = ThemePalette.Brush(ThemePalette.WithAlpha(p.WindowBg, 248));
        res["BrushCardBg"] = ThemePalette.Brush(p.CardBg);
        res["BrushBorder"] = ThemePalette.Brush(ThemePalette.WithAlpha(p.SurfaceBorder, isLight ? (byte)130 : (byte)95));
        res["BrushControlBg"] = ThemePalette.Brush(p.ControlBg);
        res["BrushControlHover"] = ThemePalette.Brush(ThemePalette.Blend(p.ControlBg, p.TextPrimary, isLight ? 0.06 : 0.09));
        res["BrushControlBorder"] = ThemePalette.Brush(p.ControlBorder);
        res["BrushTextPrimary"] = ThemePalette.Brush(p.TextPrimary);
        res["BrushTextSecondary"] = ThemePalette.Brush(p.TextSecondary);
        res["BrushTextMuted"] = ThemePalette.Brush(p.TextMuted);
        res["BrushAccent"] = ThemePalette.Brush(p.Accent);
        res["BrushAccentSoft"] = ThemePalette.Brush(ThemePalette.WithAlpha(p.Accent, isLight ? (byte)36 : (byte)46));
        res["BrushAccentText"] = ThemePalette.Brush(p.AccentText);
        res["BrushScrollThumb"] = ThemePalette.Brush(ThemePalette.WithAlpha(p.TextPrimary, 70));
        res["BrushScrollThumbHover"] = ThemePalette.Brush(ThemePalette.WithAlpha(p.TextPrimary, 130));
    }

    public static ThemePalette GetPalette(AppTheme theme) => theme switch
    {
        AppTheme.CatppuccinMocha => new ThemePalette(
            WindowBg: Color.FromRgb(30, 30, 46), // official base (was mantle #181825 — one level too dark)
            SurfaceBg: Color.FromArgb(236, 30, 30, 46),
            SurfaceBorder: Color.FromArgb(100, 180, 190, 254),
            CardBg: Color.FromArgb(225, 36, 36, 54),
            ActiveCardBg: Color.FromArgb(235, 52, 46, 78),
            CanvasBg: Color.FromRgb(17, 17, 27), // official crust (was #141420 — not an official color)
            TextPrimary: Color.FromRgb(205, 214, 244),
            TextSecondary: Color.FromRgb(166, 173, 200),
            TextMuted: Color.FromRgb(127, 132, 156),
            Accent: Color.FromRgb(203, 166, 247),
            AccentText: Color.FromRgb(24, 24, 37),
            PillInactive: Color.FromArgb(45, 205, 214, 244),
            WindowBoxBg: Color.FromArgb(215, 49, 50, 68),
            WindowBoxBorder: Color.FromArgb(180, 203, 166, 247),
            PinnedBg: Color.FromArgb(205, 76, 68, 46),
            PinnedBorder: Color.FromArgb(225, 249, 226, 175),
            PinnedText: Color.FromRgb(249, 226, 175),
            ControlBg: Color.FromRgb(49, 50, 68),
            ControlBorder: Color.FromRgb(88, 91, 112),
            SecondaryButtonBg: Color.FromRgb(49, 50, 68)),

        AppTheme.CatppuccinLatte => new ThemePalette(
            WindowBg: Color.FromRgb(239, 241, 245),
            SurfaceBg: Color.FromArgb(242, 230, 233, 239),
            SurfaceBorder: Color.FromArgb(110, 150, 155, 175),
            CardBg: Color.FromArgb(235, 255, 255, 255),
            ActiveCardBg: Color.FromArgb(245, 228, 231, 252),
            CanvasBg: Color.FromRgb(220, 224, 232),
            TextPrimary: Color.FromRgb(76, 79, 105),
            TextSecondary: Color.FromRgb(108, 111, 133),
            TextMuted: Color.FromRgb(156, 160, 176),
            Accent: Color.FromRgb(114, 135, 253),
            AccentText: Color.FromRgb(255, 255, 255),
            PillInactive: Color.FromArgb(45, 76, 79, 105),
            WindowBoxBg: Color.FromArgb(235, 238, 240, 246),
            WindowBoxBorder: Color.FromArgb(175, 114, 135, 253),
            PinnedBg: Color.FromArgb(225, 254, 243, 199),
            PinnedBorder: Color.FromArgb(225, 223, 142, 29),
            PinnedText: Color.FromRgb(146, 96, 14),
            ControlBg: Color.FromRgb(255, 255, 255),
            ControlBorder: Color.FromRgb(188, 192, 204),
            SecondaryButtonBg: Color.FromRgb(230, 233, 239)),

        AppTheme.Nord => new ThemePalette(
            WindowBg: Color.FromRgb(46, 52, 64),
            SurfaceBg: Color.FromArgb(236, 42, 48, 59),
            SurfaceBorder: Color.FromArgb(100, 136, 192, 208),
            CardBg: Color.FromArgb(225, 59, 66, 82),
            ActiveCardBg: Color.FromArgb(235, 67, 76, 94),
            CanvasBg: Color.FromRgb(38, 43, 54),
            TextPrimary: Color.FromRgb(236, 239, 244),
            TextSecondary: Color.FromRgb(216, 222, 233),
            TextMuted: Color.FromRgb(143, 156, 179),
            Accent: Color.FromRgb(136, 192, 208),
            AccentText: Color.FromRgb(36, 41, 51),
            PillInactive: Color.FromArgb(45, 216, 222, 233),
            WindowBoxBg: Color.FromArgb(215, 67, 76, 94),
            WindowBoxBorder: Color.FromArgb(185, 136, 192, 208),
            PinnedBg: Color.FromArgb(205, 92, 82, 54),
            PinnedBorder: Color.FromArgb(225, 235, 203, 139),
            PinnedText: Color.FromRgb(235, 203, 139),
            ControlBg: Color.FromRgb(59, 66, 82),
            ControlBorder: Color.FromRgb(94, 129, 172),
            SecondaryButtonBg: Color.FromRgb(67, 76, 94)),

        AppTheme.Dracula => new ThemePalette(
            WindowBg: Color.FromRgb(40, 42, 54),
            SurfaceBg: Color.FromArgb(238, 34, 36, 48),
            SurfaceBorder: Color.FromArgb(110, 189, 147, 249),
            CardBg: Color.FromArgb(225, 45, 48, 63),
            ActiveCardBg: Color.FromArgb(235, 64, 56, 88),
            CanvasBg: Color.FromRgb(30, 31, 41),
            TextPrimary: Color.FromRgb(248, 248, 242),
            TextSecondary: Color.FromRgb(190, 196, 224),
            TextMuted: Color.FromRgb(98, 114, 164),
            Accent: Color.FromRgb(189, 147, 249),
            AccentText: Color.FromRgb(28, 30, 40),
            PillInactive: Color.FromArgb(48, 248, 248, 242),
            WindowBoxBg: Color.FromArgb(215, 68, 71, 90),
            WindowBoxBorder: Color.FromArgb(190, 255, 121, 198),
            PinnedBg: Color.FromArgb(205, 84, 78, 45),
            PinnedBorder: Color.FromArgb(225, 241, 250, 140),
            PinnedText: Color.FromRgb(241, 250, 140),
            ControlBg: Color.FromRgb(68, 71, 90),
            ControlBorder: Color.FromRgb(98, 114, 164),
            SecondaryButtonBg: Color.FromRgb(68, 71, 90)),

        AppTheme.RosePine => new ThemePalette(
            WindowBg: Color.FromRgb(25, 23, 36),
            SurfaceBg: Color.FromArgb(238, 31, 29, 46),
            SurfaceBorder: Color.FromArgb(110, 235, 188, 186),
            CardBg: Color.FromArgb(228, 38, 35, 58),
            ActiveCardBg: Color.FromArgb(238, 64, 50, 74),
            CanvasBg: Color.FromRgb(21, 19, 31),
            TextPrimary: Color.FromRgb(224, 222, 244),
            TextSecondary: Color.FromRgb(144, 140, 170),
            TextMuted: Color.FromRgb(110, 106, 134),
            Accent: Color.FromRgb(235, 188, 186),
            AccentText: Color.FromRgb(25, 23, 36),
            PillInactive: Color.FromArgb(44, 224, 222, 244),
            WindowBoxBg: Color.FromArgb(215, 48, 44, 72),
            WindowBoxBorder: Color.FromArgb(185, 196, 167, 231),
            PinnedBg: Color.FromArgb(210, 80, 65, 46),
            PinnedBorder: Color.FromArgb(225, 246, 193, 119),
            PinnedText: Color.FromRgb(246, 193, 119),
            ControlBg: Color.FromRgb(38, 35, 58),
            ControlBorder: Color.FromRgb(82, 79, 103),
            SecondaryButtonBg: Color.FromRgb(48, 44, 72)),

        AppTheme.GruvboxDark => new ThemePalette(
            WindowBg: Color.FromRgb(40, 40, 40),
            SurfaceBg: Color.FromArgb(238, 35, 35, 35),
            SurfaceBorder: Color.FromArgb(105, 215, 153, 33),
            CardBg: Color.FromArgb(225, 50, 48, 47),
            ActiveCardBg: Color.FromArgb(235, 74, 62, 46),
            CanvasBg: Color.FromRgb(29, 32, 33),
            TextPrimary: Color.FromRgb(235, 219, 178),
            TextSecondary: Color.FromRgb(189, 174, 147),
            TextMuted: Color.FromRgb(146, 131, 116),
            Accent: Color.FromRgb(254, 128, 25),
            AccentText: Color.FromRgb(29, 32, 33),
            PillInactive: Color.FromArgb(45, 235, 219, 178),
            WindowBoxBg: Color.FromArgb(215, 60, 56, 54),
            WindowBoxBorder: Color.FromArgb(190, 250, 189, 47),
            PinnedBg: Color.FromArgb(205, 78, 86, 40),
            PinnedBorder: Color.FromArgb(225, 184, 187, 38),
            PinnedText: Color.FromRgb(184, 187, 38),
            ControlBg: Color.FromRgb(60, 56, 54),
            ControlBorder: Color.FromRgb(124, 111, 100),
            SecondaryButtonBg: Color.FromRgb(60, 56, 54)),

        AppTheme.Everforest => new ThemePalette(
            WindowBg: Color.FromRgb(45, 53, 59), // official bg0 medium (was #232A2E = bg_dim, one level too dark)
            SurfaceBg: Color.FromArgb(238, 40, 48, 52),
            SurfaceBorder: Color.FromArgb(105, 167, 192, 128),
            CardBg: Color.FromArgb(226, 47, 56, 62),
            ActiveCardBg: Color.FromArgb(236, 58, 74, 66),
            CanvasBg: Color.FromRgb(35, 42, 46), // official bg_dim — demoted from window bg
            TextPrimary: Color.FromRgb(211, 198, 170),
            TextSecondary: Color.FromRgb(157, 169, 160),
            TextMuted: Color.FromRgb(133, 146, 137), // official grey1 (was #7A8478, not official)
            Accent: Color.FromRgb(167, 192, 128),
            AccentText: Color.FromRgb(30, 36, 40),
            PillInactive: Color.FromArgb(44, 211, 198, 170),
            WindowBoxBg: Color.FromArgb(215, 55, 66, 71),
            WindowBoxBorder: Color.FromArgb(185, 131, 192, 146),
            PinnedBg: Color.FromArgb(210, 82, 74, 48),
            PinnedBorder: Color.FromArgb(225, 219, 188, 127),
            PinnedText: Color.FromRgb(219, 188, 127),
            ControlBg: Color.FromRgb(52, 63, 68),
            ControlBorder: Color.FromRgb(86, 99, 95),
            SecondaryButtonBg: Color.FromRgb(55, 66, 71)),

        AppTheme.TokyoNight => new ThemePalette(
            WindowBg: Color.FromRgb(26, 27, 38),
            SurfaceBg: Color.FromArgb(238, 22, 22, 30),
            SurfaceBorder: Color.FromArgb(105, 122, 162, 247),
            CardBg: Color.FromArgb(225, 30, 32, 46), // official line-highlight #1E202E
            ActiveCardBg: Color.FromArgb(235, 41, 46, 78),
            CanvasBg: Color.FromRgb(22, 22, 30), // official bg_dark #16161E (sideBar/panel bg in tokyo-night-vscode)
            TextPrimary: Color.FromRgb(192, 202, 245),
            TextSecondary: Color.FromRgb(154, 165, 206),
            TextMuted: Color.FromRgb(86, 95, 137),
            Accent: Color.FromRgb(122, 162, 247),
            AccentText: Color.FromRgb(20, 22, 32),
            PillInactive: Color.FromArgb(45, 192, 202, 245),
            WindowBoxBg: Color.FromArgb(215, 41, 46, 66),
            WindowBoxBorder: Color.FromArgb(185, 125, 207, 255),
            PinnedBg: Color.FromArgb(205, 78, 68, 42),
            PinnedBorder: Color.FromArgb(225, 224, 175, 104),
            PinnedText: Color.FromRgb(224, 175, 104),
            ControlBg: Color.FromRgb(36, 40, 59),
            ControlBorder: Color.FromRgb(65, 72, 104),
            SecondaryButtonBg: Color.FromRgb(41, 46, 66)),

        AppTheme.OneDark => new ThemePalette(
            WindowBg: Color.FromRgb(40, 44, 52),
            SurfaceBg: Color.FromArgb(236, 33, 37, 43),
            SurfaceBorder: Color.FromArgb(100, 97, 175, 239),
            CardBg: Color.FromArgb(225, 48, 53, 62),
            ActiveCardBg: Color.FromArgb(235, 40, 52, 72),
            CanvasBg: Color.FromRgb(29, 32, 38),
            TextPrimary: Color.FromRgb(230, 233, 238),
            TextSecondary: Color.FromRgb(171, 178, 191),
            TextMuted: Color.FromRgb(92, 99, 112),
            Accent: Color.FromRgb(97, 175, 239),
            AccentText: Color.FromRgb(28, 32, 38),
            PillInactive: Color.FromArgb(45, 171, 178, 191),
            WindowBoxBg: Color.FromArgb(215, 58, 64, 74),
            WindowBoxBorder: Color.FromArgb(185, 97, 175, 239),
            PinnedBg: Color.FromArgb(205, 60, 74, 48),
            PinnedBorder: Color.FromArgb(225, 152, 195, 121),
            PinnedText: Color.FromRgb(152, 195, 121),
            ControlBg: Color.FromRgb(55, 61, 70),
            ControlBorder: Color.FromRgb(86, 99, 120),
            SecondaryButtonBg: Color.FromRgb(48, 53, 62)),

        AppTheme.GitHubDark => new ThemePalette(
            WindowBg: Color.FromRgb(22, 27, 34),
            SurfaceBg: Color.FromArgb(236, 20, 25, 31),
            SurfaceBorder: Color.FromArgb(160, 48, 54, 61),
            CardBg: Color.FromArgb(225, 28, 33, 40),
            ActiveCardBg: Color.FromArgb(235, 32, 42, 58),
            CanvasBg: Color.FromRgb(13, 17, 23),
            TextPrimary: Color.FromRgb(230, 237, 243),
            TextSecondary: Color.FromRgb(145, 152, 161),
            TextMuted: Color.FromRgb(110, 118, 129),
            Accent: Color.FromRgb(47, 129, 247),
            AccentText: Color.FromRgb(255, 255, 255),
            PillInactive: Color.FromArgb(45, 230, 237, 243),
            WindowBoxBg: Color.FromArgb(215, 33, 38, 45),
            WindowBoxBorder: Color.FromArgb(185, 47, 129, 247),
            PinnedBg: Color.FromArgb(205, 36, 54, 40),
            PinnedBorder: Color.FromArgb(225, 63, 185, 80),
            PinnedText: Color.FromRgb(63, 185, 80),
            ControlBg: Color.FromRgb(33, 38, 45),
            ControlBorder: Color.FromRgb(64, 72, 82),
            SecondaryButtonBg: Color.FromRgb(33, 38, 45)),

        AppTheme.SolarizedDark => new ThemePalette(
            WindowBg: Color.FromRgb(0, 43, 54),
            SurfaceBg: Color.FromArgb(236, 2, 36, 45),
            SurfaceBorder: Color.FromArgb(105, 38, 139, 210),
            CardBg: Color.FromArgb(225, 7, 54, 66),
            ActiveCardBg: Color.FromArgb(235, 12, 66, 78),
            CanvasBg: Color.FromRgb(0, 32, 40),
            TextPrimary: Color.FromRgb(214, 222, 220),
            TextSecondary: Color.FromRgb(147, 161, 161),
            TextMuted: Color.FromRgb(88, 110, 117),
            Accent: Color.FromRgb(181, 137, 0),
            AccentText: Color.FromRgb(0, 43, 54),
            PillInactive: Color.FromArgb(45, 147, 161, 161),
            WindowBoxBg: Color.FromArgb(215, 10, 60, 72),
            WindowBoxBorder: Color.FromArgb(190, 181, 137, 0),
            PinnedBg: Color.FromArgb(205, 74, 66, 20),
            PinnedBorder: Color.FromArgb(225, 133, 153, 0),
            PinnedText: Color.FromRgb(133, 153, 0),
            ControlBg: Color.FromRgb(7, 54, 66), // official base02 #073642
            ControlBorder: Color.FromRgb(68, 99, 110),
            SecondaryButtonBg: Color.FromRgb(7, 54, 66)),

        AppTheme.Kanagawa => new ThemePalette(
            WindowBg: Color.FromRgb(31, 31, 40),
            SurfaceBg: Color.FromArgb(236, 24, 24, 32),
            SurfaceBorder: Color.FromArgb(105, 126, 156, 216),
            CardBg: Color.FromArgb(225, 38, 38, 51),
            ActiveCardBg: Color.FromArgb(235, 44, 48, 66),
            CanvasBg: Color.FromRgb(22, 22, 29),
            TextPrimary: Color.FromRgb(220, 215, 186),
            TextSecondary: Color.FromRgb(200, 192, 147),
            TextMuted: Color.FromRgb(114, 113, 105),
            Accent: Color.FromRgb(126, 156, 216),
            AccentText: Color.FromRgb(31, 31, 40),
            PillInactive: Color.FromArgb(45, 220, 215, 186),
            WindowBoxBg: Color.FromArgb(215, 42, 42, 55),
            WindowBoxBorder: Color.FromArgb(185, 126, 156, 216),
            PinnedBg: Color.FromArgb(205, 70, 62, 34),
            PinnedBorder: Color.FromArgb(225, 255, 160, 102),
            PinnedText: Color.FromRgb(255, 160, 102),
            ControlBg: Color.FromRgb(42, 42, 55),
            ControlBorder: Color.FromRgb(84, 84, 109),
            SecondaryButtonBg: Color.FromRgb(42, 42, 55)),

        AppTheme.Synthwave84 => new ThemePalette(
            WindowBg: Color.FromRgb(38, 35, 53), // official editor bg #262335
            SurfaceBg: Color.FromArgb(236, 28, 22, 34),
            SurfaceBorder: Color.FromArgb(105, 255, 126, 219),
            CardBg: Color.FromArgb(225, 42, 34, 54),
            ActiveCardBg: Color.FromArgb(235, 56, 38, 74),
            CanvasBg: Color.FromRgb(24, 19, 30),
            TextPrimary: Color.FromRgb(243, 243, 243),
            TextSecondary: Color.FromRgb(198, 183, 212),
            TextMuted: Color.FromRgb(110, 95, 130),
            Accent: Color.FromRgb(255, 126, 219),
            AccentText: Color.FromRgb(34, 27, 42),
            PillInactive: Color.FromArgb(48, 243, 243, 243),
            WindowBoxBg: Color.FromArgb(215, 50, 40, 66),
            WindowBoxBorder: Color.FromArgb(190, 54, 249, 246),
            PinnedBg: Color.FromArgb(205, 60, 40, 30),
            PinnedBorder: Color.FromArgb(225, 54, 249, 246),
            PinnedText: Color.FromRgb(54, 249, 246),
            ControlBg: Color.FromRgb(46, 38, 60),
            ControlBorder: Color.FromRgb(122, 92, 204),
            SecondaryButtonBg: Color.FromRgb(46, 38, 60)),

        AppTheme.Monochrome => new ThemePalette(
            WindowBg: Color.FromRgb(15, 15, 17),
            SurfaceBg: Color.FromArgb(238, 12, 12, 14),
            SurfaceBorder: Color.FromArgb(95, 255, 255, 255),
            CardBg: Color.FromArgb(225, 24, 24, 27),
            ActiveCardBg: Color.FromArgb(235, 39, 39, 44),
            CanvasBg: Color.FromRgb(18, 18, 20),
            TextPrimary: Color.FromRgb(245, 245, 247),
            TextSecondary: Color.FromRgb(180, 180, 188),
            TextMuted: Color.FromRgb(115, 115, 124),
            Accent: Color.FromRgb(242, 242, 245),
            AccentText: Color.FromRgb(16, 16, 18),
            PillInactive: Color.FromArgb(42, 255, 255, 255),
            WindowBoxBg: Color.FromArgb(215, 44, 44, 50),
            WindowBoxBorder: Color.FromArgb(170, 210, 210, 220),
            PinnedBg: Color.FromArgb(210, 70, 70, 74),
            PinnedBorder: Color.FromArgb(230, 245, 245, 245),
            PinnedText: Color.FromRgb(255, 255, 255),
            ControlBg: Color.FromRgb(32, 32, 36),
            ControlBorder: Color.FromRgb(82, 82, 92),
            SecondaryButtonBg: Color.FromRgb(39, 39, 44)),

        AppTheme.Light => new ThemePalette(
            WindowBg: Color.FromRgb(244, 246, 250),
            SurfaceBg: Color.FromArgb(242, 248, 250, 253),
            SurfaceBorder: Color.FromArgb(110, 120, 136, 160),
            CardBg: Color.FromArgb(235, 255, 255, 255),
            ActiveCardBg: Color.FromArgb(245, 232, 241, 255),
            CanvasBg: Color.FromRgb(234, 238, 245),
            TextPrimary: Color.FromRgb(24, 30, 42),
            TextSecondary: Color.FromRgb(76, 88, 108),
            TextMuted: Color.FromRgb(126, 138, 158),
            Accent: Color.FromRgb(37, 99, 235),
            AccentText: Color.FromRgb(255, 255, 255),
            PillInactive: Color.FromArgb(30, 30, 45, 70),
            WindowBoxBg: Color.FromArgb(235, 255, 255, 255),
            WindowBoxBorder: Color.FromArgb(175, 59, 130, 246),
            PinnedBg: Color.FromArgb(225, 254, 243, 199),
            PinnedBorder: Color.FromArgb(225, 217, 119, 6),
            PinnedText: Color.FromRgb(146, 64, 14),
            ControlBg: Color.FromRgb(255, 255, 255),
            ControlBorder: Color.FromRgb(186, 196, 214),
            SecondaryButtonBg: Color.FromRgb(226, 232, 242)),

        AppTheme.Custom => BuildCustomPalette(),

        _ => new ThemePalette( // Midnight
            WindowBg: Color.FromRgb(16, 19, 26),
            SurfaceBg: Color.FromArgb(235, 18, 21, 29),
            SurfaceBorder: Color.FromArgb(88, 255, 255, 255),
            CardBg: Color.FromArgb(220, 24, 29, 40),
            ActiveCardBg: Color.FromArgb(235, 34, 46, 70),
            CanvasBg: Color.FromRgb(22, 26, 36),
            TextPrimary: Color.FromRgb(245, 247, 252),
            TextSecondary: Color.FromRgb(176, 186, 204),
            TextMuted: Color.FromRgb(108, 118, 136),
            Accent: Color.FromRgb(79, 140, 255),
            AccentText: Color.FromRgb(255, 255, 255),
            PillInactive: Color.FromArgb(42, 255, 255, 255),
            WindowBoxBg: Color.FromArgb(215, 44, 53, 72),
            WindowBoxBorder: Color.FromArgb(165, 120, 165, 255),
            PinnedBg: Color.FromArgb(205, 76, 66, 38),
            PinnedBorder: Color.FromArgb(220, 255, 200, 80),
            PinnedText: Color.FromRgb(255, 224, 130),
            ControlBg: Color.FromRgb(28, 33, 44),
            ControlBorder: Color.FromRgb(68, 80, 104),
            SecondaryButtonBg: Color.FromRgb(38, 44, 58))
    };
}
