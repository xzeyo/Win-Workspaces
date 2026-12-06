namespace Workspaces.Core;

public sealed class WorkspaceEngine
{
    private readonly MonitorManager _monitors;
    private readonly WindowTracker _tracker;

    private readonly Dictionary<IntPtr, int> _activeWorkspacePerMonitor = [];
    private readonly Dictionary<IntPtr, (IntPtr Monitor, int Workspace)> _windowMap = [];
    private readonly HashSet<IntPtr> _hiddenWindows = [];

    public WorkspaceMode Mode { get; set; } = WorkspaceMode.Independent;
    public MonitorTargetMode TargetMode { get; set; } = MonitorTargetMode.Cursor;
    public int WorkspaceCount { get; set; } = 4;

    public WorkspaceEngine(MonitorManager monitors, WindowTracker tracker)
    {
        _monitors = monitors;
        _tracker = tracker;
        SyncMonitors();
        CaptureVisibleWindows();
    }

    public void SyncMonitors()
    {
        _monitors.Refresh();
        foreach (var mon in _monitors.Monitors)
        {
            _activeWorkspacePerMonitor.TryAdd(mon.Handle, 1);
        }
    }

    public void SwitchWorkspace(int targetWorkspace)
    {
        if (targetWorkspace < 1 || targetWorkspace > WorkspaceCount)
            return;

        CaptureVisibleWindows();
        PruneClosedWindows();

        if (Mode == WorkspaceMode.Global)
        {
            foreach (var mon in _monitors.Monitors)
                SwitchMonitorWorkspace(mon.Handle, targetWorkspace);
        }
        else
        {
            var activeMon = _monitors.GetActiveMonitor(TargetMode);
            SwitchMonitorWorkspace(activeMon, targetWorkspace);
        }
    }

    public void MoveActiveWindowToWorkspace(int targetWorkspace)
    {
        if (targetWorkspace < 1 || targetWorkspace > WorkspaceCount)
            return;

        var fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero || !WindowTracker.IsManageable(fg))
            return;

        var mon = NativeMethods.MonitorFromWindow(fg, NativeMethods.MONITOR_DEFAULTTONEAREST);
        _activeWorkspacePerMonitor.TryAdd(mon, 1);

        _windowMap[fg] = (mon, targetWorkspace);

        if (_activeWorkspacePerMonitor[mon] != targetWorkspace)
        {
            NativeMethods.ShowWindow(fg, NativeMethods.SW_HIDE);
            _hiddenWindows.Add(fg);
        }
    }

    public void RestoreAllWindows()
    {
        foreach (var hwnd in _hiddenWindows.ToList())
        {
            if (NativeMethods.IsWindow(hwnd))
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOW);
        }
        _hiddenWindows.Clear();
    }

    private void SwitchMonitorWorkspace(IntPtr monitor, int targetWorkspace)
    {
        _activeWorkspacePerMonitor.TryAdd(monitor, 1);
        if (_activeWorkspacePerMonitor[monitor] == targetWorkspace)
            return;

        _activeWorkspacePerMonitor[monitor] = targetWorkspace;

        foreach (var (hwnd, state) in _windowMap)
        {
            if (state.Monitor != monitor)
                continue;

            if (state.Workspace == targetWorkspace)
            {
                if (_hiddenWindows.Remove(hwnd))
                    NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNA);
            }
            else
            {
                if (_hiddenWindows.Add(hwnd))
                    NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
            }
        }
    }

    private void CaptureVisibleWindows()
    {
        foreach (var (hwnd, mon) in _tracker.GetVisibleManageableWindows())
        {
            _activeWorkspacePerMonitor.TryAdd(mon, 1);
            int currentWs = _activeWorkspacePerMonitor[mon];
            _windowMap[hwnd] = (mon, currentWs);
            _hiddenWindows.Remove(hwnd);
        }
    }

    private void PruneClosedWindows()
    {
        foreach (var hwnd in _windowMap.Keys.Where(h => !NativeMethods.IsWindow(h)).ToList())
        {
            _windowMap.Remove(hwnd);
            _hiddenWindows.Remove(hwnd);
        }
    }
}
