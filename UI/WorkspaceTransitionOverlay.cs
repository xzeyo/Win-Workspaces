using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Workspaces.Core;

namespace Workspaces.UI;

/// <summary>
/// Reusable, opaque, hardware-accelerated Direct3D transition surface per monitor.
/// - Reuses a cached top-down 32bpp DIBSection + two persistent Bgr32 WriteableBitmaps
///   (zero per-switch LOH / GPU texture reallocations and zero GC pauses mid-animation).
/// - Disables DWM open/close transitions and rounded corners on the overlay itself.
/// - Uses a 1-frame GPU texture upload warmup tick before starting the clock, and
///   phase-locks frame progress to DWM's exact VSync timestamp (RenderingEventArgs.RenderingTime)
///   with duplicate-tick deduplication for silky-smooth motion at 60/120/144/165Hz+.
/// </summary>
public sealed class WorkspaceTransitionOverlay : Window
{
    private enum AnimPhase
    {
        Idle,
        WarmupFrame,
        Running,
        FinishPendingHide
    }

    private readonly Grid _rootGrid;
    private readonly Image _outgoingImage;
    private readonly Border _outgoingDimmer;
    private readonly Image _incomingImage;
    private readonly Border _incomingEdgeShadow;

    private readonly TranslateTransform _outTranslate = new();
    private readonly ScaleTransform _outScale = new(1, 1);
    private readonly TranslateTransform _inTranslate = new();
    private readonly ScaleTransform _inScale = new(1, 1);
    private readonly TranslateTransform _shadowTranslate = new();
    private readonly RectangleGeometry _inClip = new();

    private readonly LinearGradientBrush _shadowLeftToRight;
    private readonly LinearGradientBrush _shadowRightToLeft;
    private readonly LinearGradientBrush _shadowTopToBottom;
    private readonly LinearGradientBrush _shadowBottomToTop;

    // Reusable zero-allocation capture buffers per monitor geometry
    private IntPtr _memDc;
    private IntPtr _dibBitmap;
    private IntPtr _dibBits;
    private IntPtr _oldBitmap;
    private int _cachedW;
    private int _cachedH;
    private double _cachedDpiScale;
    private WriteableBitmap? _outgoingBitmap;
    private WriteableBitmap? _incomingBitmap;

    private MonitorState? _monitor;
    private IntPtr _hwnd;
    private bool _excludeFromCaptureSupported;
    private int _generation;

    // Active VSync animation state
    private AnimPhase _phase = AnimPhase.Idle;
    private TimeSpan _startRenderTime;
    private TimeSpan _lastRenderTime = TimeSpan.MinValue;
    private long _startTimestamp;
    private double _durationMs;
    private int _direction;
    private SwitchAnimationStyle _activeStyle;
    private bool _isPortrait;

    public WorkspaceTransitionOverlay()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = false; // Full Direct3D GPU hardware acceleration
        Background = Brushes.Black;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = false;
        SnapsToDevicePixels = false;

