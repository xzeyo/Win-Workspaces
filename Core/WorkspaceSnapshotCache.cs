using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Workspaces.Core;

/// <summary>
/// Lightweight per-(monitor, workspace) desktop snapshot cache for Mouse Edge Peek State Preview.
/// Captures the monitor WorkArea via fast GDI BitBlt right before leaving a workspace (Workspaces' own
/// overlays set WDA_EXCLUDEFROMCAPTURE so only real user apps appear in the snapshot).
/// </summary>
public sealed class WorkspaceSnapshotCache
{
    private sealed record CachedSnapshot(BitmapSource Bitmap, int Width, int Height, long CapturedTick);

    private readonly Dictionary<(IntPtr Monitor, int Workspace), CachedSnapshot> _snapshots = [];

    public bool CaptureWorkArea(MonitorState monitor, int workspace)
    {
        if (workspace < 1)
            return false;

        int w = monitor.WorkArea.Width;
        int h = monitor.WorkArea.Height;
        if (w <= 0 || h <= 0)
            return false;

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
            return false;

        IntPtr memDc = IntPtr.Zero;
        IntPtr dibBitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;

        try
        {
            memDc = NativeMethods.CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero)
                return false;

            var bmi = new NativeMethods.BITMAPINFO
            {
                bmiHeader = new NativeMethods.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
                    biWidth = w,
                    biHeight = -h, // top-down DIB
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = NativeMethods.BI_RGB
                }
            };

            dibBitmap = NativeMethods.CreateDIBSection(memDc, ref bmi, NativeMethods.DIB_RGB_COLORS, out IntPtr bits, IntPtr.Zero, 0);
            if (dibBitmap == IntPtr.Zero || bits == IntPtr.Zero)
                return false;

            oldBitmap = NativeMethods.SelectObject(memDc, dibBitmap);

            if (!NativeMethods.BitBlt(
                memDc, 0, 0, w, h,
                screenDc, monitor.WorkArea.Left, monitor.WorkArea.Top,
                NativeMethods.SRCCOPY))
            {
                return false;
            }

            NativeMethods.GdiFlush();

            double dpi = 96.0 * (monitor.DpiScale > 0 ? monitor.DpiScale : 1.0);
            var wb = new WriteableBitmap(w, h, dpi, dpi, PixelFormats.Bgr32, null);

            int srcStride = w * 4;
            int dstStride = wb.BackBufferStride;

            wb.Lock();
            try
            {
                if (srcStride == dstStride)
                {
                    NativeMethods.CopyMemory(wb.BackBuffer, bits, (nuint)(srcStride * h));
                }
                else
                {
                    int rowBytes = Math.Min(srcStride, dstStride);
                    for (int y = 0; y < h; y++)
                    {
                        NativeMethods.CopyMemory(
                            wb.BackBuffer + (y * dstStride),
                            bits + (y * srcStride),
                            (nuint)rowBytes);
                    }
                }
                wb.AddDirtyRect(new Int32Rect(0, 0, w, h));
            }
            finally
            {
                wb.Unlock();
            }

            wb.Freeze();
            _snapshots[(monitor.Handle, workspace)] = new CachedSnapshot(wb, w, h, Environment.TickCount64);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (oldBitmap != IntPtr.Zero && memDc != IntPtr.Zero)
                NativeMethods.SelectObject(memDc, oldBitmap);
            if (dibBitmap != IntPtr.Zero)
                NativeMethods.DeleteObject(dibBitmap);
            if (memDc != IntPtr.Zero)
                NativeMethods.DeleteDC(memDc);
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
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
}
