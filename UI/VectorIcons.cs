using System.Windows;
using System.Windows.Media;
using WpfPath = System.Windows.Shapes.Path;

namespace Workspaces.UI;

public static class VectorIcons
{
    public const string Sliders = "M 3 5 H 13 M 3 10 H 13 M 3 15 H 13 M 6 3 V 7 M 11 8 V 12 M 7 13 V 17";
    public const string Palette = "M 10 2 A 8 8 0 1 0 10 18 C 11.4 18 12 17 12 16 C 12 15.3 11.7 14.8 11.7 14.3 C 11.7 13.4 12.4 12.8 13.3 12.8 H 15 A 3 3 0 0 0 18 9.8 C 18 5.4 14.4 2 10 2 Z";
    public const string Sparkles = "M 10 2 L 11.7 7.3 L 17 9 L 11.7 10.7 L 10 16 L 8.3 10.7 L 3 9 L 8.3 7.3 Z M 15.5 13 L 16.3 15.2 L 18.5 16 L 16.3 16.8 L 15.5 19 L 14.7 16.8 L 12.5 16 L 14.7 15.2 Z";
    public const string Dock = "M 2 4 A 2 2 0 0 1 4 2 H 16 A 2 2 0 0 1 18 4 V 16 A 2 2 0 0 1 16 18 H 4 A 2 2 0 0 1 2 16 Z M 2 13 H 18 M 6 15.5 H 14";
    public const string Monitors = "M 2 4 A 1.5 1.5 0 0 1 3.5 2.5 H 11.5 A 1.5 1.5 0 0 1 13 4 V 10.5 A 1.5 1.5 0 0 1 11.5 12 H 3.5 A 1.5 1.5 0 0 1 2 10.5 Z M 7.5 12 V 15 M 5 15 H 10 M 15 5 H 17.5 A 1 1 0 0 1 18.5 6 V 16 A 1 1 0 0 1 17.5 17 H 15 A 1 1 0 0 1 14 16 V 6 A 1 1 0 0 1 15 5 Z";
    public const string Keyboard = "M 2 5 A 2 2 0 0 1 4 3 H 16 A 2 2 0 0 1 18 5 V 14 A 2 2 0 0 1 16 16 H 4 A 2 2 0 0 1 2 14 Z M 5 7 H 6 M 8.5 7 H 9.5 M 12 7 H 13 M 15 7 H 15.5 M 5 10 H 6 M 8.5 10 H 9.5 M 12 10 H 13 M 6 13 H 14";
    public const string Pin = "M 11.5 3 L 17 8.5 L 14 10.5 L 14 14 L 11 11 L 6 16 L 4 14 L 9 9 L 6 6 L 9.5 6 Z";
    public const string GridOverview = "M 3 3 H 8.5 V 8.5 H 3 Z M 11.5 3 H 17 V 8.5 H 11.5 Z M 3 11.5 H 8.5 V 17 H 3 Z M 11.5 11.5 H 17 V 17 H 11.5 Z";
    public const string SlideH = "M 3 5 H 17 V 15 H 3 Z M 10 5 V 15 M 6 10 H 8 M 12 10 H 14";
    public const string SlideV = "M 4 3 H 16 V 17 H 4 Z M 4 10 H 16 M 10 6 V 8 M 10 12 V 14";
    public const string ZoomOut = "M 4 4 H 16 V 16 H 4 Z M 7 7 H 13 V 13 H 7 Z";
    public const string Fade = "M 3 5 H 11 V 15 H 3 Z M 9 5 H 17 V 15 H 9 Z";
    public const string Instant = "M 11 2 L 5 11 H 10 L 9 18 L 15 9 H 10 Z";
    public const string Parallax = "M 3 6 H 13 V 16 H 3 Z M 7 3 H 17 V 13 H 13";
    public const string Deck = "M 2 5 H 14 V 15 H 2 Z M 6 3 H 18 V 13";
    public const string Wipe = "M 3 4 H 17 V 16 H 3 Z M 11 4 V 16 M 11 10 H 15 M 13 8 L 15 10 L 13 12";
    public const string Spring = "M 3 10 C 5 4 7 4 9 10 C 11 16 13 16 15 10 L 17 10";
    public const string Minimize = "M 4 10 H 16";
    public const string Maximize = "M 4.5 4.5 H 15.5 V 15.5 H 4.5 Z";
    public const string Restore = "M 6.5 6.5 V 3.5 H 16.5 V 13.5 H 13.5 M 3.5 6.5 H 13.5 V 16.5 H 3.5 Z";
    public const string Close = "M 5 5 L 15 15 M 15 5 L 5 15";
    public const string FileCode = "M 5 2 H 12 L 16 6 V 18 H 5 Z M 12 2 V 6 H 16 M 8 11 L 6.5 12.5 L 8 14 M 12 11 L 13.5 12.5 L 12 14";
    public const string RotateCcw = "M 4 10 A 6 6 0 1 0 6 5.3 M 4 4 V 8 H 8";
    public const string Check = "M 4 10.5 L 8 14.5 L 16 6";
    public const string Download = "M 10 3 V 13 M 6 9.5 L 10 13.5 L 14 9.5 M 4 16.5 H 16";
    public const string Refresh = "M 16 10 A 6 6 0 1 1 14 5.3 M 16 3.5 V 7.5 H 12";
    public const string ExternalLink = "M 11 4 H 16 V 9 M 16 4 L 9 11 M 14 12 V 16 H 4 V 6 H 8";
    public const string Scratchpad = "M 3 5 A 2 2 0 0 1 5 3 H 15 A 2 2 0 0 1 17 5 V 15 A 2 2 0 0 1 15 17 H 5 A 2 2 0 0 1 3 15 Z M 6 7 H 14 V 13 H 6 Z";
    public const string EdgePeek = "M 3 4 A 1.5 1.5 0 0 1 4.5 2.5 H 15.5 A 1.5 1.5 0 0 1 17 4 V 16 A 1.5 1.5 0 0 1 15.5 17.5 H 4.5 A 1.5 1.5 0 0 1 3 16 Z M 11.5 2.5 V 17.5 M 8.5 8 L 6.5 10 L 8.5 12";

    public static WpfPath Create(string pathData, Brush stroke, double size = 15, double strokeThickness = 1.65)
    {
        return new WpfPath
        {
            Data = Geometry.Parse(pathData),
            Stroke = stroke,
            StrokeThickness = strokeThickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
    }
}
