using System.Runtime.InteropServices;

namespace Workspaces.Core;

public sealed class MonitorManager
{
    public List<MonitorState> Monitors { get; private set; } = [];

    public MonitorManager()
    {
        Refresh();
    }

    public void Refresh()
    {
        var list = new List<MonitorState>();

        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref NativeMethods.RECT _, IntPtr _) =>
        {
            var info = new NativeMethods.MONITORINFOEX { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>() };
            if (NativeMethods.GetMonitorInfo(hMon, ref info))
            {
                double dpiScale = 1.0;
                if (NativeMethods.GetDpiForMonitor(hMon, 0, out uint dpiX, out _) == 0 && dpiX > 0)
                    dpiScale = dpiX / 96.0;

                list.Add(new MonitorState(
                    hMon,
                    info.szDevice,
                    (info.dwFlags & 1) != 0,
                    info.rcMonitor,
                    info.rcWork,
                    dpiScale));
            }
            return true;
        }, IntPtr.Zero);

        Monitors = list
            .OrderBy(m => m.Bounds.Left)
            .ThenBy(m => m.Bounds.Top)
            .ToList();
    }

    public MonitorState? GetPrimaryMonitor()
    {
        if (Monitors.Count == 0) Refresh();
        return Monitors.FirstOrDefault(m => m.IsPrimary) ?? Monitors.FirstOrDefault();
    }

    public MonitorState? GetMonitorByHandle(IntPtr handle)
    {
        var found = Monitors.FirstOrDefault(m => m.Handle == handle);
        if (found is not null)
            return found;

        Refresh();
        return Monitors.FirstOrDefault(m => m.Handle == handle) ?? Monitors.FirstOrDefault();
    }

    public MonitorState? GetAdjacentMonitor(IntPtr currentHandle, int delta)
    {
        Refresh();
        if (Monitors.Count < 2)
            return null;

        int idx = Monitors.FindIndex(m => m.Handle == currentHandle);
        if (idx < 0) idx = 0;

        int nextIdx = (idx + delta) % Monitors.Count;
        if (nextIdx < 0) nextIdx += Monitors.Count;

        return Monitors[nextIdx];
    }

    public IntPtr GetActiveMonitor(MonitorTargetMode targetMode)
    {
        if (targetMode == MonitorTargetMode.FocusedWindow)
        {
            var fg = NativeMethods.GetForegroundWindow();
            if (fg != IntPtr.Zero)
                return NativeMethods.MonitorFromWindow(fg, NativeMethods.MONITOR_DEFAULTTONEAREST);
        }

        NativeMethods.GetCursorPos(out var pt);
        return NativeMethods.MonitorFromPoint(pt, NativeMethods.MONITOR_DEFAULTTONEAREST);
    }
}
