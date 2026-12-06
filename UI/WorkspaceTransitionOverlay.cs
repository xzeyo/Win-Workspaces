using Drawing = System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Workspaces.Core;

namespace Workspaces.UI;

public sealed class WorkspaceTransitionOverlay : Window
{
    private readonly MonitorState _monitor;
    private readonly Image _snapshotImage;
    private readonly TranslateTransform _slideTransform;
    private readonly ScaleTransform _scaleTransform;

    private WorkspaceTransitionOverlay(MonitorState monitor, BitmapSource snapshot)
    {
        _monitor = monitor;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;

        double scale = monitor.DpiScale > 0 ? monitor.DpiScale : 1.0;
        Left = monitor.WorkArea.Left / scale;
        Top = monitor.WorkArea.Top / scale;
        Width = monitor.WorkArea.Width / scale;
        Height = monitor.WorkArea.Height / scale;

        _scaleTransform = new ScaleTransform(1.0, 1.0);
        _slideTransform = new TranslateTransform(0, 0);

        var group = new TransformGroup();
        group.Children.Add(_scaleTransform);
        group.Children.Add(_slideTransform);

        _snapshotImage = new Image
        {
            Source = snapshot,
            Stretch = Stretch.Fill,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = group
        };

        Content = new Grid
        {
            ClipToBounds = true,
            Children = { _snapshotImage }
        };

        SourceInitialized += (_, _) => MakeClickThrough();
    }

    public static WorkspaceTransitionOverlay? CaptureAndShow(MonitorState monitor)
    {
        int w = monitor.WorkArea.Width;
        int h = monitor.WorkArea.Height;
        if (w <= 0 || h <= 0)
            return null;

        try
        {
            using var bmp = new Drawing.Bitmap(w, h, Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Drawing.Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(monitor.WorkArea.Left, monitor.WorkArea.Top, 0, 0, new Drawing.Size(w, h), Drawing.CopyPixelOperation.SourceCopy);
            }

            IntPtr hBitmap = bmp.GetHbitmap();
            try
            {
                var source = Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap,
                    IntPtr.Zero,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();

                var overlay = new WorkspaceTransitionOverlay(monitor, source);
                overlay.Show();
                return overlay;
            }
            finally
            {
                NativeMethods.DeleteObject(hBitmap);
            }
        }
        catch
        {
            return null;
        }
    }

    public void PlayAndClose(SwitchAnimationStyle style, int durationMs, int direction)
    {
        var duration = TimeSpan.FromMilliseconds(Math.Clamp(durationMs, 60, 600));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        bool isPortrait = _monitor.Bounds.Height > _monitor.Bounds.Width;
        var effectiveStyle = style == SwitchAnimationStyle.SlideAuto
            ? (isPortrait ? SwitchAnimationStyle.SlideVertical : SwitchAnimationStyle.Slide)
            : style;

        switch (effectiveStyle)
        {
            case SwitchAnimationStyle.Slide:
            {
                double targetX = direction >= 0 ? -Width : Width;
                var slide = new DoubleAnimation(0, targetX, duration) { EasingFunction = ease };
                var fade = new DoubleAnimation(1.0, 0.12, duration) { EasingFunction = ease };
                slide.Completed += (_, _) => Close();

                _slideTransform.BeginAnimation(TranslateTransform.XProperty, slide);
                BeginAnimation(OpacityProperty, fade);
                break;
            }
            case SwitchAnimationStyle.SlideVertical:
            {
                double targetY = direction >= 0 ? -Height : Height;
                var slide = new DoubleAnimation(0, targetY, duration) { EasingFunction = ease };
                var fade = new DoubleAnimation(1.0, 0.12, duration) { EasingFunction = ease };
                slide.Completed += (_, _) => Close();

                _slideTransform.BeginAnimation(TranslateTransform.YProperty, slide);
                BeginAnimation(OpacityProperty, fade);
                break;
            }
            case SwitchAnimationStyle.Zoom:
            {
                var scaleAnim = new DoubleAnimation(1.0, 0.92, duration) { EasingFunction = ease };
                var fade = new DoubleAnimation(1.0, 0.0, duration) { EasingFunction = ease };
                fade.Completed += (_, _) => Close();

                _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
                _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
                BeginAnimation(OpacityProperty, fade);
                break;
            }
            case SwitchAnimationStyle.SlideZoom:
            {
                var scaleAnim = new DoubleAnimation(1.0, 0.94, duration) { EasingFunction = ease };
                var fade = new DoubleAnimation(1.0, 0.0, duration) { EasingFunction = ease };

                if (isPortrait)
                {
                    double targetY = direction >= 0 ? -Height * 0.35 : Height * 0.35;
                    var slide = new DoubleAnimation(0, targetY, duration) { EasingFunction = ease };
                    _slideTransform.BeginAnimation(TranslateTransform.YProperty, slide);
                }
                else
                {
                    double targetX = direction >= 0 ? -Width * 0.35 : Width * 0.35;
                    var slide = new DoubleAnimation(0, targetX, duration) { EasingFunction = ease };
                    _slideTransform.BeginAnimation(TranslateTransform.XProperty, slide);
                }

                fade.Completed += (_, _) => Close();
                _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
                _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
                BeginAnimation(OpacityProperty, fade);
                break;
            }
            default: // Fade
            {
                var fade = new DoubleAnimation(1.0, 0.0, duration) { EasingFunction = ease };
                fade.Completed += (_, _) => Close();
                BeginAnimation(OpacityProperty, fade);
                break;
            }
        }
    }

    private void MakeClickThrough()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        long exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)exStyle);
    }
}
