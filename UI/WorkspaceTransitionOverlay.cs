using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Workspaces.Core;

namespace Workspaces.UI;

/// <summary>
/// Reusable, opaque, hardware-accelerated DirectX transition surface per monitor.
/// Eliminates software layered-window (UpdateLayeredWindow) readback bottlenecks by
/// capturing both outgoing and incoming workspace frames via fast Win32 BitBlt and
/// animating them together at native monitor VSync via CompositionTarget.Rendering.
/// </summary>
public sealed class WorkspaceTransitionOverlay : Window
{
    private readonly Grid _rootGrid;
    private readonly Image _outgoingImage;
    private readonly Border _outgoingDimmer;
    private readonly Image _incomingImage;
    private readonly Border _incomingEdgeShadow;

    private readonly TranslateTransform _outTranslate = new();
    private readonly ScaleTransform _outScale = new(1, 1);
    private readonly TranslateTransform _inTranslate = new();
    private readonly ScaleTransform _inScale = new(1, 1);
    private readonly RectangleGeometry _inClip = new();

    private MonitorState? _monitor;
    private IntPtr _hwnd;
    private bool _excludeFromCaptureSupported;
    private int _generation;

    // Active VSync animation state
    private bool _animating;
    private long _startTimestamp;
    private double _durationMs;
    private int _direction;
    private SwitchAnimationStyle _activeStyle;
    private bool _isPortrait;

    public WorkspaceTransitionOverlay()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = false; // Crucial: keeps full Direct3D GPU hardware acceleration
        Background = Brushes.Black;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var outGroup = new TransformGroup();
        outGroup.Children.Add(_outScale);
        outGroup.Children.Add(_outTranslate);

        var inGroup = new TransformGroup();
        inGroup.Children.Add(_inScale);
        inGroup.Children.Add(_inTranslate);

        _outgoingImage = new Image
        {
            Stretch = Stretch.Fill,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = outGroup
        };
        RenderOptions.SetBitmapScalingMode(_outgoingImage, BitmapScalingMode.LowQuality);

        _outgoingDimmer = new Border
        {
            Background = Brushes.Black,
            Opacity = 0,
            IsHitTestVisible = false
        };

        _incomingImage = new Image
        {
            Stretch = Stretch.Fill,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = inGroup,
            Opacity = 0
        };
        RenderOptions.SetBitmapScalingMode(_incomingImage, BitmapScalingMode.LowQuality);

        _incomingEdgeShadow = new Border
        {
            Width = 28,
            HorizontalAlignment = HorizontalAlignment.Left,
            IsHitTestVisible = false,
            Opacity = 0
        };

        _rootGrid = new Grid
        {
            ClipToBounds = true,
            Background = Brushes.Black
        };
        _rootGrid.Children.Add(_outgoingImage);
        _rootGrid.Children.Add(_outgoingDimmer);
        _rootGrid.Children.Add(_incomingImage);
        _rootGrid.Children.Add(_incomingEdgeShadow);

        Content = _rootGrid;

