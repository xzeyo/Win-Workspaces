using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Workspaces.Core;

namespace Workspaces.UI;

public sealed class ModernTrayMenuRenderer : ToolStripProfessionalRenderer
{
    private readonly Color _bg;
    private readonly Color _border;
    private readonly Color _hover;
    private readonly Color _text;
    private readonly Color _muted;
    private readonly Color _accent;

    // Windows 11 can round popup corners through DWM; older builds keep square edges.
    private static readonly bool IsWin11 = Environment.OSVersion.Version.Build >= 22000;

    /// <summary>Asks DWM to round the corners of the menu's popup window (Windows 11+).</summary>
    public static void ApplyRoundedCorners(IntPtr hwnd)
    {
        if (!IsWin11 || hwnd == IntPtr.Zero)
            return;

        try
        {
            int corner = NativeMethods.DWMWCP_ROUND;
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
        }
        catch
        {
            // Cosmetic only.
        }
    }

    public ModernTrayMenuRenderer(ThemePalette palette)
        : base(new FlatColorTable(ToDrawing(palette.WindowBg), ToDrawing(palette.SurfaceBorder)))
    {
        _bg = ToDrawing(palette.WindowBg);
        _border = Color.FromArgb(95, palette.SurfaceBorder.R, palette.SurfaceBorder.G, palette.SurfaceBorder.B);
        _hover = Color.FromArgb(48, palette.Accent.R, palette.Accent.G, palette.Accent.B);
        _text = ToDrawing(palette.TextPrimary);
        _muted = ToDrawing(palette.TextSecondary);
        _accent = ToDrawing(palette.Accent);
        RoundedEdges = true;
    }

    private static Color ToDrawing(System.Windows.Media.Color c) => Color.FromArgb(255, c.R, c.G, c.B);

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(_bg);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(_border, 1);
        var r = new Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
        if (IsWin11)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = RoundedRect(r, 8);
            e.Graphics.DrawPath(pen, path);
        }
        else
        {
            e.Graphics.DrawRectangle(pen, r);
        }
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Enabled) return;

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (e.Item.Selected)
        {
            var rect = new Rectangle(4, 1, e.Item.Bounds.Width - 8, e.Item.Bounds.Height - 2);
            using var path = RoundedRect(rect, 6);
            using var brush = new SolidBrush(_hover);
            e.Graphics.FillPath(brush, path);
        }
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? _text : _accent;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var pen = new Pen(Color.FromArgb(55, _muted.R, _muted.G, _muted.B), 1);
        e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        // Suppress legacy Win7 image margin strip
    }

    private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private sealed class FlatColorTable(Color bg, Color border) : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => bg;
        public override Color MenuBorder => border;
        public override Color ImageMarginGradientBegin => bg;
        public override Color ImageMarginGradientMiddle => bg;
        public override Color ImageMarginGradientEnd => bg;
    }
}