        _shadowLeftToRight = MakeFrozenGradient(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(145, 0, 0, 0), new Point(0, 0.5), new Point(1, 0.5));
        _shadowRightToLeft = MakeFrozenGradient(Color.FromArgb(145, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), new Point(0, 0.5), new Point(1, 0.5));
        _shadowTopToBottom = MakeFrozenGradient(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(145, 0, 0, 0), new Point(0.5, 0), new Point(0.5, 1));
        _shadowBottomToTop = MakeFrozenGradient(Color.FromArgb(145, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), new Point(0.5, 0), new Point(0.5, 1));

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
            RenderTransform = outGroup,
            UseLayoutRounding = false,
            SnapsToDevicePixels = false
        };
        RenderOptions.SetBitmapScalingMode(_outgoingImage, BitmapScalingMode.Linear);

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
            Opacity = 0,
            Visibility = Visibility.Hidden,
            UseLayoutRounding = false,
            SnapsToDevicePixels = false
        };
        RenderOptions.SetBitmapScalingMode(_incomingImage, BitmapScalingMode.Linear);

        _incomingEdgeShadow = new Border
        {
            IsHitTestVisible = false,
            Opacity = 0,
            RenderTransform = _shadowTranslate
        };

        _rootGrid = new Grid
        {
            ClipToBounds = true,
            Background = Brushes.Black,
            UseLayoutRounding = false,
            SnapsToDevicePixels = false
        };
        _rootGrid.Children.Add(_outgoingImage);
        _rootGrid.Children.Add(_outgoingDimmer);
        _rootGrid.Children.Add(_incomingImage);
        _rootGrid.Children.Add(_incomingEdgeShadow);

        Content = _rootGrid;

        SourceInitialized += (_, _) => InitializeNativeStyles();
    }

    private static LinearGradientBrush MakeFrozenGradient(Color from, Color to, Point start, Point end)
    {
        var b = new LinearGradientBrush(from, to, start, end);
        b.Freeze();
        return b;
    }

    private void InitializeNativeStyles()
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == IntPtr.Zero) return;

        long exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)exStyle);

        // Disable Windows DWM open/close window animation so Show()/Hide() is instant and crisp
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
        }
        catch { }

        if (Environment.OSVersion.Version.Build >= 19041)
        {
            _excludeFromCaptureSupported = NativeMethods.SetWindowDisplayAffinity(_hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
        }
    }

    public bool PrepareBeforeSwitch(MonitorState monitor)
    {
        StopAnimation();
        _generation++;
        _monitor = monitor;

        if (!EnsureCaptureBuffers(monitor) || _outgoingBitmap is null)
            return false;

        if (!CaptureWorkAreaInto(monitor, _outgoingBitmap))
            return false;

        ResetTransforms();
        _outgoingImage.Opacity = 1.0;
        _outgoingDimmer.Opacity = 0.0;
        _incomingImage.Visibility = Visibility.Hidden;
        _incomingImage.Opacity = 0.0;
        _incomingImage.Clip = null;
        _incomingEdgeShadow.Opacity = 0.0;

        bool wasVisible = IsVisible;
        PositionToMonitor(monitor);

        if (!wasVisible)
            Show();

        ApplyExactWindowBounds(monitor);
        UpdateLayout();

        // Ensure outgoing snapshot is presented before underlying windows hide
        if (!wasVisible)
        {
            try { NativeMethods.DwmFlush(); } catch { }
        }

        return true;
    }

    /// <summary>
    /// Copies the already-captured outgoing WorkArea from this overlay's in-memory DC into
    /// WorkspaceSnapshotCache without performing a second screen BitBlt.
    /// </summary>
    public void SaveOutgoingSnapshot(WorkspaceSnapshotCache cache, MonitorState monitor, int workspace)
    {
        if (_memDc != IntPtr.Zero && _cachedW > 0 && _cachedH > 0)
            cache.CaptureFromMemoryDc(monitor.Handle, workspace, _memDc, _cachedW, _cachedH, monitor.DpiScale);
    }

    public async void BeginTransitionAsync(SwitchAnimationStyle style, int durationMs, int direction)
    {
        int gen = _generation;
        var monitor = _monitor;
        if (monitor is null || !IsVisible || _incomingBitmap is null)
            return;

        try
        {
            // Give newly revealed windows a brief settle window to repaint their DWM surfaces
            await Task.Delay(30);
            if (gen != _generation || !IsVisible)
                return;

            try { NativeMethods.DwmFlush(); } catch { }

            if (gen != _generation || !IsVisible)
                return;

            bool captured;
            if (_excludeFromCaptureSupported)
            {
                captured = CaptureWorkAreaInto(monitor, _incomingBitmap);
            }
            else
            {
                Hide();
                await Task.Delay(16);
                if (gen != _generation) return;
                captured = CaptureWorkAreaInto(monitor, _incomingBitmap);
                if (gen != _generation) return;
                Show();
                ApplyExactWindowBounds(monitor);
            }

            if (gen != _generation || !captured)
            {
                Cancel();
                return;
            }

            _isPortrait = monitor.Bounds.Height > monitor.Bounds.Width;
            _activeStyle = style == SwitchAnimationStyle.SlideAuto
                ? (_isPortrait ? SwitchAnimationStyle.SlideVertical : SwitchAnimationStyle.Slide)
                : style;

            _durationMs = Math.Clamp(durationMs, 60, 600);
            _direction = direction >= 0 ? 1 : -1;

            ConfigureInitialFrame();

            // Wait 1 render tick so WPF uploads the updated WriteableBitmap texture to Direct3D
            // before starting the clock (prevents frame-1 upload stall / jump)
            _lastRenderTime = TimeSpan.MinValue;
            _phase = AnimPhase.WarmupFrame;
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
        StopAnimation();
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

    private void ApplyExactWindowBounds(MonitorState monitor)
    {
        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;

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
        _shadowTranslate.X = 0;
        _shadowTranslate.Y = 0;
    }

    private void ConfigureInitialFrame()
    {
        ResetTransforms();
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Height;
        if (double.IsNaN(w) || double.IsInfinity(w) || w <= 0) w = 1;
        if (double.IsNaN(h) || double.IsInfinity(h) || h <= 0) h = 1;

        _incomingImage.Clip = null;
        _incomingImage.Visibility = Visibility.Visible;
        _incomingImage.Opacity = 1.0;
        _incomingEdgeShadow.Opacity = 0;

        if (_activeStyle is SwitchAnimationStyle.Parallax or SwitchAnimationStyle.Deck)
        {
            if (_isPortrait)
            {
                _incomingEdgeShadow.Width = double.NaN;
                _incomingEdgeShadow.Height = 28;
                _incomingEdgeShadow.HorizontalAlignment = HorizontalAlignment.Stretch;
                _incomingEdgeShadow.VerticalAlignment = VerticalAlignment.Top;
                _incomingEdgeShadow.Background = _direction >= 0 ? _shadowTopToBottom : _shadowBottomToTop;
            }
            else
            {
                _incomingEdgeShadow.Width = 28;
                _incomingEdgeShadow.Height = double.NaN;
                _incomingEdgeShadow.HorizontalAlignment = HorizontalAlignment.Left;
                _incomingEdgeShadow.VerticalAlignment = VerticalAlignment.Stretch;
                _incomingEdgeShadow.Background = _direction >= 0 ? _shadowLeftToRight : _shadowRightToLeft;
            }
            _incomingEdgeShadow.Opacity = 1.0;
        }

        if (_activeStyle == SwitchAnimationStyle.Wipe)
        {
            _inClip.Rect = _isPortrait ? new Rect(0, 0, w, 0) : new Rect(0, 0, 0, h);
            _incomingImage.Clip = _inClip;
        }

        ApplyFrame(0.0, w, h);
    }

    private void OnRenderFrame(object? sender, EventArgs e)
    {
        if (_phase == AnimPhase.Idle)
            return;

        try
        {
            TimeSpan renderTime = e is RenderingEventArgs re ? re.RenderingTime : TimeSpan.Zero;

            // Deduplicate WPF's multiple-fire-per-VSync behavior
            if (renderTime != TimeSpan.Zero && renderTime == _lastRenderTime)
                return;
            _lastRenderTime = renderTime;

            if (_phase == AnimPhase.WarmupFrame)
            {
                // Texture upload completed on this tick; start VSync-locked clock from here
                _startRenderTime = renderTime;
                _startTimestamp = Stopwatch.GetTimestamp();
                _phase = AnimPhase.Running;
                return;
            }

            if (_phase == AnimPhase.FinishPendingHide)
            {
                StopAnimation();
                Hide();
                return;
            }

            double elapsedMs;
            if (renderTime != TimeSpan.Zero && _startRenderTime != TimeSpan.Zero)
            {
                elapsedMs = (renderTime - _startRenderTime).TotalMilliseconds;
                if (elapsedMs < 0)
                    elapsedMs = (Stopwatch.GetTimestamp() - _startTimestamp) * 1000.0 / Stopwatch.Frequency;
            }
            else
            {
                elapsedMs = (Stopwatch.GetTimestamp() - _startTimestamp) * 1000.0 / Stopwatch.Frequency;
            }

            double t = Math.Clamp(elapsedMs / Math.Max(1.0, _durationMs), 0.0, 1.0);
            double w = ActualWidth > 0 ? ActualWidth : Width;
            double h = ActualHeight > 0 ? ActualHeight : Height;
            if (double.IsNaN(w) || double.IsInfinity(w) || w <= 0 ||
                double.IsNaN(h) || double.IsInfinity(h) || h <= 0)
            {
                Cancel();
                return;
            }

            ApplyFrame(t, w, h);

            if (t >= 1.0)
            {
                // Present the exact resting frame (t = 1.0) for 1 VSync before hiding the overlay
                _phase = AnimPhase.FinishPendingHide;
            }
        }
        catch (Exception ex)
        {
            CrashLogger.Log("WorkspaceTransitionOverlay.OnRenderFrame", ex);
            Cancel();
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
                _outgoingDimmer.Opacity = 0.42 * ease;
                _incomingImage.Opacity = 1.0;
                _incomingEdgeShadow.Opacity = 1.0 - (t * 0.75);

                if (_isPortrait)
                {
                    double inY = (_direction * h) * (1.0 - ease);
                    _outTranslate.Y = -_direction * h * 0.30 * ease;
                    _inTranslate.Y = inY;
                    _shadowTranslate.X = 0;
                    _shadowTranslate.Y = _direction >= 0 ? inY - 28 : inY + h;
                }
                else
                {
                    double inX = (_direction * w) * (1.0 - ease);
                    _outTranslate.X = -_direction * w * 0.30 * ease;
                    _inTranslate.X = inX;
                    _shadowTranslate.X = _direction >= 0 ? inX - 28 : inX + w;
                    _shadowTranslate.Y = 0;
                }
                break;
            }
            case SwitchAnimationStyle.Deck:
            {
                double s = 1.0 - (0.08 * ease);
                _outScale.ScaleX = s;
                _outScale.ScaleY = s;
                _outgoingDimmer.Opacity = 0.48 * ease;
                _incomingImage.Opacity = 1.0;
                _incomingEdgeShadow.Opacity = 1.0 - (t * 0.75);

                if (_isPortrait)
                {
                    double inY = (_direction * h) * (1.0 - ease);
                    _inTranslate.Y = inY;
                    _shadowTranslate.X = 0;
                    _shadowTranslate.Y = _direction >= 0 ? inY - 28 : inY + h;
                }
                else
                {
                    double inX = (_direction * w) * (1.0 - ease);
                    _inTranslate.X = inX;
                    _shadowTranslate.X = _direction >= 0 ? inX - 28 : inX + w;
                    _shadowTranslate.Y = 0;
                }
                break;
            }
            case SwitchAnimationStyle.Wipe:
            {
                if (_isPortrait)
                {
                    double revealH = Math.Max(0, h * ease);
                    double clipY = _direction >= 0 ? (h - revealH) : 0;
                    _inClip.Rect = new Rect(0, clipY, w, revealH);
                }
                else
                {
                    double revealW = Math.Max(0, w * ease);
                    double clipX = _direction >= 0 ? (w - revealW) : 0;
                    _inClip.Rect = new Rect(clipX, 0, revealW, h);
                }
                _outgoingDimmer.Opacity = 0.16 * ease;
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
                double outS = 1.0 - (0.055 * ease);
                double inS = 1.055 - (0.055 * ease);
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
                double dip = Math.Sin(t * Math.PI) * 0.06;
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

    private void StopAnimation()
    {
        if (_phase != AnimPhase.Idle)
        {
            _phase = AnimPhase.Idle;
            CompositionTarget.Rendering -= OnRenderFrame;
        }
        _incomingImage.Clip = null;
    }

    private bool EnsureCaptureBuffers(MonitorState monitor)
    {
        int w = monitor.WorkArea.Width;
        int h = monitor.WorkArea.Height;
        if (w <= 0 || h <= 0)
            return false;

        double dpiScale = monitor.DpiScale > 0 ? monitor.DpiScale : 1.0;

        if (_memDc != IntPtr.Zero
            && _dibBitmap != IntPtr.Zero
            && _dibBits != IntPtr.Zero
            && _cachedW == w
            && _cachedH == h
            && Math.Abs(_cachedDpiScale - dpiScale) < 0.001
            && _outgoingBitmap is not null
            && _incomingBitmap is not null)
        {
            return true;
        }

        ReleaseCaptureBuffers();

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
            return false;

        try
        {
            _memDc = NativeMethods.CreateCompatibleDC(screenDc);
            if (_memDc == IntPtr.Zero)
                return false;

            var bmi = new NativeMethods.BITMAPINFO
            {
                bmiHeader = new NativeMethods.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
                    biWidth = w,
                    biHeight = -h, // Top-down DIB matching WPF WriteableBitmap layout
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = NativeMethods.BI_RGB
                }
            };

            _dibBitmap = NativeMethods.CreateDIBSection(screenDc, ref bmi, NativeMethods.DIB_RGB_COLORS, out _dibBits, IntPtr.Zero, 0);
            if (_dibBitmap == IntPtr.Zero || _dibBits == IntPtr.Zero)
            {
                ReleaseCaptureBuffers();
                return false;
            }

            _oldBitmap = NativeMethods.SelectObject(_memDc, _dibBitmap);

            double dpi = 96.0 * dpiScale;
            _outgoingBitmap = new WriteableBitmap(w, h, dpi, dpi, PixelFormats.Bgr32, null);
            _incomingBitmap = new WriteableBitmap(w, h, dpi, dpi, PixelFormats.Bgr32, null);

            _outgoingImage.Source = _outgoingBitmap;
            _incomingImage.Source = _incomingBitmap;

            _cachedW = w;
            _cachedH = h;
            _cachedDpiScale = dpiScale;
            return true;
        }
        catch
        {
            ReleaseCaptureBuffers();
            return false;
        }
        finally
        {
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private bool CaptureWorkAreaInto(MonitorState monitor, WriteableBitmap target)
    {
        if (_memDc == IntPtr.Zero || _dibBits == IntPtr.Zero)
            return false;

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
            return false;

        try
        {
            if (!NativeMethods.BitBlt(
                _memDc, 0, 0, _cachedW, _cachedH,
                screenDc, monitor.WorkArea.Left, monitor.WorkArea.Top,
                NativeMethods.SRCCOPY))
            {
                return false;
            }

            NativeMethods.GdiFlush();
        }
        finally
        {
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }

        int srcStride = _cachedW * 4;
        int dstStride = target.BackBufferStride;

        target.Lock();
        try
        {
            if (srcStride == dstStride)
            {
                NativeMethods.CopyMemory(target.BackBuffer, _dibBits, (nuint)(srcStride * _cachedH));
            }
            else
            {
                int rowBytes = Math.Min(srcStride, dstStride);
                for (int y = 0; y < _cachedH; y++)
                {
                    NativeMethods.CopyMemory(
                        target.BackBuffer + (y * dstStride),
                        _dibBits + (y * srcStride),
                        (nuint)rowBytes);
                }
            }

            target.AddDirtyRect(new Int32Rect(0, 0, _cachedW, _cachedH));
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            target.Unlock();
        }
    }

    private void ReleaseCaptureBuffers()
    {
        if (_oldBitmap != IntPtr.Zero && _memDc != IntPtr.Zero)
            NativeMethods.SelectObject(_memDc, _oldBitmap);
        _oldBitmap = IntPtr.Zero;

        if (_dibBitmap != IntPtr.Zero)
            NativeMethods.DeleteObject(_dibBitmap);
        _dibBitmap = IntPtr.Zero;
        _dibBits = IntPtr.Zero;

        if (_memDc != IntPtr.Zero)
            NativeMethods.DeleteDC(_memDc);
        _memDc = IntPtr.Zero;

        _outgoingImage.Source = null;
        _incomingImage.Source = null;
        _outgoingBitmap = null;
        _incomingBitmap = null;
        _cachedW = 0;
        _cachedH = 0;
    }

    protected override void OnClosed(EventArgs e)
    {
        StopAnimation();
        ReleaseCaptureBuffers();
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
        const double c1 = 0.72;
        const double c3 = c1 + 1.0;
        double u = t - 1.0;
        return 1.0 + c3 * u * u * u + c1 * u * u;
    }
}