        SourceInitialized += (_, _) => InitializeNativeStyles();
    }

    private void InitializeNativeStyles()
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == IntPtr.Zero) return;

        long exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)exStyle);

        if (Environment.OSVersion.Version.Build >= 19041)
        {
            _excludeFromCaptureSupported = NativeMethods.SetWindowDisplayAffinity(_hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
        }
    }

    public bool PrepareBeforeSwitch(MonitorState monitor)
    {
        StopAnimation(clearSources: false);
        _generation++;
        _monitor = monitor;

        var outgoing = CaptureWorkArea(monitor);
        if (outgoing is null)
            return false;

        ResetTransforms();
        _outgoingImage.Source = outgoing;
        _outgoingImage.Opacity = 1.0;
        _outgoingDimmer.Opacity = 0.0;
        _incomingImage.Source = null;
        _incomingImage.Opacity = 0.0;
        _incomingImage.Clip = null;
        _incomingEdgeShadow.Opacity = 0.0;

        PositionToMonitor(monitor);

        if (!IsVisible)
            Show();

        // Ensure pixel-exact placement on mixed-DPI and negative-coordinate displays
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                monitor.WorkArea.Left,
                monitor.WorkArea.Top,
                monitor.WorkArea.Width,
                monitor.WorkArea.Height,
                NativeMethods.SWP_NOACTIVATE);
        }

        return true;
    }

    public async void BeginTransitionAsync(SwitchAnimationStyle style, int durationMs, int direction)
    {
        int gen = _generation;
        var monitor = _monitor;
        if (monitor is null || !IsVisible)
            return;

        try
        {
            // Yield ~1-2 VSync frames so newly shown windows finish painting behind the excluded overlay
            await Task.Delay(24);
            if (gen != _generation || !IsVisible)
                return;

            try { NativeMethods.DwmFlush(); } catch { }

            if (gen != _generation || !IsVisible)
                return;

            BitmapSource? incoming;
            if (_excludeFromCaptureSupported)
            {
                incoming = CaptureWorkArea(monitor);
            }
            else
            {
                Hide();
                await Task.Delay(16);
                if (gen != _generation) return;
                incoming = CaptureWorkArea(monitor);
                if (gen != _generation) return;
                Show();
                if (_hwnd != IntPtr.Zero)
                {
                    NativeMethods.SetWindowPos(
                        _hwnd,
                        NativeMethods.HWND_TOPMOST,
                        monitor.WorkArea.Left,
                        monitor.WorkArea.Top,
                        monitor.WorkArea.Width,
                        monitor.WorkArea.Height,
                        NativeMethods.SWP_NOACTIVATE);
                }
            }

            if (gen != _generation || incoming is null)
            {
                Cancel();
                return;
            }

            _incomingImage.Source = incoming;
            _incomingImage.Opacity = 1.0;
            _isPortrait = monitor.Bounds.Height > monitor.Bounds.Width;

            _activeStyle = style == SwitchAnimationStyle.SlideAuto
                ? (_isPortrait ? SwitchAnimationStyle.SlideVertical : SwitchAnimationStyle.Slide)
                : style;

            _durationMs = Math.Clamp(durationMs, 60, 600);
            _direction = direction >= 0 ? 1 : -1;

            ConfigureInitialFrame();

            _startTimestamp = Stopwatch.GetTimestamp();
            _animating = true;
            CompositionTarget.Rendering += OnRenderFrame;
        }
        catch
        {
            Cancel();
        }
    }

    public void Cancel()
    {
        _generation++;
        StopAnimation(clearSources: true);
        if (IsVisible)
            Hide();
    }

    private void PositionToMonitor(MonitorState monitor)
    {
        double scale = monitor.DpiScale > 0 ? monitor.DpiScale : 1.0;
        Left = monitor.WorkArea.Left / scale;
        Top = monitor.WorkArea.Top / scale;
        Width = monitor.WorkArea.Width / scale;
        Height = monitor.WorkArea.Height / scale;
    }

    private void ResetTransforms()
    {
        _outTranslate.X = 0;
        _outTranslate.Y = 0;
        _outScale.ScaleX = 1.0;
        _outScale.ScaleY = 1.0;
        _inTranslate.X = 0;
        _inTranslate.Y = 0;
        _inScale.ScaleX = 1.0;
        _inScale.ScaleY = 1.0;
    }

    private void ConfigureInitialFrame()
    {
        ResetTransforms();
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Height;
        _incomingImage.Clip = null;
        _incomingEdgeShadow.Opacity = 0;

        if (_activeStyle is SwitchAnimationStyle.Parallax or SwitchAnimationStyle.Deck)
        {
            _incomingEdgeShadow.Background = _direction >= 0
                ? new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(145, 0, 0, 0), new Point(0, 0.5), new Point(1, 0.5))
                : new LinearGradientBrush(Color.FromArgb(145, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), new Point(0, 0.5), new Point(1, 0.5));
            _incomingEdgeShadow.Opacity = 1.0;
        }

        if (_activeStyle == SwitchAnimationStyle.Wipe)
        {
            _inClip.Rect = new Rect(0, 0, 0, h);
            _incomingImage.Clip = _inClip;
        }

        ApplyFrame(0.0, w, h);
    }

    private void OnRenderFrame(object? sender, EventArgs e)
    {
        if (!_animating)
            return;

        double elapsedMs = (Stopwatch.GetTimestamp() - _startTimestamp) * 1000.0 / Stopwatch.Frequency;
        double t = Math.Clamp(elapsedMs / _durationMs, 0.0, 1.0);

        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Height;

        ApplyFrame(t, w, h);

        if (t >= 1.0)
        {
            StopAnimation(clearSources: true);
            Hide();
        }
    }

    private void ApplyFrame(double t, double w, double h)
    {
        double ease = EaseOutQuart(t);

        switch (_activeStyle)
        {
            case SwitchAnimationStyle.Slide:
            {
                double offset = ease * w * _direction;
                _outTranslate.X = -offset;
                _inTranslate.X = (_direction * w) - offset;
                _outgoingImage.Opacity = 1.0;
                _incomingImage.Opacity = 1.0;
                break;
            }
            case SwitchAnimationStyle.SlideVertical:
            {
                double offset = ease * h * _direction;
                _outTranslate.Y = -offset;
                _inTranslate.Y = (_direction * h) - offset;
                _outgoingImage.Opacity = 1.0;
                _incomingImage.Opacity = 1.0;
                break;
            }
            case SwitchAnimationStyle.Parallax:
            {
                // Outgoing drifts slowly (32%) and dims while incoming glides cleanly over it
                double inX = (_direction * w) * (1.0 - ease);
                _outTranslate.X = -_direction * w * 0.32 * ease;
                _outgoingDimmer.Opacity = 0.45 * ease;
                _inTranslate.X = inX;
                _incomingImage.Opacity = 1.0;
                _incomingEdgeShadow.RenderTransform = new TranslateTransform(_direction >= 0 ? inX - 28 : inX + w, 0);
                _incomingEdgeShadow.Opacity = 1.0 - (t * 0.7);
                break;
            }
            case SwitchAnimationStyle.Deck:
            {
                // Card-deck depth: outgoing recedes slightly (1.0 -> 0.91) while incoming sweeps across
                double s = 1.0 - (0.09 * ease);
                _outScale.ScaleX = s;
                _outScale.ScaleY = s;
                _outgoingDimmer.Opacity = 0.5 * ease;

                double inX = (_direction * w) * (1.0 - ease);
                _inTranslate.X = inX;
                _incomingImage.Opacity = 1.0;
                _incomingEdgeShadow.RenderTransform = new TranslateTransform(_direction >= 0 ? inX - 28 : inX + w, 0);
                _incomingEdgeShadow.Opacity = 1.0 - (t * 0.7);
                break;
            }
            case SwitchAnimationStyle.Wipe:
            {
                double revealW = Math.Max(0, w * ease);
                double clipX = _direction >= 0 ? (w - revealW) : 0;
                _inClip.Rect = new Rect(clipX, 0, revealW, h);
                _outgoingDimmer.Opacity = 0.18 * ease;
                _incomingImage.Opacity = 1.0;
                break;
            }
            case SwitchAnimationStyle.Spring:
            {
                double sp = EaseOutBackSubtle(t);
                if (_isPortrait)
                {
                    double offset = sp * h * _direction;
                    _outTranslate.Y = -offset;
                    _inTranslate.Y = (_direction * h) - offset;
                }
                else
                {
                    double offset = sp * w * _direction;
                    _outTranslate.X = -offset;
                    _inTranslate.X = (_direction * w) - offset;
                }
                _outgoingImage.Opacity = 1.0;
                _incomingImage.Opacity = 1.0;
                break;
            }
            case SwitchAnimationStyle.Zoom:
            {
                double outS = 1.0 - (0.06 * ease);
                double inS = 1.06 - (0.06 * ease);
                _outScale.ScaleX = outS;
                _outScale.ScaleY = outS;
                _outgoingImage.Opacity = 1.0 - ease;

                _inScale.ScaleX = inS;
                _inScale.ScaleY = inS;
                _incomingImage.Opacity = ease;
                break;
            }
            case SwitchAnimationStyle.SlideZoom:
            {
                // Both panels gently dip to 0.94 mid-flight and settle back to 1.0
                double dip = Math.Sin(t * Math.PI) * 0.065;
                double s = 1.0 - dip;
                _outScale.ScaleX = s;
                _outScale.ScaleY = s;
                _inScale.ScaleX = s;
                _inScale.ScaleY = s;

                double smooth = EaseInOutCubic(t);
                if (_isPortrait)
                {
                    double offset = smooth * h * _direction;
                    _outTranslate.Y = -offset;
                    _inTranslate.Y = (_direction * h) - offset;
                }
                else
                {
                    double offset = smooth * w * _direction;
                    _outTranslate.X = -offset;
                    _inTranslate.X = (_direction * w) - offset;
                }
                _outgoingImage.Opacity = 1.0;
                _incomingImage.Opacity = 1.0;
                break;
            }
            default: // Fade
            {
                _outgoingImage.Opacity = 1.0;
                _incomingImage.Opacity = EaseInOutCubic(t);
                break;
            }
        }
    }

    private void StopAnimation(bool clearSources)
    {
        if (_animating)
        {
            _animating = false;
            CompositionTarget.Rendering -= OnRenderFrame;
        }

        if (clearSources)
        {
            _outgoingImage.Source = null;
            _incomingImage.Source = null;
            _incomingImage.Clip = null;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        StopAnimation(clearSources: true);
        base.OnClosed(e);
    }

    private static double EaseOutQuart(double t)
    {
        double u = 1.0 - t;
        return 1.0 - (u * u * u * u);
    }

    private static double EaseInOutCubic(double t) =>
        t < 0.5 ? 4.0 * t * t * t : 1.0 - Math.Pow(-2.0 * t + 2.0, 3) / 2.0;

    private static double EaseOutBackSubtle(double t)
    {
        const double c1 = 0.85;
        const double c3 = c1 + 1.0;
        double u = t - 1.0;
        return 1.0 + c3 * u * u * u + c1 * u * u;
    }

    private static BitmapSource? CaptureWorkArea(MonitorState monitor)
    {
        int w = monitor.WorkArea.Width;
        int h = monitor.WorkArea.Height;
        if (w <= 0 || h <= 0)
            return null;

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
            return null;

        IntPtr memDc = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldObj = IntPtr.Zero;

        try
        {
            memDc = NativeMethods.CreateCompatibleDC(screenDc);
            hBitmap = NativeMethods.CreateCompatibleBitmap(screenDc, w, h);
            if (memDc == IntPtr.Zero || hBitmap == IntPtr.Zero)
                return null;

            oldObj = NativeMethods.SelectObject(memDc, hBitmap);
            if (!NativeMethods.BitBlt(memDc, 0, 0, w, h, screenDc, monitor.WorkArea.Left, monitor.WorkArea.Top, NativeMethods.SRCCOPY))
                return null;

            NativeMethods.SelectObject(memDc, oldObj);
            oldObj = IntPtr.Zero;

            var source = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (oldObj != IntPtr.Zero && memDc != IntPtr.Zero)
                NativeMethods.SelectObject(memDc, oldObj);
            if (hBitmap != IntPtr.Zero)
                NativeMethods.DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero)
                NativeMethods.DeleteDC(memDc);
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}
