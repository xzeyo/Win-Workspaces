using System.Text;

namespace Workspaces.Core;

public sealed class WindowTracker
{
    private static readonly HashSet<string> IgnoredClasses =
    [
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow",
        "Windows.UI.Core.CoreWindow"
    ];

    public List<(IntPtr Hwnd, IntPtr Monitor)> GetVisibleManageableWindows()
    {
        var results = new List<(IntPtr, IntPtr)>();

        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (IsManageable(hWnd))
            {
                var mon = NativeMethods.MonitorFromWindow(hWnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
                results.Add((hWnd, mon));
            }
            return true;
        }, IntPtr.Zero);

        return results;
    }

    public static bool IsManageable(IntPtr hWnd)
    {
        if (!NativeMethods.IsWindowVisible(hWnd))
            return false;

        if (NativeMethods.GetWindow(hWnd, NativeMethods.GW_OWNER) != IntPtr.Zero)
            return false;

        if (NativeMethods.GetWindowTextLength(hWnd) == 0)
            return false;

        long exStyle = NativeMethods.GetWindowLongPtr(hWnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0)
            return false;

        if (NativeMethods.DwmGetWindowAttribute(hWnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            return false;

        var className = new StringBuilder(256);
        NativeMethods.GetClassName(hWnd, className, className.Capacity);
        if (IgnoredClasses.Contains(className.ToString()))
            return false;

        return true;
    }
}
