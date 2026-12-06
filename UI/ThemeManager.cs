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
    public static void ApplyToApplicationResources(AppTheme theme)
    {
        var app = Application.Current;
        if (app is null) return;

        var p = GetPalette(theme);
        bool isLight = theme == AppTheme.Light;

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
            WindowBg: Color.FromRgb(24, 24, 37),
            SurfaceBg: Color.FromArgb(236, 30, 30, 46),
            SurfaceBorder: Color.FromArgb(100, 180, 190, 254),
            CardBg: Color.FromArgb(225, 36, 36, 54),
            ActiveCardBg: Color.FromArgb(235, 52, 46, 78),
            CanvasBg: Color.FromRgb(20, 20, 32),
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
            WindowBg: Color.FromRgb(35, 42, 46),
            SurfaceBg: Color.FromArgb(238, 40, 48, 52),
            SurfaceBorder: Color.FromArgb(105, 167, 192, 128),
            CardBg: Color.FromArgb(226, 47, 56, 62),
            ActiveCardBg: Color.FromArgb(236, 58, 74, 66),
            CanvasBg: Color.FromRgb(30, 36, 40),
            TextPrimary: Color.FromRgb(211, 198, 170),
            TextSecondary: Color.FromRgb(157, 169, 160),
            TextMuted: Color.FromRgb(122, 132, 120),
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
            CardBg: Color.FromArgb(225, 31, 35, 53),
            ActiveCardBg: Color.FromArgb(235, 41, 46, 78),
            CanvasBg: Color.FromRgb(20, 21, 30),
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
