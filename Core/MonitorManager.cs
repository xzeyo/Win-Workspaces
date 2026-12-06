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
                list.Add(new MonitorState(hMon, info.szDevice, (info.dwFlags & 1) != 0));
            }
            return true;
        }, IntPtr.Zero);

        Monitors = list;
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
