namespace Workspaces.Core;

public sealed class WorkspaceEngine
{
    private readonly MonitorManager _monitors;
    private readonly WindowTracker _tracker;

    private readonly Dictionary<IntPtr, int> _activeWorkspacePerMonitor = [];
    private readonly Dictionary<IntPtr, (IntPtr Monitor, int Workspace)> _windowMap = [];
    private readonly Dictionary<IntPtr, NativeMethods.RECT> _lastKnownRects = [];
    private readonly HashSet<IntPtr> _hiddenWindows = [];

    public WorkspaceMode Mode { get; set; } = WorkspaceMode.Independent;
    public MonitorTargetMode TargetMode { get; set; } = MonitorTargetMode.Cursor;
    public int WorkspaceCount { get; set; } = 4;

    public event Action<MonitorState, int, int, WorkspaceMode>? WorkspaceSwitched;

    public WorkspaceEngine(MonitorManager monitors, WindowTracker tracker)
    {
        _monitors = monitors;
        _tracker = tracker;
        SyncMonitors();
        CaptureVisibleWindows();
    }

    public void ApplyConfig(AppConfig config)
    {
        TargetMode = config.TargetMode;
        WorkspaceCount = config.WorkspaceCount;
        SetMode(config.Mode, notify: false);
    }

    public void SyncMonitors()
    {
        _monitors.Refresh();
        foreach (var mon in _monitors.Monitors)
        {
            _activeWorkspacePerMonitor.TryAdd(mon.Handle, 1);
        }
    }

    public void SetMode(WorkspaceMode newMode, bool notify = true)
    {
        Mode = newMode;
        if (Mode == WorkspaceMode.Global)
        {
            SyncMonitors();
            var activeMon = _monitors.GetActiveMonitor(TargetMode);
            int targetWs = _activeWorkspacePerMonitor.GetValueOrDefault(activeMon, 1);
            SwitchWorkspace(Math.Clamp(targetWs, 1, WorkspaceCount), forceNotify: notify);
        }
    }

    public void SwitchWorkspace(int targetWorkspace, bool forceNotify = false)
    {
        if (targetWorkspace < 1 || targetWorkspace > WorkspaceCount)
            return;

        SyncMonitors();
        CaptureVisibleWindows();
        PruneClosedWindows();

        if (Mode == WorkspaceMode.Global)
        {
            foreach (var mon in _monitors.Monitors)
            {
                bool changed = SwitchMonitorWorkspace(mon.Handle, targetWorkspace);
                if (changed || forceNotify)
                    WorkspaceSwitched?.Invoke(mon, targetWorkspace, WorkspaceCount, Mode);
            }
        }
        else
        {
            var activeMonHandle = _monitors.GetActiveMonitor(TargetMode);
            SwitchMonitorWorkspace(activeMonHandle, targetWorkspace);
            var monState = _monitors.GetMonitorByHandle(activeMonHandle);
            if (monState is not null)
                WorkspaceSwitched?.Invoke(monState, targetWorkspace, WorkspaceCount, Mode);
        }
    }

    public void MoveActiveWindowToWorkspace(int targetWorkspace)
    {
        if (targetWorkspace < 1 || targetWorkspace > WorkspaceCount)
            return;

        var fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero || !_tracker.IsManageable(fg))
            return;

        var mon = NativeMethods.MonitorFromWindow(fg, NativeMethods.MONITOR_DEFAULTTONEAREST);
        _activeWorkspacePerMonitor.TryAdd(mon, 1);

        if (NativeMethods.GetWindowRect(fg, out var rect))
            _lastKnownRects[fg] = rect;

        _windowMap[fg] = (mon, targetWorkspace);

        if (_activeWorkspacePerMonitor[mon] != targetWorkspace)
        {
            NativeMethods.ShowWindow(fg, NativeMethods.SW_HIDE);
            _hiddenWindows.Add(fg);
        }
    }

    public WorkspaceOverviewData? GetOverviewForActiveMonitor()
    {
        SyncMonitors();
        CaptureVisibleWindows();
        PruneClosedWindows();

        var activeMonHandle = _monitors.GetActiveMonitor(TargetMode);
        var monState = _monitors.GetMonitorByHandle(activeMonHandle);
        if (monState is null)
            return null;

        _activeWorkspacePerMonitor.TryAdd(monState.Handle, 1);
        int activeWs = _activeWorkspacePerMonitor[monState.Handle];

        var byWorkspace = new Dictionary<int, List<WindowSnapshot>>();
        for (int i = 1; i <= WorkspaceCount; i++)
            byWorkspace[i] = [];

        foreach (var (hwnd, state) in _windowMap)
        {
            if (state.Monitor != monState.Handle || !NativeMethods.IsWindow(hwnd))
                continue;

            if (!byWorkspace.ContainsKey(state.Workspace))
                continue;

            if (!NativeMethods.GetWindowRect(hwnd, out var rect) || rect.Width <= 0 || rect.Height <= 0)
                rect = _lastKnownRects.GetValueOrDefault(hwnd, monState.WorkArea);

            string title = WindowTracker.GetWindowTitle(hwnd);
            var icon = WindowTracker.GetWindowIcon(hwnd);
            byWorkspace[state.Workspace].Add(new WindowSnapshot(hwnd, title, rect, icon));
        }

        return new WorkspaceOverviewData(monState, activeWs, WorkspaceCount, Mode, byWorkspace);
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

    private bool SwitchMonitorWorkspace(IntPtr monitor, int targetWorkspace)
    {
        _activeWorkspacePerMonitor.TryAdd(monitor, 1);
        if (_activeWorkspacePerMonitor[monitor] == targetWorkspace)
            return false;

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
                if (NativeMethods.GetWindowRect(hwnd, out var rect) && rect.Width > 0 && rect.Height > 0)
                    _lastKnownRects[hwnd] = rect;

                if (_hiddenWindows.Add(hwnd))
                    NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
            }
        }

        return true;
    }

    private void CaptureVisibleWindows()
    {
        foreach (var (hwnd, mon) in _tracker.GetVisibleManageableWindows())
        {
            _activeWorkspacePerMonitor.TryAdd(mon, 1);
            int currentWs = _activeWorkspacePerMonitor[mon];
            _windowMap[hwnd] = (mon, currentWs);
            if (NativeMethods.GetWindowRect(hwnd, out var rect) && rect.Width > 0 && rect.Height > 0)
                _lastKnownRects[hwnd] = rect;
            _hiddenWindows.Remove(hwnd);
        }
    }

    private void PruneClosedWindows()
    {
        foreach (var hwnd in _windowMap.Keys.Where(h => !NativeMethods.IsWindow(h)).ToList())
        {
            _windowMap.Remove(hwnd);
            _lastKnownRects.Remove(hwnd);
            _hiddenWindows.Remove(hwnd);
        }
    }
}
