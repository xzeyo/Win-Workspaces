using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Workspaces.Core;

/// <summary>
/// Lightweight per-(monitor, workspace) preview snapshot cache for Mouse Edge Peek State Preview.
/// - Reuses a persistent scratch DIBSection (zero per-switch GDI object churn).
/// - Downscales captures to a crisp preview resolution (max 960px on the longest edge) so snapshots
///   stay compact (~1.5 MB vs 8-15 MB) and upload to Direct3D instantaneously.
/// - Supports capturing directly from WorkspaceTransitionOverlay's already-captured outgoing memory DC
///   to avoid performing two full-screen BitBlts on a single workspace switch.
/// </summary>
public sealed class WorkspaceSnapshotCache : IDisposable
{
    private const int MaxPreviewDimension = 960;

    private sealed record CachedSnapshot(BitmapSource Bitmap, int Width, int Height, long CapturedTick);

    private readonly Dictionary<(IntPtr Monitor, int Workspace), CachedSnapshot> _snapshots = [];

    private IntPtr _memDc;
    private IntPtr _dibBitmap;
    private IntPtr _dibBits;
    private IntPtr _oldBitmap;
    private int _scratchW;
    private int _scratchH;

    public bool CaptureWorkArea(MonitorState monitor, int workspace)
    {
        if (workspace < 1)
            return false;

        int srcW = monitor.WorkArea.Width;
        int srcH = monitor.WorkArea.Height;
        if (srcW <= 0 || srcH <= 0)
            return false;

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
            return false;

        try
        {
            return CaptureFromSourceDc(
                monitor.Handle,
                workspace,
                screenDc,
                monitor.WorkArea.Left,
                monitor.WorkArea.Top,
                srcW,
                srcH,
                monitor.DpiScale);
        }
        finally
        {
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public bool CaptureFromMemoryDc(
        IntPtr monitorHandle,
        int workspace,
        IntPtr srcMemDc,
        int srcW,
        int srcH,
        double dpiScale)
    {
        if (workspace < 1 || srcMemDc == IntPtr.Zero || srcW <= 0 || srcH <= 0)
            return false;

        return CaptureFromSourceDc(monitorHandle, workspace, srcMemDc, 0, 0, srcW, srcH, dpiScale);
    }

    private bool CaptureFromSourceDc(
        IntPtr monitorHandle,
        int workspace,
        IntPtr srcDc,
        int srcX,
        int srcY,
        int srcW,
        int srcH,
        double dpiScale)
    {
        (int dstW, int dstH) = ComputePreviewSize(srcW, srcH);
        if (!EnsureScratchBuffer(srcDc, dstW, dstH))
            return false;

        try
        {
            bool copied;
            if (dstW == srcW && dstH == srcH)
            {
                copied = NativeMethods.BitBlt(
                    _memDc, 0, 0, dstW, dstH,
                    srcDc, srcX, srcY,
                    NativeMethods.SRCCOPY);
            }
            else
            {
                NativeMethods.SetStretchBltMode(_memDc, NativeMethods.HALFTONE);
                NativeMethods.SetBrushOrgEx(_memDc, 0, 0, IntPtr.Zero);
                copied = NativeMethods.StretchBlt(
                    _memDc, 0, 0, dstW, dstH,
                    srcDc, srcX, srcY, srcW, srcH,
                    NativeMethods.SRCCOPY);
            }

            if (!copied)
                return false;

            NativeMethods.GdiFlush();

            double dpi = 96.0 * (dpiScale > 0 ? dpiScale : 1.0);
            var wb = new WriteableBitmap(dstW, dstH, dpi, dpi, PixelFormats.Bgr32, null);

            int srcStride = dstW * 4;
            int dstStride = wb.BackBufferStride;

            wb.Lock();
            try
            {
                if (srcStride == dstStride)
                {
                    NativeMethods.CopyMemory(wb.BackBuffer, _dibBits, (nuint)(srcStride * dstH));
                }
                else
                {
                    int rowBytes = Math.Min(srcStride, dstStride);
                    for (int y = 0; y < dstH; y++)
                    {
                        NativeMethods.CopyMemory(
                            wb.BackBuffer + (y * dstStride),
                            _dibBits + (y * srcStride),
                            (nuint)rowBytes);
                    }
                }
                wb.AddDirtyRect(new Int32Rect(0, 0, dstW, dstH));
            }
            finally
            {
                wb.Unlock();
            }

            wb.Freeze();
            _snapshots[(monitorHandle, workspace)] = new CachedSnapshot(wb, dstW, dstH, Environment.TickCount64);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static (int Width, int Height) ComputePreviewSize(int srcW, int srcH)
    {
        int longest = Math.Max(srcW, srcH);
        if (longest <= MaxPreviewDimension)
            return (srcW, srcH);

        double ratio = MaxPreviewDimension / (double)longest;
        int w = Math.Max(64, (int)Math.Round(srcW * ratio));
        int h = Math.Max(64, (int)Math.Round(srcH * ratio));
        return (w, h);
    }

    private bool EnsureScratchBuffer(IntPtr refDc, int w, int h)
    {
        if (_memDc != IntPtr.Zero && _dibBitmap != IntPtr.Zero && _dibBits != IntPtr.Zero
            && _scratchW == w && _scratchH == h)
        {
            return true;
        }

        ReleaseScratchBuffer();

        _memDc = NativeMethods.CreateCompatibleDC(refDc);
        if (_memDc == IntPtr.Zero)
            return false;

        var bmi = new NativeMethods.BITMAPINFO
        {
            bmiHeader = new NativeMethods.BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h, // top-down 32bpp DIB
                biPlanes = 1,
                biBitCount = 32,
                biCompression = NativeMethods.BI_RGB
            }
        };

        _dibBitmap = NativeMethods.CreateDIBSection(_memDc, ref bmi, NativeMethods.DIB_RGB_COLORS, out _dibBits, IntPtr.Zero, 0);
        if (_dibBitmap == IntPtr.Zero || _dibBits == IntPtr.Zero)
        {
            ReleaseScratchBuffer();
            return false;
        }

        _oldBitmap = NativeMethods.SelectObject(_memDc, _dibBitmap);
        _scratchW = w;
        _scratchH = h;
        return true;
    }

    private void ReleaseScratchBuffer()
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

        _scratchW = 0;
        _scratchH = 0;
    }

    public BitmapSource? GetSnapshot(IntPtr monitorHandle, int workspace) =>
        _snapshots.TryGetValue((monitorHandle, workspace), out var entry) ? entry.Bitmap : null;

    public void SwapSnapshots(IntPtr monitorHandle, int wsA, int wsB)
    {
        if (wsA == wsB)
            return;

        bool hasA = _snapshots.TryGetValue((monitorHandle, wsA), out var snapA);
        bool hasB = _snapshots.TryGetValue((monitorHandle, wsB), out var snapB);

        if (hasB && snapB is not null) _snapshots[(monitorHandle, wsA)] = snapB;
        else _snapshots.Remove((monitorHandle, wsA));

        if (hasA && snapA is not null) _snapshots[(monitorHandle, wsB)] = snapA;
        else _snapshots.Remove((monitorHandle, wsB));
    }

    public void PruneMonitors(HashSet<IntPtr> validMonitors)
    {
        foreach (var key in _snapshots.Keys.Where(k => !validMonitors.Contains(k.Monitor)).ToList())
            _snapshots.Remove(key);
    }

    public void PruneAboveWorkspace(int maxWorkspace)
    {
        foreach (var key in _snapshots.Keys.Where(k => k.Workspace > maxWorkspace).ToList())
            _snapshots.Remove(key);
    }

    public void Clear() => _snapshots.Clear();

    public void Dispose()
    {
        Clear();
        ReleaseScratchBuffer();
    }
}
