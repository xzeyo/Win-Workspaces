using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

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

    private readonly uint _currentPid = (uint)Environment.ProcessId;

    public List<(IntPtr Hwnd, IntPtr Monitor)> GetVisibleManageableWindows(HashSet<string>? ignoredProcesses = null)
    {
        var results = new List<(IntPtr, IntPtr)>();

        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (IsManageable(hWnd, ignoredProcesses))
            {
                var mon = NativeMethods.MonitorFromWindow(hWnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
                results.Add((hWnd, mon));
            }
            return true;
        }, IntPtr.Zero);

        return results;
    }

    public bool IsManageable(IntPtr hWnd, HashSet<string>? ignoredProcesses = null)
    {
        if (!NativeMethods.IsWindowVisible(hWnd))
            return false;

        NativeMethods.GetWindowThreadProcessId(hWnd, out uint pid);
        if (pid == _currentPid)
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

        if (ignoredProcesses is { Count: > 0 })
        {
            string? procName = GetProcessName(hWnd);
            if (!string.IsNullOrEmpty(procName) && ignoredProcesses.Contains(procName))
                return false;
        }

        return true;
    }

    public static string? GetProcessName(IntPtr hWnd)
    {
        try
        {
            NativeMethods.GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid == 0) return null;
            using var proc = Process.GetProcessById((int)pid);
            string name = proc.ProcessName;

            // For UWP / Microsoft Store apps hosted inside ApplicationFrameHost, resolve the actual packaged app process
            if (name.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
            {
                string? realChildProc = ResolveUwpChildProcessName(hWnd, pid);
                if (!string.IsNullOrWhiteSpace(realChildProc))
                    return realChildProc;
            }

            return name;
        }
        catch
        {
            return null;
        }
    }

    private static string? ResolveUwpChildProcessName(IntPtr parentHwnd, uint hostPid)
    {
        string? resolved = null;
        NativeMethods.EnumChildWindows(parentHwnd, (child, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(child, out uint childPid);
            if (childPid != 0 && childPid != hostPid)
            {
                try
                {
                    using var childProc = Process.GetProcessById((int)childPid);
                    if (!string.IsNullOrWhiteSpace(childProc.ProcessName))
                    {
                        resolved = childProc.ProcessName;
                        return false;
                    }
                }
                catch { }
            }
            return true;
        }, IntPtr.Zero);
        return resolved;
    }

    public static string GetWindowTitle(IntPtr hWnd)
    {
        int len = NativeMethods.GetWindowTextLength(hWnd);
        if (len <= 0) return string.Empty;

        var sb = new StringBuilder(len + 1);
        NativeMethods.GetWindowText(hWnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static ImageSource? GetWindowIcon(IntPtr hWnd)
    {
        try
        {
            IntPtr hIcon = IntPtr.Zero;

            NativeMethods.SendMessageTimeout(hWnd, NativeMethods.WM_GETICON, (IntPtr)NativeMethods.ICON_BIG, IntPtr.Zero, 2, 100, out hIcon);
            if (hIcon == IntPtr.Zero)
                NativeMethods.SendMessageTimeout(hWnd, NativeMethods.WM_GETICON, (IntPtr)NativeMethods.ICON_SMALL2, IntPtr.Zero, 2, 100, out hIcon);
            if (hIcon == IntPtr.Zero)
                NativeMethods.SendMessageTimeout(hWnd, NativeMethods.WM_GETICON, (IntPtr)NativeMethods.ICON_SMALL, IntPtr.Zero, 2, 100, out hIcon);
            if (hIcon == IntPtr.Zero)
                hIcon = NativeMethods.GetClassLongPtr(hWnd, NativeMethods.GCLP_HICON);
            if (hIcon == IntPtr.Zero)
                hIcon = NativeMethods.GetClassLongPtr(hWnd, NativeMethods.GCLP_HICONSM);

            if (hIcon != IntPtr.Zero)
            {
                var src = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }

            NativeMethods.GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid != 0)
            {
                using var proc = Process.GetProcessById((int)pid);
                string? path = proc.MainModule?.FileName;
                if (!string.IsNullOrEmpty(path))
                {
                    using var icon = Icon.ExtractAssociatedIcon(path);
                    if (icon is not null)
                    {
                        var src = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        src.Freeze();
                        return src;
                    }
                }
            }
        }
        catch
        {
            // Ignore access denied on elevated processes
        }

        return null;
    }
}
