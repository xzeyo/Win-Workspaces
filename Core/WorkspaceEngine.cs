using System.Runtime.InteropServices;

namespace Workspaces.Core;

public sealed class WorkspaceEngine
{
    private readonly MonitorManager _monitors;
    private readonly WindowTracker _tracker;
    private readonly HiddenWindowJournal _journal;

    private readonly Dictionary<IntPtr, int> _activeWorkspacePerMonitor = [];
    private readonly Dictionary<IntPtr, (IntPtr Monitor, int Workspace)> _windowMap = [];
    private readonly Dictionary<IntPtr, NativeMethods.RECT> _lastKnownRects = [];
    private readonly Dictionary<(IntPtr Monitor, int Workspace), IntPtr> _lastFocusedPerWorkspace = [];
    private readonly HashSet<IntPtr> _hiddenWindows = [];
    private readonly HashSet<IntPtr> _manualPinnedWindows = [];
    private readonly Dictionary<IntPtr, (uint Pid, string ProcessName)> _windowIdentityCache = [];
    private readonly Dictionary<IntPtr, long> _recentInternalOps = [];
    private readonly HashSet<IntPtr> _handledAssignedWindows = [];
    private Dictionary<string, AppWorkspaceRule> _workspaceAppRules = new(StringComparer.OrdinalIgnoreCase);
    private IntPtr _lastKnownForegroundWindow;
    private int _internalOpDepth;

    // Scratchpad state (completely separate from workspaces 1..N)
    private readonly Dictionary<IntPtr, IntPtr> _scratchpadWindows = []; // hwnd -> last owner monitor
    private readonly Dictionary<IntPtr, bool> _scratchpadOpenByMonitor = [];
    private readonly Dictionary<IntPtr, long> _scratchpadOriginalExStyle = [];
    private readonly Dictionary<IntPtr, IntPtr> _lastFocusedScratchpadByMonitor = [];
    private bool _globalScratchpadOpen;
    private IntPtr _lastGlobalFocusedScratchpad;
    private HashSet<string> _disabledScratchpadMonitors = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _suppressedScratchpadProcesses = new(StringComparer.OrdinalIgnoreCase);
    private readonly uint _currentPid = (uint)Environment.ProcessId;
    private static readonly HashSet<string> ShellIgnoreClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow", "Windows.UI.Core.CoreWindow",
        "EdgeUiInputTopWndClass", "ImmersiveLauncher", "ApplicationManager_DesktopShellWindow",
        "ApplicationManager_ImmersiveShellWindow", "Shell_InputSwitchTopLevelWindow",
        "ForegroundStaging", "CEF-OSC-WIDGET", "DummyDWMListenerWindow",
        "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "TaskListThumbnailWnd"
    };
    private static readonly HashSet<string> OverlayIgnoreProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "NVIDIA Share", "NVIDIA Overlay", "nvcontainer", "GameBar",
        "TextInputHost", "SearchHost", "StartMenuExperienceHost",
        "ShellExperienceHost", "LockApp"
    };
    private ScratchpadConfig _scratchpadConfig = new();

    private HashSet<string> _ignoredProcesses = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _pinnedProcesses = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _disabledMonitors = new(StringComparer.OrdinalIgnoreCase);

    public WorkspaceMode Mode { get; set; } = WorkspaceMode.Independent;
    public MonitorTargetMode TargetMode { get; set; } = MonitorTargetMode.Cursor;
    public int WorkspaceCount { get; set; } = 4;
    public bool WrapAround { get; set; } = true;

    public event Action<MonitorState, int, int>? BeforeWorkspaceSwitch;
    public event Action<MonitorState, int, int, WorkspaceMode>? WorkspaceSwitched;
    public event Action<IntPtr, int, int>? WorkspacesSwapped;
    public event Action? ScratchpadOverlaysChanged;
    public event Action? ScratchpadZOrderNeedsSync;

    public WorkspaceEngine(MonitorManager monitors, WindowTracker tracker, HiddenWindowJournal? journal = null)
    {
        _monitors = monitors;
        _tracker = tracker;
        _journal = journal ?? new HiddenWindowJournal();
        SyncMonitors();
        CaptureVisibleWindows();
    }

    public int GetActiveWorkspace(IntPtr monitorHandle)
    {
        _activeWorkspacePerMonitor.TryAdd(monitorHandle, 1);
        return _activeWorkspacePerMonitor[monitorHandle];
    }

    public bool IsMonitorDisabled(IntPtr monitorHandle)
    {
        if (_disabledMonitors.Count == 0)
            return false;

        var mon = _monitors.GetMonitorByHandle(monitorHandle);
        return mon is not null && _disabledMonitors.Contains(mon.DeviceName);
    }

    public void ApplyConfig(AppConfig config)
    {
        TargetMode = config.TargetMode;
        WorkspaceCount = config.WorkspaceCount;
        WrapAround = config.WrapAround;

        _ignoredProcesses = new HashSet<string>(
            config.Rules.IgnoredProcesses.Select(NormalizeProcName).Where(s => s.Length > 0),
            StringComparer.OrdinalIgnoreCase);

        _pinnedProcesses = new HashSet<string>(
            config.Rules.PinnedProcesses.Select(NormalizeProcName).Where(s => s.Length > 0),
            StringComparer.OrdinalIgnoreCase);

        _disabledMonitors = new HashSet<string>(
            config.DisabledMonitors.Where(s => !string.IsNullOrWhiteSpace(s)),
            StringComparer.OrdinalIgnoreCase);

        bool wasGlobalScratchpad = _scratchpadConfig.Mode == ScratchpadMode.Global;
        _scratchpadConfig = new ScratchpadConfig
        {
            Enabled = config.Scratchpad.Enabled,
            Mode = config.Scratchpad.Mode,
            WindowOpacity = config.Scratchpad.WindowOpacity,
            DimActiveMonitor = config.Scratchpad.DimActiveMonitor,
            ActiveMonitorDimOpacity = config.Scratchpad.ActiveMonitorDimOpacity,
            DimOtherMonitors = config.Scratchpad.DimOtherMonitors,
            OtherMonitorsDimOpacity = config.Scratchpad.OtherMonitorsDimOpacity,
            BlockBackgroundInteraction = config.Scratchpad.BlockBackgroundInteraction,
            HideOnFullscreenApps = config.Scratchpad.HideOnFullscreenApps,
            SuppressedProcesses = [.. config.Scratchpad.SuppressedProcesses],
            ShowToast = config.Scratchpad.ShowToast,
            ToastPosition = config.Scratchpad.ToastPosition,
            ToastSize = config.Scratchpad.ToastSize,
            ToastDurationMs = config.Scratchpad.ToastDurationMs,
            ToastOpacity = config.Scratchpad.ToastOpacity,
            DisabledMonitors = [.. config.Scratchpad.DisabledMonitors]
        };
        _disabledScratchpadMonitors = new HashSet<string>(
            config.Scratchpad.DisabledMonitors.Where(s => !string.IsNullOrWhiteSpace(s)),
            StringComparer.OrdinalIgnoreCase);
        _suppressedScratchpadProcesses = new HashSet<string>(
            config.Scratchpad.SuppressedProcesses.Select(NormalizeProcName).Where(s => s.Length > 0),
            StringComparer.OrdinalIgnoreCase);

        var previousRules = _workspaceAppRules;
        var nextRules = new Dictionary<string, AppWorkspaceRule>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in config.Rules.WorkspaceApps)
        {
            string proc = NormalizeProcName(rule.ProcessName);
            if (proc.Length == 0) continue;
            nextRules[proc] = new AppWorkspaceRule
            {
                ProcessName = proc,
                Workspace = Math.Clamp(rule.Workspace, 1, WorkspaceCount),
                MonitorDeviceName = rule.MonitorDeviceName?.Trim() ?? string.Empty,
                SwitchToWorkspace = rule.SwitchToWorkspace
            };
        }
        _workspaceAppRules = nextRules;

        SyncMonitors();

        foreach (var monHandle in _activeWorkspacePerMonitor.Keys.ToList())
        {
            if (_activeWorkspacePerMonitor[monHandle] > WorkspaceCount)
                _activeWorkspacePerMonitor[monHandle] = WorkspaceCount;
        }

        foreach (var (hwnd, state) in _windowMap.ToList())
        {
            if (!NativeMethods.IsWindow(hwnd))
            {
                _windowMap.Remove(hwnd);
                _hiddenWindows.Remove(hwnd);
                _manualPinnedWindows.Remove(hwnd);
                continue;
            }

            if (IsMonitorDisabled(state.Monitor))
            {
                if (_hiddenWindows.Remove(hwnd))
                    NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNA);
                _windowMap.Remove(hwnd);
                continue;
            }

            if (state.Workspace > WorkspaceCount)
            {
                _windowMap[hwnd] = (state.Monitor, WorkspaceCount);
                _activeWorkspacePerMonitor.TryAdd(state.Monitor, 1);

                if (_activeWorkspacePerMonitor[state.Monitor] == WorkspaceCount && _hiddenWindows.Remove(hwnd))
                    NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNA);
            }
        }

        foreach (var hwnd in _hiddenWindows.ToList())
        {
            if (!NativeMethods.IsWindow(hwnd))
            {
                _hiddenWindows.Remove(hwnd);
                continue;
            }

            string? proc = WindowTracker.GetProcessName(hwnd);
            if (!string.IsNullOrEmpty(proc) && (_ignoredProcesses.Contains(proc) || _pinnedProcesses.Contains(proc)))
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNA);
                _hiddenWindows.Remove(hwnd);
            }
        }

        ApplyChangedWorkspaceAppRules(previousRules);

        SyncScratchpadAfterConfig(wasGlobalScratchpad);
        SetMode(config.Mode, notify: false);
        SyncHiddenJournal();
    }

    private void ApplyChangedWorkspaceAppRules(Dictionary<string, AppWorkspaceRule> previousRules)
    {
        if (_workspaceAppRules.Count == 0)
            return;

        // Only relocate already-open windows for rules that were newly added or modified
        var changedProcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (proc, rule) in _workspaceAppRules)
        {
            if (!previousRules.TryGetValue(proc, out var prev)
                || prev.Workspace != rule.Workspace
                || !string.Equals(prev.MonitorDeviceName, rule.MonitorDeviceName, StringComparison.OrdinalIgnoreCase))
            {
                changedProcs.Add(proc);
            }
        }

        if (changedProcs.Count == 0)
            return;

        CaptureVisibleWindows();
        PruneClosedWindows();

        var monByDevice = BuildMonitorDeviceMap();

        foreach (var (hwnd, state) in _windowMap.ToList())
        {
            if (!NativeMethods.IsWindow(hwnd) || IsPinned(hwnd))
                continue;

            string? proc = WindowTracker.GetProcessName(hwnd);
            if (string.IsNullOrEmpty(proc) || !changedProcs.Contains(proc))
                continue;

            if (!_workspaceAppRules.TryGetValue(proc, out var rule))
                continue;

            IntPtr targetMon = state.Monitor;
            if (!string.IsNullOrWhiteSpace(rule.MonitorDeviceName)
                && monByDevice.TryGetValue(rule.MonitorDeviceName, out var monObj)
                && !_disabledMonitors.Contains(monObj.DeviceName))
            {
                targetMon = monObj.Handle;
                if (targetMon != state.Monitor)
                    RelocateWindowToMonitor(hwnd, monObj);
            }

            if (IsMonitorDisabled(targetMon))
                continue;

            int targetWs = Math.Clamp(rule.Workspace, 1, WorkspaceCount);
            _activeWorkspacePerMonitor.TryAdd(targetMon, 1);

            _handledAssignedWindows.Add(hwnd);
            _windowMap[hwnd] = (targetMon, targetWs);
            _lastFocusedPerWorkspace[(targetMon, targetWs)] = hwnd;

            if (_activeWorkspacePerMonitor[targetMon] == targetWs)
            {
                if (_hiddenWindows.Remove(hwnd))
                    ShowWindowInternal(hwnd, NativeMethods.SW_SHOWNA);
            }
            else
            {
                if (NativeMethods.IsWindowVisible(hwnd)
                    && NativeMethods.GetWindowRect(hwnd, out var rect)
                    && rect.Width > 0 && rect.Height > 0)
                {
                    _lastKnownRects[hwnd] = rect;
                }

                CacheWindowIdentity(hwnd);
                if (_hiddenWindows.Add(hwnd))
                    ShowWindowInternal(hwnd, NativeMethods.SW_HIDE);
            }
        }
    }

    public void SyncMonitors()
    {
        _monitors.Refresh();
        foreach (var mon in _monitors.Monitors)
        {
            _activeWorkspacePerMonitor.TryAdd(mon.Handle, 1);
        }
    }

    public void HandleDisplaySettingsChanged()
    {
        _monitors.Refresh();
        var validMonitors = _monitors.Monitors.Select(m => m.Handle).ToHashSet();
        var primary = _monitors.GetPrimaryMonitor();
        if (primary is null)
            return;

        _activeWorkspacePerMonitor.TryAdd(primary.Handle, 1);
        int primaryActiveWs = _activeWorkspacePerMonitor[primary.Handle];

        foreach (var (hwnd, state) in _windowMap.ToList())
        {
            if (!NativeMethods.IsWindow(hwnd))
            {
                _windowMap.Remove(hwnd);
                _hiddenWindows.Remove(hwnd);
                _manualPinnedWindows.Remove(hwnd);
                continue;
            }

            if (!validMonitors.Contains(state.Monitor))
            {
                MoveWindowIntoMonitorWorkArea(hwnd, primary);

                if (IsMonitorDisabled(primary.Handle))
                {
                    if (_hiddenWindows.Remove(hwnd))
                        NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNA);
                    UntrackWorkspaceWindow(hwnd);
                }
                else
                {
                    int targetWs = Math.Clamp(state.Workspace, 1, WorkspaceCount);
                    _windowMap[hwnd] = (primary.Handle, targetWs);

                    if (targetWs == primaryActiveWs || IsPinned(hwnd))
                    {
                        if (_hiddenWindows.Remove(hwnd))
                            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNA);
                    }
                }
            }
        }

        foreach (var staleMon in _activeWorkspacePerMonitor.Keys.Where(h => !validMonitors.Contains(h)).ToList())
            _activeWorkspacePerMonitor.Remove(staleMon);

        // Rescue scratchpad windows from disconnected monitors onto the primary monitor
        bool scratchpadChanged = false;
        if (_globalScratchpadOpen && _monitors.Monitors.All(m => IsScratchpadMonitorDisabled(m.Handle)))
        {
            _globalScratchpadOpen = false;
            scratchpadChanged = true;
        }
        foreach (var staleSpMon in _scratchpadOpenByMonitor.Keys.Where(h => !validMonitors.Contains(h)).ToList())
        {
            _scratchpadOpenByMonitor.Remove(staleSpMon);
            scratchpadChanged = true;
        }
        foreach (var (hwnd, ownerMon) in _scratchpadWindows.ToList())
        {
            if (!NativeMethods.IsWindow(hwnd))
            {
                CleanupScratchpadTracking(hwnd);
                continue;
            }

            if (!validMonitors.Contains(ownerMon))
            {
                _scratchpadWindows[hwnd] = primary.Handle;
                MoveWindowIntoMonitorWorkArea(hwnd, primary);

                if (!_scratchpadConfig.Enabled || IsScratchpadMonitorDisabled(primary.Handle))
                {
                    ReleaseWindowFromScratchpadToWorkspace(hwnd, primary.Handle);
                }
                else if (!IsScratchpadOpenForWindow(hwnd, primary.Handle))
                {
                    SetWindowTopmostInternal(hwnd, topmost: false);
                    ShowWindowInternal(hwnd, NativeMethods.SW_HIDE);
                }
                scratchpadChanged = true;
            }
        }

        SyncHiddenJournal();
        if (scratchpadChanged)
            ScratchpadOverlaysChanged?.Invoke();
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

    public int? GetAdjacentWorkspaceNumber(IntPtr monitorHandle, int delta)
    {
        if (delta == 0 || WorkspaceCount < 2 || IsMonitorDisabled(monitorHandle))
            return null;

        _activeWorkspacePerMonitor.TryAdd(monitorHandle, 1);
        int current = _activeWorkspacePerMonitor[monitorHandle];
        int next = current + delta;

        if (WrapAround)
        {
            if (next < 1) next = WorkspaceCount;
            if (next > WorkspaceCount) next = 1;
        }
        else
        {
            if (next < 1 || next > WorkspaceCount)
                return null;
        }

        return next == current ? null : next;
    }

    public bool IsMonitorRunningFullscreenApp(IntPtr monitorHandle)
    {
        var mon = _monitors.GetMonitorByHandle(monitorHandle);
        if (mon is null)
            return false;

        try
        {
            if (NativeMethods.SHQueryUserNotificationState(out int quns) == 0
                && (quns == NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN || quns == NativeMethods.QUNS_PRESENTATION_MODE))
            {
                IntPtr fg = NativeMethods.GetForegroundWindow();
                if (fg != IntPtr.Zero
                    && IsEligibleExternalOnScreenWindow(fg, monitorHandle, forFullscreenCheck: true))
                {
                    return true;
                }
            }
        }
        catch { }

        bool isFullscreen = false;
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!IsEligibleExternalOnScreenWindow(hwnd, monitorHandle, forFullscreenCheck: false))
                return true;

            string? proc = WindowTracker.GetProcessName(hwnd);
            if (!IsEligibleForFullscreenDetection(hwnd, proc))
                return true;

            isFullscreen = IsFullscreenWindowOnMonitor(hwnd, mon);
            return false;
        }, IntPtr.Zero);

        return isFullscreen;
    }

    public void SwitchRelativeWorkspace(int delta)
    {
        SyncMonitors();
        var activeMon = _monitors.GetActiveMonitor(TargetMode);
        if (Mode == WorkspaceMode.Independent && IsMonitorDisabled(activeMon))
            return;

        _activeWorkspacePerMonitor.TryAdd(activeMon, 1);

        int current = _activeWorkspacePerMonitor[activeMon];
        int next = current + delta;

        if (WrapAround)
        {
            if (next < 1) next = WorkspaceCount;
            if (next > WorkspaceCount) next = 1;
        }
        else
        {
            next = Math.Clamp(next, 1, WorkspaceCount);
        }

        SwitchWorkspace(next);
    }

    public void SwitchWorkspace(int targetWorkspace, bool forceNotify = false)
    {
        var activeMon = _monitors.GetActiveMonitor(TargetMode);
        SwitchWorkspaceOnMonitor(activeMon, targetWorkspace, forceNotify);
    }

    public void SwitchWorkspaceOnMonitor(IntPtr targetMonitorHandle, int targetWorkspace, bool forceNotify = false) =>
        SwitchWorkspaceOnMonitorInternal(targetMonitorHandle, targetWorkspace, forceNotify, excludeFromCaptureHwnd: IntPtr.Zero);

    private void SwitchWorkspaceOnMonitorInternal(IntPtr targetMonitorHandle, int targetWorkspace, bool forceNotify = false, IntPtr excludeFromCaptureHwnd = default)
    {
        if (targetWorkspace < 1 || targetWorkspace > WorkspaceCount)
            return;

        SyncMonitors();
        CaptureVisibleWindows(excludeFromCaptureHwnd);
        PruneClosedWindows();

        if (Mode == WorkspaceMode.Global)
        {
            foreach (var mon in _monitors.Monitors)
            {
                if (_disabledMonitors.Contains(mon.DeviceName))
                    continue;

                bool changed = SwitchMonitorWorkspace(mon, targetWorkspace, restoreFocus: mon.Handle == targetMonitorHandle);
                if (changed || forceNotify)
                    WorkspaceSwitched?.Invoke(mon, targetWorkspace, WorkspaceCount, Mode);
            }
        }
        else
        {
            if (IsMonitorDisabled(targetMonitorHandle))
                return;

            var monState = _monitors.GetMonitorByHandle(targetMonitorHandle);
            if (monState is null)
                return;

            SwitchMonitorWorkspace(monState, targetWorkspace, restoreFocus: true);
            WorkspaceSwitched?.Invoke(monState, targetWorkspace, WorkspaceCount, Mode);
        }
    }


    public void SwapWithWorkspace(int targetWorkspace)
    {
        if (targetWorkspace < 1 || targetWorkspace > WorkspaceCount)
            return;

        SyncMonitors();
        var activeMon = _monitors.GetActiveMonitor(TargetMode);
        if (Mode == WorkspaceMode.Independent && IsMonitorDisabled(activeMon))
            return;

        int currentWs = GetActiveWorkspace(activeMon);
        if (currentWs == targetWorkspace)
            return;

        SwapWorkspacesOnMonitor(activeMon, currentWs, targetWorkspace, followActive: true);
    }

    public void SwapWithAdjacentWorkspace(int delta)
    {
        SyncMonitors();
        var activeMon = _monitors.GetActiveMonitor(TargetMode);
        if (Mode == WorkspaceMode.Independent && IsMonitorDisabled(activeMon))
            return;

        int current = GetActiveWorkspace(activeMon);
        int target = current + delta;

        if (WrapAround)
        {
            if (target < 1) target = WorkspaceCount;
            if (target > WorkspaceCount) target = 1;
        }
        else
        {
            target = Math.Clamp(target, 1, WorkspaceCount);
        }

        if (target == current)
            return;

        SwapWorkspacesOnMonitor(activeMon, current, target, followActive: true);
    }

    public void SwapWorkspacesOnMonitor(IntPtr targetMonitorHandle, int wsA, int wsB, bool followActive = true)
    {
        if (wsA < 1 || wsA > WorkspaceCount || wsB < 1 || wsB > WorkspaceCount || wsA == wsB)
            return;

        SyncMonitors();
        CaptureVisibleWindows();
        PruneClosedWindows();

        if (Mode == WorkspaceMode.Global)
        {
            foreach (var mon in _monitors.Monitors)
            {
                if (_disabledMonitors.Contains(mon.DeviceName))
                    continue;

                SwapMonitorWorkspaces(mon, wsA, wsB, followActive, restoreFocus: mon.Handle == targetMonitorHandle);
            }
        }
        else
        {
            if (IsMonitorDisabled(targetMonitorHandle))
                return;

            var monState = _monitors.GetMonitorByHandle(targetMonitorHandle);
            if (monState is null)
                return;

            SwapMonitorWorkspaces(monState, wsA, wsB, followActive, restoreFocus: true);
        }
    }

    private void SwapMonitorWorkspaces(MonitorState monState, int wsA, int wsB, bool followActive, bool restoreFocus)
    {
        var monitor = monState.Handle;
        _activeWorkspacePerMonitor.TryAdd(monitor, 1);
        int currentActive = _activeWorkspacePerMonitor[monitor];

        // Save current focus before mutating
        var fg = NativeMethods.GetForegroundWindow();
        if (fg != IntPtr.Zero && _windowMap.TryGetValue(fg, out var fgState)
            && fgState.Monitor == monitor && fgState.Workspace == currentActive)
        {
            _lastFocusedPerWorkspace[(monitor, currentActive)] = fg;
        }

        // Swap workspace assignments for all non-pinned windows on this monitor
        foreach (var (hwnd, state) in _windowMap.ToList())
        {
            if (state.Monitor != monitor || IsPinned(hwnd))
                continue;

            if (state.Workspace == wsA)
                _windowMap[hwnd] = (monitor, wsB);
            else if (state.Workspace == wsB)
                _windowMap[hwnd] = (monitor, wsA);
        }

        // Swap remembered focus handles
        bool hasA = _lastFocusedPerWorkspace.TryGetValue((monitor, wsA), out var focusA);
        bool hasB = _lastFocusedPerWorkspace.TryGetValue((monitor, wsB), out var focusB);
        if (hasB) _lastFocusedPerWorkspace[(monitor, wsA)] = focusB;
        else _lastFocusedPerWorkspace.Remove((monitor, wsA));

        if (hasA) _lastFocusedPerWorkspace[(monitor, wsB)] = focusA;
        else _lastFocusedPerWorkspace.Remove((monitor, wsB));

        if (followActive)
        {
            if (currentActive == wsA)
                _activeWorkspacePerMonitor[monitor] = wsB;
            else if (currentActive == wsB)
                _activeWorkspacePerMonitor[monitor] = wsA;
        }
        else
        {
            // Keep the active workspace index fixed and swap visible windows on screen
            int activeNow = _activeWorkspacePerMonitor[monitor];
            foreach (var (hwnd, state) in _windowMap)
            {
                if (state.Monitor != monitor || IsPinned(hwnd))
                    continue;

                if (state.Workspace == activeNow)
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

            if (restoreFocus)
                RestoreFocusForWorkspace(monitor, activeNow);
        }

        SyncHiddenJournal();
        WorkspacesSwapped?.Invoke(monitor, wsA, wsB);
        WorkspaceSwitched?.Invoke(monState, _activeWorkspacePerMonitor[monitor], WorkspaceCount, Mode);
    }

    public void MoveActiveWindowToWorkspace(int targetWorkspace)
    {
        if (targetWorkspace < 1 || targetWorkspace > WorkspaceCount)
            return;

        var fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero || !_tracker.IsManageable(fg, _ignoredProcesses))
            return;

        if (IsPinned(fg))
            return;

        var mon = NativeMethods.MonitorFromWindow(fg, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (IsMonitorDisabled(mon))
            return;

        _activeWorkspacePerMonitor.TryAdd(mon, 1);

        if (NativeMethods.GetWindowRect(fg, out var rect))
            _lastKnownRects[fg] = rect;

        _windowMap[fg] = (mon, targetWorkspace);
        _lastFocusedPerWorkspace[(mon, targetWorkspace)] = fg;

        if (_activeWorkspacePerMonitor[mon] != targetWorkspace)
        {
            CacheWindowIdentity(fg);
            NativeMethods.ShowWindow(fg, NativeMethods.SW_HIDE);
            _hiddenWindows.Add(fg);
            SyncHiddenJournal();
            RestoreFocusForWorkspace(mon, _activeWorkspacePerMonitor[mon]);
        }
    }

    public bool MoveWindowToWorkspace(IntPtr hwnd, IntPtr monitorHandle, int targetWorkspace)
    {
        if (targetWorkspace < 1 || targetWorkspace > WorkspaceCount)
            return false;

        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            return false;

        if (IsMonitorDisabled(monitorHandle) || IsPinned(hwnd))
            return false;

        SyncMonitors();
        _activeWorkspacePerMonitor.TryAdd(monitorHandle, 1);

        if (_windowMap.TryGetValue(hwnd, out var existing)
            && existing.Monitor == monitorHandle
            && existing.Workspace == targetWorkspace)
        {
            return false;
        }

        if (existing.Monitor == monitorHandle
            && _lastFocusedPerWorkspace.TryGetValue((monitorHandle, existing.Workspace), out var prevFocused)
            && prevFocused == hwnd)
        {
            _lastFocusedPerWorkspace.Remove((monitorHandle, existing.Workspace));
        }

        if (NativeMethods.IsWindowVisible(hwnd)
            && NativeMethods.GetWindowRect(hwnd, out var rect)
            && rect.Width > 0 && rect.Height > 0)
        {
            _lastKnownRects[hwnd] = rect;
        }

        CacheWindowIdentity(hwnd);
        _windowMap[hwnd] = (monitorHandle, targetWorkspace);
        _lastFocusedPerWorkspace[(monitorHandle, targetWorkspace)] = hwnd;

        int activeWs = _activeWorkspacePerMonitor[monitorHandle];
        if (targetWorkspace == activeWs)
        {
            if (_hiddenWindows.Remove(hwnd))
                ShowWindowInternal(hwnd, NativeMethods.SW_SHOWNA);
        }
        else
        {
            if (_hiddenWindows.Add(hwnd))
                ShowWindowInternal(hwnd, NativeMethods.SW_HIDE);
        }

        SyncHiddenJournal();
        return true;
    }

    public void SwitchWorkspaceAndFocusWindow(IntPtr monitorHandle, int targetWorkspace, IntPtr hwnd)
    {
        if (targetWorkspace < 1 || targetWorkspace > WorkspaceCount)
            return;

        if (hwnd != IntPtr.Zero && NativeMethods.IsWindow(hwnd))
            _lastFocusedPerWorkspace[(monitorHandle, targetWorkspace)] = hwnd;

        int currentWs = GetActiveWorkspace(monitorHandle);
        if (currentWs != targetWorkspace)
        {
            SwitchWorkspaceOnMonitor(monitorHandle, targetWorkspace);
        }

        if (hwnd != IntPtr.Zero && NativeMethods.IsWindow(hwnd))
        {
            if (_hiddenWindows.Remove(hwnd))
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNA);
                SyncHiddenJournal();
            }

            if (NativeMethods.IsIconic(hwnd))
                ShowWindowInternal(hwnd, NativeMethods.SW_RESTORE);

            SetForegroundInternal(hwnd);
        }
    }

    public bool? TogglePinWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            return null;

        bool nowPinned;
        if (_manualPinnedWindows.Contains(hwnd))
        {
            _manualPinnedWindows.Remove(hwnd);
            nowPinned = IsPinned(hwnd);

            if (!nowPinned && _windowMap.TryGetValue(hwnd, out var state))
            {
                _activeWorkspacePerMonitor.TryAdd(state.Monitor, 1);
                if (_activeWorkspacePerMonitor[state.Monitor] != state.Workspace)
                {
                    CacheWindowIdentity(hwnd);
                    if (_hiddenWindows.Add(hwnd))
                        NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
                }
            }
        }
        else
        {
            _manualPinnedWindows.Add(hwnd);
            if (_hiddenWindows.Remove(hwnd))
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNA);
            nowPinned = true;
        }

        SyncHiddenJournal();
        return nowPinned;
    }

    public void MoveActiveWindowToAdjacentMonitor(int delta)
    {
        var fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero || !_tracker.IsManageable(fg, _ignoredProcesses))
            return;

        var currentMonHandle = NativeMethods.MonitorFromWindow(fg, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var sourceMon = _monitors.GetMonitorByHandle(currentMonHandle);
        var targetMon = _monitors.GetAdjacentMonitor(currentMonHandle, delta);
        if (sourceMon is null || targetMon is null || sourceMon.Handle == targetMon.Handle)
            return;

        bool wasMaximized = NativeMethods.IsZoomed(fg);
        if (wasMaximized)
            NativeMethods.ShowWindow(fg, NativeMethods.SW_RESTORE);

        if (NativeMethods.GetWindowRect(fg, out var rect))
        {
            double relX = sourceMon.WorkArea.Width > 0
                ? (rect.Left - sourceMon.WorkArea.Left) / (double)sourceMon.WorkArea.Width
                : 0.1;
            double relY = sourceMon.WorkArea.Height > 0
                ? (rect.Top - sourceMon.WorkArea.Top) / (double)sourceMon.WorkArea.Height
                : 0.1;

            int newW = Math.Min(rect.Width, targetMon.WorkArea.Width);
            int newH = Math.Min(rect.Height, targetMon.WorkArea.Height);
            int newX = targetMon.WorkArea.Left + (int)Math.Round(relX * targetMon.WorkArea.Width);
            int newY = targetMon.WorkArea.Top + (int)Math.Round(relY * targetMon.WorkArea.Height);

            newX = Math.Clamp(newX, targetMon.WorkArea.Left, Math.Max(targetMon.WorkArea.Left, targetMon.WorkArea.Right - newW));
            newY = Math.Clamp(newY, targetMon.WorkArea.Top, Math.Max(targetMon.WorkArea.Top, targetMon.WorkArea.Bottom - newH));

            NativeMethods.SetWindowPos(fg, IntPtr.Zero, newX, newY, newW, newH, NativeMethods.SWP_NOZORDER);
        }

        if (wasMaximized)
            NativeMethods.ShowWindow(fg, NativeMethods.SW_MAXIMIZE);

        if (_disabledMonitors.Contains(targetMon.DeviceName))
        {
            UntrackWorkspaceWindow(fg);
        }
        else
        {
            _activeWorkspacePerMonitor.TryAdd(targetMon.Handle, 1);
            int targetWs = _activeWorkspacePerMonitor[targetMon.Handle];
            _windowMap[fg] = (targetMon.Handle, targetWs);
            _lastFocusedPerWorkspace[(targetMon.Handle, targetWs)] = fg;
        }

        if (NativeMethods.GetWindowRect(fg, out var updatedRect))
            _lastKnownRects[fg] = updatedRect;

        SyncHiddenJournal();
        NativeMethods.SetForegroundWindow(fg);
    }

    public (bool IsPinned, string Title)? TogglePinActiveWindow()
    {
        var fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero || !_tracker.IsManageable(fg, _ignoredProcesses))
            return null;

        string title = WindowTracker.GetWindowTitle(fg);
        bool nowPinned;

        if (_manualPinnedWindows.Contains(fg))
        {
            _manualPinnedWindows.Remove(fg);
            nowPinned = IsPinned(fg);
        }
        else
        {
            _manualPinnedWindows.Add(fg);
            _hiddenWindows.Remove(fg);
            nowPinned = true;
        }

        SyncHiddenJournal();
        return (nowPinned, title);
    }

    public bool IsPinned(IntPtr hwnd)
    {
        if (_manualPinnedWindows.Contains(hwnd))
            return true;

        if (_pinnedProcesses.Count > 0)
        {
            string? proc = WindowTracker.GetProcessName(hwnd);
            if (!string.IsNullOrEmpty(proc) && _pinnedProcesses.Contains(proc))
                return true;
        }

        return false;
    }


    public SingleWorkspacePreviewData? GetPreviewForWorkspace(IntPtr monitorHandle, int workspace)
    {
        if (workspace < 1 || workspace > WorkspaceCount)
            return null;

        SyncMonitors();
        CaptureVisibleWindows();
        PruneClosedWindows();

        if (IsMonitorDisabled(monitorHandle))
            return null;

        var monState = _monitors.GetMonitorByHandle(monitorHandle);
        if (monState is null)
            return null;

        _activeWorkspacePerMonitor.TryAdd(monState.Handle, 1);
        int activeWs = _activeWorkspacePerMonitor[monState.Handle];
        var windows = new List<WindowSnapshot>();

        foreach (var (hwnd, state) in _windowMap)
        {
            if (state.Monitor != monState.Handle || !NativeMethods.IsWindow(hwnd))
                continue;

            bool pinned = IsPinned(hwnd);
            if (!pinned && state.Workspace != workspace)
                continue;

            if (!NativeMethods.GetWindowRect(hwnd, out var rect) || rect.Width <= 0 || rect.Height <= 0)
                rect = _lastKnownRects.GetValueOrDefault(hwnd, monState.WorkArea);

            string title = WindowTracker.GetWindowTitle(hwnd);
            var icon = WindowTracker.GetWindowIcon(hwnd);
            string proc = WindowTracker.GetProcessName(hwnd) ?? string.Empty;
            windows.Add(new WindowSnapshot(hwnd, title, rect, icon, pinned, proc));
        }

        if (windows.Count > 1)
        {
            var zRank = BuildWindowZOrderRanks();
            _lastFocusedPerWorkspace.TryGetValue((monState.Handle, workspace), out var lastFocused);

            windows.Sort((a, b) =>
            {
                if (a.Handle == lastFocused && b.Handle != lastFocused) return -1;
                if (b.Handle == lastFocused && a.Handle != lastFocused) return 1;
                int ra = zRank.GetValueOrDefault(a.Handle, int.MaxValue);
                int rb = zRank.GetValueOrDefault(b.Handle, int.MaxValue);
                return ra.CompareTo(rb);
            });
        }

        return new SingleWorkspacePreviewData(monState, workspace, workspace == activeWs, windows);
    }

    private static Dictionary<IntPtr, int> BuildWindowZOrderRanks()
    {
        var ranks = new Dictionary<IntPtr, int>();
        IntPtr cur = NativeMethods.GetTopWindow(IntPtr.Zero);
        int idx = 0;
        while (cur != IntPtr.Zero && idx < 4096)
        {
            ranks[cur] = idx++;
            cur = NativeMethods.GetWindow(cur, NativeMethods.GW_HWNDNEXT);
        }
        return ranks;
    }

    public WorkspaceOverviewData? GetOverviewForMonitor(IntPtr monitorHandle)
    {
        SyncMonitors();
        CaptureVisibleWindows();
        PruneClosedWindows();

        if (IsMonitorDisabled(monitorHandle))
            return null;

        var monState = _monitors.GetMonitorByHandle(monitorHandle);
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

            bool pinned = IsPinned(hwnd);

            if (!NativeMethods.GetWindowRect(hwnd, out var rect) || rect.Width <= 0 || rect.Height <= 0)
                rect = _lastKnownRects.GetValueOrDefault(hwnd, monState.WorkArea);

            string title = WindowTracker.GetWindowTitle(hwnd);
            var icon = WindowTracker.GetWindowIcon(hwnd);
            string proc = WindowTracker.GetProcessName(hwnd) ?? string.Empty;
            var snapshot = new WindowSnapshot(hwnd, title, rect, icon, pinned, proc);

            if (pinned)
            {
                for (int ws = 1; ws <= WorkspaceCount; ws++)
                    byWorkspace[ws].Add(snapshot);
            }
            else if (byWorkspace.ContainsKey(state.Workspace))
            {
                byWorkspace[state.Workspace].Add(snapshot);
            }
        }

        return new WorkspaceOverviewData(monState, activeWs, WorkspaceCount, Mode, byWorkspace);
    }

    public WorkspaceOverviewData? GetOverviewForActiveMonitor()
    {
        var activeMonHandle = _monitors.GetActiveMonitor(TargetMode);
        return GetOverviewForMonitor(activeMonHandle);
    }


    public SessionState ExportSessionState()
    {
        SyncMonitors();
        CaptureVisibleWindows();
        PruneClosedWindows();

        var state = new SessionState();

        foreach (var mon in _monitors.Monitors)
        {
            if (_disabledMonitors.Contains(mon.DeviceName))
                continue;

            _activeWorkspacePerMonitor.TryAdd(mon.Handle, 1);
            state.ActiveWorkspaceByMonitor[mon.DeviceName] = _activeWorkspacePerMonitor[mon.Handle];
        }

        foreach (var (hwnd, map) in _windowMap)
        {
            if (!NativeMethods.IsWindow(hwnd))
                continue;

            var mon = _monitors.GetMonitorByHandle(map.Monitor);
            if (mon is null || _disabledMonitors.Contains(mon.DeviceName))
                continue;

            string? procName = WindowTracker.GetProcessName(hwnd);
            if (string.IsNullOrWhiteSpace(procName))
                continue;

            state.Windows.Add(new SavedWindowEntry
            {
                ProcessName = procName,
                Title = WindowTracker.GetWindowTitle(hwnd),
                MonitorDeviceName = mon.DeviceName,
                Workspace = Math.Clamp(map.Workspace, 1, WorkspaceCount),
                IsPinned = _manualPinnedWindows.Contains(hwnd),
                IsScratchpad = false
            });
        }

        foreach (var (hwnd, ownerMon) in _scratchpadWindows.ToList())
        {
            if (!NativeMethods.IsWindow(hwnd))
                continue;

            IntPtr effectiveMon = ownerMon;
            if (NativeMethods.IsWindowVisible(hwnd))
            {
                IntPtr liveMon = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
                if (liveMon != IntPtr.Zero)
                    effectiveMon = liveMon;
            }

            var mon = _monitors.GetMonitorByHandle(effectiveMon);
            if (mon is null)
                continue;

            string? procName = WindowTracker.GetProcessName(hwnd);
            if (string.IsNullOrWhiteSpace(procName))
                continue;

            state.Windows.Add(new SavedWindowEntry
            {
                ProcessName = procName,
                Title = WindowTracker.GetWindowTitle(hwnd),
                MonitorDeviceName = mon.DeviceName,
                Workspace = 0,
                IsPinned = false,
                IsScratchpad = true
            });
        }

        return state;
    }

    public void RestoreSessionState(SessionState session)
    {
        if (session is null)
            return;

        SyncMonitors();

        var monByDevice = BuildMonitorDeviceMap();

        foreach (var (deviceName, activeWs) in session.ActiveWorkspaceByMonitor)
        {
            if (monByDevice.TryGetValue(deviceName, out var mon) && !_disabledMonitors.Contains(mon.DeviceName))
                _activeWorkspacePerMonitor[mon.Handle] = Math.Clamp(activeWs, 1, WorkspaceCount);
        }

        var remaining = session.Windows.ToList();
        var visibleWindows = _tracker.GetVisibleManageableWindows(_ignoredProcesses);

        foreach (var (hwnd, currentMonHandle) in visibleWindows)
        {

            string? procName = WindowTracker.GetProcessName(hwnd);
            if (string.IsNullOrWhiteSpace(procName))
                continue;

            string title = WindowTracker.GetWindowTitle(hwnd);
            var currentMon = _monitors.GetMonitorByHandle(currentMonHandle);
            string currentDevice = currentMon?.DeviceName ?? string.Empty;

            // Tiered greedy match so multiple windows of the same app restore accurately
            SavedWindowEntry? match =
                remaining.FirstOrDefault(e =>
                    e.ProcessName.Equals(procName, StringComparison.OrdinalIgnoreCase) &&
                    e.Title.Equals(title, StringComparison.OrdinalIgnoreCase) &&
                    e.MonitorDeviceName.Equals(currentDevice, StringComparison.OrdinalIgnoreCase))
                ?? remaining.FirstOrDefault(e =>
                    e.ProcessName.Equals(procName, StringComparison.OrdinalIgnoreCase) &&
                    e.Title.Equals(title, StringComparison.OrdinalIgnoreCase))
                ?? remaining.FirstOrDefault(e =>
                    e.ProcessName.Equals(procName, StringComparison.OrdinalIgnoreCase) &&
                    e.MonitorDeviceName.Equals(currentDevice, StringComparison.OrdinalIgnoreCase))
                ?? remaining.FirstOrDefault(e =>
                    e.ProcessName.Equals(procName, StringComparison.OrdinalIgnoreCase));

            if (match is null)
                continue;

            remaining.Remove(match);

            IntPtr targetMonHandle = currentMonHandle;
            if (monByDevice.TryGetValue(match.MonitorDeviceName, out var savedMon)
                && !_disabledMonitors.Contains(savedMon.DeviceName))
            {
                targetMonHandle = savedMon.Handle;
                if (targetMonHandle != currentMonHandle)
                    MoveWindowIntoMonitorWorkArea(hwnd, savedMon);
            }

            if (match.IsScratchpad)
            {
                if (_scratchpadConfig.Enabled && !IsScratchpadMonitorDisabled(targetMonHandle))
                {
                    if (NativeMethods.GetWindowRect(hwnd, out var spRect) && spRect.Width > 0 && spRect.Height > 0)
                        _lastKnownRects[hwnd] = spRect;

                    CacheWindowIdentity(hwnd);
                    _windowMap.Remove(hwnd);
                    _hiddenWindows.Remove(hwnd);
                    _manualPinnedWindows.Remove(hwnd);
                    _scratchpadWindows[hwnd] = targetMonHandle;
                    SetWindowTopmostInternal(hwnd, topmost: false);
                    ShowWindowInternal(hwnd, NativeMethods.SW_HIDE);
                }
                continue;
            }

            if (IsMonitorDisabled(targetMonHandle))
                continue;

            if (match.IsPinned)
                _manualPinnedWindows.Add(hwnd);

            int targetWs = Math.Clamp(match.Workspace, 1, WorkspaceCount);
            _activeWorkspacePerMonitor.TryAdd(targetMonHandle, 1);

            if (NativeMethods.GetWindowRect(hwnd, out var rect) && rect.Width > 0 && rect.Height > 0)
                _lastKnownRects[hwnd] = rect;

            _windowMap[hwnd] = (targetMonHandle, targetWs);

            if (!IsPinned(hwnd) && _activeWorkspacePerMonitor[targetMonHandle] != targetWs)
            {
                CacheWindowIdentity(hwnd);
                if (_hiddenWindows.Add(hwnd))
                    NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
            }
        }

        SyncHiddenJournal();
        ScratchpadOverlaysChanged?.Invoke();
    }

    public void RestoreAllWindows()
    {
        foreach (var hwnd in _hiddenWindows.ToList())
        {
            if (NativeMethods.IsWindow(hwnd))
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOW);
        }
        _hiddenWindows.Clear();

        foreach (var hwnd in _scratchpadWindows.Keys.ToList())
        {
            if (NativeMethods.IsWindow(hwnd))
            {
                RestoreScratchpadWindowAppearance(hwnd);
                SetWindowTopmostInternal(hwnd, topmost: false);
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOW);
            }
        }
        _scratchpadWindows.Clear();
        _scratchpadOriginalExStyle.Clear();
        _scratchpadOpenByMonitor.Clear();
        _lastFocusedScratchpadByMonitor.Clear();
        _globalScratchpadOpen = false;
        _lastGlobalFocusedScratchpad = IntPtr.Zero;

        _journal.Clear();
        ScratchpadOverlaysChanged?.Invoke();
    }

    private bool SwitchMonitorWorkspace(MonitorState monState, int targetWorkspace, bool restoreFocus)
    {
        var monitor = monState.Handle;
        _activeWorkspacePerMonitor.TryAdd(monitor, 1);
        int previousWorkspace = _activeWorkspacePerMonitor[monitor];
        if (previousWorkspace == targetWorkspace)
            return false;

        BeforeWorkspaceSwitch?.Invoke(monState, previousWorkspace, targetWorkspace);

        var fg = NativeMethods.GetForegroundWindow();
        if (fg != IntPtr.Zero && _windowMap.TryGetValue(fg, out var fgState)
            && fgState.Monitor == monitor && fgState.Workspace == previousWorkspace)
        {
            _lastFocusedPerWorkspace[(monitor, previousWorkspace)] = fg;
        }

        _activeWorkspacePerMonitor[monitor] = targetWorkspace;

        var toHide = new List<IntPtr>();

        // Pass 1: Reveal incoming & pinned windows first so they start repainting immediately behind the transition overlay
        foreach (var (hwnd, state) in _windowMap)
        {
            if (state.Monitor != monitor)
                continue;

            if (IsPinned(hwnd) || state.Workspace == targetWorkspace)
            {
                if (_hiddenWindows.Remove(hwnd))
                    ShowWindowInternal(hwnd, NativeMethods.SW_SHOWNA);
            }
            else
            {
                toHide.Add(hwnd);
            }
        }

        // Pass 2: Hide outgoing windows
        foreach (var hwnd in toHide)
        {
            // Final safeguard: never hide a visible window that now lives on a disabled or different monitor
            if (NativeMethods.IsWindowVisible(hwnd) && !NativeMethods.IsIconic(hwnd))
            {
                IntPtr liveMon = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
                if (IsMonitorDisabled(liveMon))
                {
                    UntrackWorkspaceWindow(hwnd);
                    continue;
                }
                if (liveMon != IntPtr.Zero && liveMon != monitor)
                    continue;
            }

            if (NativeMethods.GetWindowRect(hwnd, out var rect) && rect.Width > 0 && rect.Height > 0)
                _lastKnownRects[hwnd] = rect;

            CacheWindowIdentity(hwnd);
            if (_hiddenWindows.Add(hwnd))
                ShowWindowInternal(hwnd, NativeMethods.SW_HIDE);
        }

        SyncHiddenJournal();

        if (restoreFocus)
            RestoreFocusForWorkspace(monitor, targetWorkspace);

        return true;
    }

    private bool RestoreFocusForWorkspace(IntPtr monitor, int workspace, IntPtr excludeHwnd = default)
    {
        if (_lastFocusedPerWorkspace.TryGetValue((monitor, workspace), out var lastHwnd)
            && lastHwnd != excludeHwnd
            && NativeMethods.IsWindow(lastHwnd)
            && NativeMethods.IsWindowVisible(lastHwnd)
            && !NativeMethods.IsIconic(lastHwnd))
        {
            SetForegroundInternal(lastHwnd);
            return true;
        }

        var fallback = _windowMap
            .Where(kv => kv.Key != excludeHwnd
                && kv.Value.Monitor == monitor
                && (kv.Value.Workspace == workspace || IsPinned(kv.Key))
                && NativeMethods.IsWindow(kv.Key)
                && NativeMethods.IsWindowVisible(kv.Key)
                && !NativeMethods.IsIconic(kv.Key))
            .Select(kv => kv.Key)
            .FirstOrDefault();

        if (fallback != IntPtr.Zero)
        {
            SetForegroundInternal(fallback);
            return true;
        }

        return false;
    }

    private Dictionary<string, MonitorState> BuildMonitorDeviceMap()
    {
        var map = new Dictionary<string, MonitorState>(StringComparer.OrdinalIgnoreCase);
        foreach (var mon in _monitors.Monitors)
        {
            if (!string.IsNullOrWhiteSpace(mon.DeviceName))
                map[mon.DeviceName] = mon;
        }
        return map;
    }

    private static void MoveWindowIntoMonitorWorkArea(IntPtr hwnd, MonitorState target)
    {
        if (!NativeMethods.GetWindowRect(hwnd, out var rect))
            return;

        int availW = target.WorkArea.Width;
        int availH = target.WorkArea.Height;
        if (availW <= 0 || availH <= 0)
            return;

        int minW = Math.Min(200, availW);
        int minH = Math.Min(150, availH);
        int w = Math.Clamp(rect.Width, minW, availW);
        int h = Math.Clamp(rect.Height, minH, availH);
        int x = target.WorkArea.Left + (availW - w) / 2;
        int y = target.WorkArea.Top + (availH - h) / 2;

        NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
    }

    private void CaptureVisibleWindows(IntPtr excludeHwnd = default)
    {
        foreach (var (hwnd, mon) in _tracker.GetVisibleManageableWindows(_ignoredProcesses))
        {
            if (hwnd == excludeHwnd)
                continue;

            // Never clobber a hidden window or pull a scratchpad window into regular workspaces 1..N
            if (_hiddenWindows.Contains(hwnd) || _scratchpadWindows.ContainsKey(hwnd))
                continue;

            bool isMinimized = NativeMethods.IsIconic(hwnd);

            // Release windows moved onto a monitor where Workspaces is disabled so switching
            // workspaces on their previous monitor will never hide them.
            if (IsMonitorDisabled(mon))
            {
                if (!isMinimized)
                    UntrackWorkspaceWindow(hwnd);
                continue;
            }

            // Avoid reassigning a minimized window based on off-screen minimized coordinates
            if (isMinimized && _windowMap.ContainsKey(hwnd))
                continue;

            _activeWorkspacePerMonitor.TryAdd(mon, 1);
            int currentWs = _activeWorkspacePerMonitor[mon];
            _windowMap[hwnd] = (mon, currentWs);
            if (!isMinimized && NativeMethods.GetWindowRect(hwnd, out var rect) && rect.Width > 0 && rect.Height > 0)
                _lastKnownRects[hwnd] = rect;
        }
    }

    private void UntrackWorkspaceWindow(IntPtr hwnd)
    {
        _windowMap.Remove(hwnd);
        _hiddenWindows.Remove(hwnd);
        _lastKnownRects.Remove(hwnd);
        foreach (var key in _lastFocusedPerWorkspace.Where(kv => kv.Value == hwnd).Select(kv => kv.Key).ToList())
            _lastFocusedPerWorkspace.Remove(key);
    }

    private void PruneClosedWindows()
    {
        bool hiddenChanged = false;
        foreach (var hwnd in _windowMap.Keys.Where(h => !NativeMethods.IsWindow(h)).ToList())
        {
            _windowMap.Remove(hwnd);
            _lastKnownRects.Remove(hwnd);
            _windowIdentityCache.Remove(hwnd);
            _handledAssignedWindows.Remove(hwnd);
            _recentInternalOps.Remove(hwnd);
            if (_hiddenWindows.Remove(hwnd))
                hiddenChanged = true;
            _manualPinnedWindows.Remove(hwnd);
        }

        bool scratchpadPruned = false;
        foreach (var hwnd in _scratchpadWindows.Keys.Where(h => !NativeMethods.IsWindow(h)).ToList())
        {
            CleanupScratchpadTracking(hwnd);
            scratchpadPruned = true;
        }

        if (scratchpadPruned)
            CloseEmptyOpenScratchpads();

        if (hiddenChanged || scratchpadPruned)
            SyncHiddenJournal();
    }


    // =========================================================================
    // SCRATCHPAD (Mini Virtual Desktop Overlay — Isolated from Workspaces 1..N)
    // =========================================================================

    public bool IsScratchpadMonitorDisabled(IntPtr monitorHandle)
    {
        if (_disabledScratchpadMonitors.Count == 0)
            return false;

        var mon = _monitors.GetMonitorByHandle(monitorHandle);
        return mon is not null && _disabledScratchpadMonitors.Contains(mon.DeviceName);
    }

    public bool IsScratchpadOpenOnMonitor(IntPtr monitorHandle)
    {
        if (!_scratchpadConfig.Enabled || IsScratchpadMonitorDisabled(monitorHandle))
            return false;

        return _scratchpadConfig.Mode == ScratchpadMode.Global
            ? _globalScratchpadOpen
            : _scratchpadOpenByMonitor.TryGetValue(monitorHandle, out bool open) && open;
    }

    public HashSet<IntPtr> GetOpenScratchpadMonitors()
    {
        var open = new HashSet<IntPtr>();
        if (!_scratchpadConfig.Enabled)
            return open;

        if (_scratchpadConfig.Mode == ScratchpadMode.Global)
        {
            if (_globalScratchpadOpen)
            {
                foreach (var mon in _monitors.Monitors)
                {
                    if (!IsScratchpadMonitorDisabled(mon.Handle))
                        open.Add(mon.Handle);
                }
            }
        }
        else
        {
            foreach (var (mon, isOpen) in _scratchpadOpenByMonitor)
            {
                if (isOpen && !IsScratchpadMonitorDisabled(mon))
                    open.Add(mon);
            }
        }
        return open;
    }

    public int GetScratchpadWindowCount(IntPtr monitorHandle)
    {
        PruneClosedWindows();
        if (_scratchpadConfig.Mode == ScratchpadMode.Global)
            return _scratchpadWindows.Count(kv => !IsScratchpadMonitorDisabled(kv.Value));

        return _scratchpadWindows.Count(kv => kv.Value == monitorHandle);
    }

    public (bool IsOpen, int WindowCount, bool Disabled, string? SuppressedReason, IntPtr TargetMonitor)? ToggleScratchpadOnActiveMonitor()
    {
        SyncMonitors();
        IntPtr activeMon = _monitors.GetActiveMonitor(TargetMode);

        // In Independent mode, if FocusedWindow targeting points at a monitor currently occupied by a fullscreen game
        // while the user moved their cursor onto a different (non-fullscreen) side monitor, honor the cursor's monitor
        // so the side monitor's independent scratchpad can still open freely.
        if (_scratchpadConfig.Mode == ScratchpadMode.Independent
            && TargetMode == MonitorTargetMode.FocusedWindow
            && IsMonitorSuppressedForScratchpad(activeMon)
            && NativeMethods.GetCursorPos(out var cursorPt))
        {
            IntPtr cursorMon = NativeMethods.MonitorFromPoint(cursorPt, NativeMethods.MONITOR_DEFAULTTONEAREST);
            if (cursorMon != IntPtr.Zero
                && cursorMon != activeMon
                && !IsScratchpadMonitorDisabled(cursorMon)
                && !IsMonitorSuppressedForScratchpad(cursorMon))
            {
                activeMon = cursorMon;
            }
        }

        return ToggleScratchpadOnMonitor(activeMon);
    }

    public (bool IsOpen, int WindowCount, bool Disabled, string? SuppressedReason, IntPtr TargetMonitor)? ToggleScratchpadOnMonitor(IntPtr monitorHandle)
    {
        SyncMonitors();
        PruneClosedWindows();

        if (!_scratchpadConfig.Enabled)
            return (false, 0, true, null, monitorHandle);

        if (_scratchpadConfig.Mode == ScratchpadMode.Global)
        {
            bool anyEnabledMonitor = _monitors.Monitors.Any(m => !IsScratchpadMonitorDisabled(m.Handle));
            if (!anyEnabledMonitor)
                return (false, 0, true, null, monitorHandle);

            if (_globalScratchpadOpen)
            {
                CloseGlobalScratchpad(monitorHandle);
                return (false, GetScratchpadWindowCount(monitorHandle), false, null, monitorHandle);
            }

            string? reason = GetScratchpadSuppressionReasonForTarget(monitorHandle);
            if (reason is not null)
                return (false, GetScratchpadWindowCount(monitorHandle), false, reason, monitorHandle);

            int totalCount = GetScratchpadWindowCount(monitorHandle);
            if (totalCount == 0)
                return (false, 0, false, null, monitorHandle);

            OpenGlobalScratchpad(preferredMonitorHandle: monitorHandle);
            return (true, totalCount, false, null, monitorHandle);
        }

        // Independent mode: strictly evaluated ONLY against monitorHandle (never blocked by fullscreen apps on other screens)
        if (IsScratchpadMonitorDisabled(monitorHandle))
            return (false, 0, true, null, monitorHandle);

        if (IsScratchpadOpenOnMonitor(monitorHandle))
        {
            CloseScratchpadOnMonitor(monitorHandle);
            return (false, GetScratchpadWindowCount(monitorHandle), false, null, monitorHandle);
        }

        string? monReason = GetMonitorSuppressionReason(monitorHandle);
        if (monReason is not null)
            return (false, GetScratchpadWindowCount(monitorHandle), false, monReason, monitorHandle);

        int count = GetScratchpadWindowCount(monitorHandle);
        if (count == 0)
            return (false, 0, false, null, monitorHandle);

        OpenScratchpadOnMonitor(monitorHandle);
        return (true, count, false, null, monitorHandle);
    }

    public List<MonitorState> GetToastTargetMonitors(IntPtr preferredMonitorHandle, ScratchpadMode? modeOverride = null)
    {
        SyncMonitors();

        IntPtr targetHandle = IntPtr.Zero;
        if (NativeMethods.GetCursorPos(out var pt))
            targetHandle = NativeMethods.MonitorFromPoint(pt, NativeMethods.MONITOR_DEFAULTTONEAREST);

        if (targetHandle == IntPtr.Zero)
            targetHandle = preferredMonitorHandle != IntPtr.Zero
                ? preferredMonitorHandle
                : _monitors.GetActiveMonitor(TargetMode);

        var mon = _monitors.GetMonitorByHandle(targetHandle);
        return mon is not null ? [mon] : [];
    }

    public List<IntPtr> GetAllOpenScratchpadWindows()
    {
        var result = new List<IntPtr>();
        var openMons = GetOpenScratchpadMonitors();
        if (openMons.Count == 0)
            return result;

        foreach (var (hwnd, ownerMon) in _scratchpadWindows)
        {
            if (openMons.Contains(ownerMon) && NativeMethods.IsWindow(hwnd) && NativeMethods.IsWindowVisible(hwnd))
                result.Add(hwnd);
        }
        return result;
    }

    public bool IsMonitorSuppressedForScratchpad(IntPtr monitorHandle) =>
        GetMonitorSuppressionReason(monitorHandle) is not null;

    public string? GetMonitorSuppressionReason(IntPtr monitorHandle)
    {
        if (!_scratchpadConfig.HideOnFullscreenApps && _suppressedScratchpadProcesses.Count == 0)
            return null;

        var mon = _monitors.GetMonitorByHandle(monitorHandle);
        if (mon is null)
            return null;

        // Fast check: Direct3D exclusive fullscreen or presentation mode on the foreground monitor
        if (_scratchpadConfig.HideOnFullscreenApps)
        {
            try
            {
                if (NativeMethods.SHQueryUserNotificationState(out int quns) == 0
                    && (quns == NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN || quns == NativeMethods.QUNS_PRESENTATION_MODE))
                {
                    IntPtr fg = NativeMethods.GetForegroundWindow();
                    if (fg != IntPtr.Zero
                        && IsEligibleExternalOnScreenWindow(fg, monitorHandle, forFullscreenCheck: true))
                    {
                        string proc = WindowTracker.GetProcessName(fg) ?? "Fullscreen app";
                        return $"Fullscreen: {proc}";
                    }
                }
            }
            catch { }
        }

        string? reason = null;
        bool checkedTopAppForFullscreen = false;

        // EnumWindows iterates strictly in top-to-bottom Z-order:
        // - Excluded processes match any visible non-overlay window on the monitor.
        // - Fullscreen detection checks ONLY the topmost visible non-overlay app window on this monitor,
        //   preventing click-through GPU overlays (NVIDIA GeForce Overlay, Game Bar, etc.) and buried windows
        //   from ever falsely suppressing the scratchpad.
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!IsEligibleExternalOnScreenWindow(hwnd, monitorHandle, forFullscreenCheck: false))
                return true;

            string? proc = WindowTracker.GetProcessName(hwnd);
            if (_suppressedScratchpadProcesses.Count > 0
                && !string.IsNullOrEmpty(proc)
                && _suppressedScratchpadProcesses.Contains(NormalizeProcName(proc)))
            {
                reason = $"Excluded app: {proc}";
                return false;
            }

            if (_scratchpadConfig.HideOnFullscreenApps && !checkedTopAppForFullscreen)
            {
                if (IsEligibleForFullscreenDetection(hwnd, proc))
                {
                    checkedTopAppForFullscreen = true;
                    if (IsFullscreenWindowOnMonitor(hwnd, mon))
                    {
                        reason = $"Fullscreen: {proc ?? "App"}";
                        return false;
                    }
                }
            }

            if (_suppressedScratchpadProcesses.Count == 0 && checkedTopAppForFullscreen)
                return false;

            return true;
        }, IntPtr.Zero);

        return reason;
    }

    public bool IsScratchpadSuppressedForTarget(IntPtr monitorHandle) =>
        GetScratchpadSuppressionReasonForTarget(monitorHandle) is not null;

    public string? GetScratchpadSuppressionReasonForTarget(IntPtr monitorHandle)
    {
        if (!_scratchpadConfig.HideOnFullscreenApps && _suppressedScratchpadProcesses.Count == 0)
            return null;

        SyncMonitors();

        if (_scratchpadConfig.Mode == ScratchpadMode.Global)
        {
            foreach (var mon in _monitors.Monitors)
            {
                string? r = GetMonitorSuppressionReason(mon.Handle);
                if (r is not null)
                    return r;
            }
            return null;
        }

        return GetMonitorSuppressionReason(monitorHandle);
    }

    public bool EnforceScratchpadSuppression()
    {
        if (!_scratchpadConfig.Enabled)
            return false;

        var openMons = GetOpenScratchpadMonitors();
        if (openMons.Count == 0)
            return false;

        if (!_scratchpadConfig.HideOnFullscreenApps && _suppressedScratchpadProcesses.Count == 0)
            return false;

        if (_scratchpadConfig.Mode == ScratchpadMode.Global)
        {
            if (IsScratchpadSuppressedForTarget(IntPtr.Zero))
            {
                CloseGlobalScratchpad(IntPtr.Zero);
                return true;
            }
            return false;
        }

        bool hidAny = false;
        foreach (var mon in openMons.ToList())
        {
            if (IsMonitorSuppressedForScratchpad(mon))
            {
                CloseScratchpadOnMonitor(mon);
                hidAny = true;
            }
        }
        return hidAny;
    }

    private bool IsEligibleExternalOnScreenWindow(IntPtr hwnd, IntPtr targetMonitorHandle, bool forFullscreenCheck)
    {
        if (hwnd == IntPtr.Zero || _scratchpadWindows.ContainsKey(hwnd))
            return false;

        if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
            return false;

        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == _currentPid)
            return false;

        if (NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER) != IntPtr.Zero)
            return false;

        // Filter out click-through overlays (NVIDIA GeForce Overlay, Discord overlay, Game Bar, etc.),
        // tool windows, and non-activating helper surfaces.
        long exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        if ((exStyle & (NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_NOACTIVATE)) != 0)
            return false;

        if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            return false;

        if (!NativeMethods.GetWindowRect(hwnd, out var rect) || rect.Width <= 0 || rect.Height <= 0)
            return false;

        if (NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST) != targetMonitorHandle)
            return false;

        var sb = new System.Text.StringBuilder(128);
        NativeMethods.GetClassName(hwnd, sb, sb.Capacity);
        if (ShellIgnoreClasses.Contains(sb.ToString()))
            return false;

        if (forFullscreenCheck)
        {
            string? proc = WindowTracker.GetProcessName(hwnd);
            if (!IsEligibleForFullscreenDetection(hwnd, proc))
                return false;
        }

        return true;
    }

    private static bool IsEligibleForFullscreenDetection(IntPtr hwnd, string? procName)
    {
        // Ignore untitled background helper windows unless they currently hold foreground focus
        if (NativeMethods.GetWindowTextLength(hwnd) == 0 && hwnd != NativeMethods.GetForegroundWindow())
            return false;

        if (!string.IsNullOrEmpty(procName) && OverlayIgnoreProcesses.Contains(NormalizeProcName(procName)))
            return false;

        return true;
    }

    private static bool IsFullscreenWindowOnMonitor(IntPtr hwnd, MonitorState mon)
    {
        // Prefer DWMWA_EXTENDED_FRAME_BOUNDS so invisible 8px DWM resize borders on normal maximized
        // windows don't look like they extend across the full monitor bounds.
        if (NativeMethods.DwmGetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS,
                out NativeMethods.RECT rect,
                Marshal.SizeOf<NativeMethods.RECT>()) != 0)
        {
            if (!NativeMethods.GetWindowRect(hwnd, out rect))
                return false;
        }

        const int tolerance = 2;
        bool coversFullMonitor =
            rect.Left <= mon.Bounds.Left + tolerance &&
            rect.Top <= mon.Bounds.Top + tolerance &&
            rect.Right >= mon.Bounds.Right - tolerance &&
            rect.Bottom >= mon.Bounds.Bottom - tolerance;

        if (!coversFullMonitor)
            return false;

        bool hasVisibleTaskbar =
            (mon.Bounds.Width - mon.WorkArea.Width) > 8 ||
            (mon.Bounds.Height - mon.WorkArea.Height) > 8;

        if (hasVisibleTaskbar)
        {
            // Monitor has a visible taskbar; a visible frame covering full Bounds genuinely covers the taskbar
            return true;
        }

        // Monitor has no taskbar (or auto-hide taskbar): a maximized window (including custom-chrome Electron/WPF apps)
        // is NOT a fullscreen app; real fullscreen games & F11 fullscreen clear WS_MAXIMIZE and border styles.
        if (NativeMethods.IsZoomed(hwnd))
            return false;

        long style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE).ToInt64();
        bool hasCaption = (style & NativeMethods.WS_CAPTION) == NativeMethods.WS_CAPTION;
        bool hasThickFrame = (style & NativeMethods.WS_THICKFRAME) != 0;

        return !hasCaption && !hasThickFrame;
    }

    public (bool AddedToScratchpad, string Title, int Count)? ToggleActiveWindowScratchpad()
    {
        if (!_scratchpadConfig.Enabled)
            return null;

        SyncMonitors();
        PruneClosedWindows();

        IntPtr hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == IntPtr.Zero || (!_scratchpadWindows.ContainsKey(hwnd) && !_tracker.IsManageable(hwnd, _ignoredProcesses)))
        {
            if (_lastKnownForegroundWindow != IntPtr.Zero
                && NativeMethods.IsWindow(_lastKnownForegroundWindow)
                && (_scratchpadWindows.ContainsKey(_lastKnownForegroundWindow) || _tracker.IsManageable(_lastKnownForegroundWindow, _ignoredProcesses)))
            {
                hwnd = _lastKnownForegroundWindow;
            }
            else
            {
                return null;
            }
        }

        string title = WindowTracker.GetWindowTitle(hwnd);

        // If already in scratchpad -> pull back out into the current workspace WITHOUT focusing the moved app
        if (_scratchpadWindows.TryGetValue(hwnd, out var ownerMon))
        {
            IntPtr mon = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            if (mon == IntPtr.Zero) mon = ownerMon;

            ReleaseWindowFromScratchpadToWorkspace(hwnd, mon, focusReleasedWindow: false);
            CloseEmptyOpenScratchpads();

            if (_lastKnownForegroundWindow == hwnd)
                _lastKnownForegroundWindow = IntPtr.Zero;

            // Explicitly move focus away from the released window
            if (GetOpenScratchpadMonitors().Count > 0)
            {
                if (!RefocusActiveScratchpad(mon, excludeHwnd: hwnd))
                    DefocusWindow(hwnd);
            }
            else
            {
                if (!RestoreFocusForWorkspace(mon, GetActiveWorkspace(mon), excludeHwnd: hwnd))
                    DefocusWindow(hwnd);
            }

            SyncHiddenJournal();
            ScratchpadOverlaysChanged?.Invoke();
            return (false, title, GetScratchpadWindowCount(mon));
        }

        // Otherwise -> stash into scratchpad on this window's own monitor WITHOUT focusing the moved app
        IntPtr targetMon = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (targetMon == IntPtr.Zero)
            targetMon = _monitors.GetActiveMonitor(TargetMode);

        if (IsScratchpadMonitorDisabled(targetMon))
            return null;

        // Remove from regular workspaces & pinning
        _windowMap.Remove(hwnd);
        _hiddenWindows.Remove(hwnd);
        _manualPinnedWindows.Remove(hwnd);
        foreach (var key in _lastFocusedPerWorkspace.Where(kv => kv.Value == hwnd).Select(kv => kv.Key).ToList())
            _lastFocusedPerWorkspace.Remove(key);

        if (_lastKnownForegroundWindow == hwnd)
            _lastKnownForegroundWindow = IntPtr.Zero;

        if (NativeMethods.GetWindowRect(hwnd, out var rect) && rect.Width > 0 && rect.Height > 0)
            _lastKnownRects[hwnd] = rect;

        CacheWindowIdentity(hwnd);
        _scratchpadWindows[hwnd] = targetMon;

        bool isOpenNow = IsScratchpadOpenOnMonitor(targetMon);
        if (isOpenNow)
        {
            ApplyScratchpadWindowOpacity(hwnd);
            SetWindowTopmostInternal(hwnd, topmost: true);
            ShowWindowInternal(hwnd, NativeMethods.SW_SHOWNA);

            // Move focus away from the newly added scratchpad app so it is not left focused
            bool refocused;
            if (_scratchpadConfig.BlockBackgroundInteraction)
            {
                refocused = RefocusActiveScratchpad(targetMon, excludeHwnd: hwnd);
            }
            else
            {
                refocused = RestoreFocusForWorkspace(targetMon, GetActiveWorkspace(targetMon), excludeHwnd: hwnd)
                    || RefocusActiveScratchpad(targetMon, excludeHwnd: hwnd);
            }

            if (!refocused)
                DefocusWindow(hwnd);
        }
        else
        {
            _lastFocusedScratchpadByMonitor[targetMon] = hwnd;
            _lastGlobalFocusedScratchpad = hwnd;
            SetWindowTopmostInternal(hwnd, topmost: false);
            ShowWindowInternal(hwnd, NativeMethods.SW_HIDE);

            if (!RestoreFocusForWorkspace(targetMon, GetActiveWorkspace(targetMon), excludeHwnd: hwnd))
                DefocusWindow(hwnd);
        }

        SyncHiddenJournal();
        ScratchpadOverlaysChanged?.Invoke();
        return (true, title, GetScratchpadWindowCount(targetMon));
    }

    public void RaiseOpenScratchpadWindows(IntPtr monitorHandle)
    {
        if (!IsScratchpadOpenOnMonitor(monitorHandle))
            return;

        foreach (var hwnd in GetScratchpadWindowsOnSpecificMonitor(monitorHandle))
        {
            if (NativeMethods.IsWindow(hwnd) && NativeMethods.IsWindowVisible(hwnd))
                SetWindowTopmostInternal(hwnd, topmost: true);
        }
    }

    public bool RefocusActiveScratchpad(IntPtr preferredMonitor = default, IntPtr excludeHwnd = default)
    {
        if (!_scratchpadConfig.Enabled)
            return false;

        var openMons = GetOpenScratchpadMonitors();
        if (openMons.Count == 0)
            return false;

        foreach (var mon in openMons)
            RaiseOpenScratchpadWindows(mon);

        IntPtr toFocus = IntPtr.Zero;

        if (preferredMonitor != IntPtr.Zero && openMons.Contains(preferredMonitor))
        {
            if (_lastFocusedScratchpadByMonitor.TryGetValue(preferredMonitor, out var lastMonWin)
                && lastMonWin != excludeHwnd
                && IsLivingVisibleScratchpadWindow(lastMonWin))
            {
                toFocus = lastMonWin;
            }
            else
            {
                toFocus = GetScratchpadWindowsOnSpecificMonitor(preferredMonitor)
                    .FirstOrDefault(h => h != excludeHwnd && IsLivingVisibleScratchpadWindow(h));
            }
        }

        if (toFocus == IntPtr.Zero && _lastGlobalFocusedScratchpad != excludeHwnd && IsLivingVisibleScratchpadWindow(_lastGlobalFocusedScratchpad))
            toFocus = _lastGlobalFocusedScratchpad;

        if (toFocus == IntPtr.Zero)
            toFocus = _scratchpadWindows.Keys.FirstOrDefault(h => h != excludeHwnd && IsLivingVisibleScratchpadWindow(h));

        if (toFocus != IntPtr.Zero)
        {
            SetForegroundInternal(toFocus);
            ScratchpadZOrderNeedsSync?.Invoke();
            return true;
        }

        ScratchpadZOrderNeedsSync?.Invoke();
        return false;
    }

    private void DefocusWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || NativeMethods.GetForegroundWindow() != hwnd)
            return;

        IntPtr desktop = NativeMethods.FindWindow("Progman", null);
        if (desktop == IntPtr.Zero)
            desktop = NativeMethods.FindWindow("Shell_TrayWnd", null);

        if (desktop != IntPtr.Zero && desktop != hwnd)
            SetForegroundInternal(desktop);
    }

    private bool IsLivingVisibleScratchpadWindow(IntPtr hwnd) =>
        hwnd != IntPtr.Zero
        && _scratchpadWindows.ContainsKey(hwnd)
        && NativeMethods.IsWindow(hwnd)
        && NativeMethods.IsWindowVisible(hwnd);

    private void OpenGlobalScratchpad(IntPtr preferredMonitorHandle = default, IntPtr preferredFocusHwnd = default)
    {
        // Extended multi-monitor global scratchpad: every stashed window stays on its own monitor!
        var windows = _scratchpadWindows
            .Where(kv => NativeMethods.IsWindow(kv.Key) && !IsScratchpadMonitorDisabled(kv.Value))
            .Select(kv => (Hwnd: kv.Key, Monitor: kv.Value))
            .ToList();

        if (windows.Count == 0)
        {
            _globalScratchpadOpen = false;
            return;
        }

        _globalScratchpadOpen = true;

        // Notify App first so dim/shield overlays appear UNDERNEATH the topmost scratchpad windows
        ScratchpadOverlaysChanged?.Invoke();

        foreach (var (hwnd, _) in windows)
        {
            ApplyScratchpadWindowOpacity(hwnd);
            ShowWindowInternal(hwnd, NativeMethods.SW_SHOWNA);
            if (NativeMethods.IsIconic(hwnd))
                ShowWindowInternal(hwnd, NativeMethods.SW_RESTORE);
            SetWindowTopmostInternal(hwnd, topmost: true);
        }

        IntPtr toFocus = IntPtr.Zero;
        if (preferredFocusHwnd != IntPtr.Zero && windows.Any(w => w.Hwnd == preferredFocusHwnd))
            toFocus = preferredFocusHwnd;
        else if (preferredMonitorHandle != IntPtr.Zero
            && _lastFocusedScratchpadByMonitor.TryGetValue(preferredMonitorHandle, out var monLast)
            && windows.Any(w => w.Hwnd == monLast))
            toFocus = monLast;
        else if (_lastGlobalFocusedScratchpad != IntPtr.Zero && windows.Any(w => w.Hwnd == _lastGlobalFocusedScratchpad))
            toFocus = _lastGlobalFocusedScratchpad;
        else if (preferredMonitorHandle != IntPtr.Zero && windows.Any(w => w.Monitor == preferredMonitorHandle))
            toFocus = windows.First(w => w.Monitor == preferredMonitorHandle).Hwnd;
        else
            toFocus = windows[0].Hwnd;

        if (toFocus != IntPtr.Zero && NativeMethods.IsWindow(toFocus))
            SetForegroundInternal(toFocus);

        ScratchpadZOrderNeedsSync?.Invoke();
        SyncHiddenJournal();
    }

    private void CloseGlobalScratchpad(IntPtr activeMonitorHandle)
    {
        var fg = NativeMethods.GetForegroundWindow();
        if (fg != IntPtr.Zero && _scratchpadWindows.ContainsKey(fg))
        {
            _lastGlobalFocusedScratchpad = fg;
            IntPtr fgMon = NativeMethods.MonitorFromWindow(fg, NativeMethods.MONITOR_DEFAULTTONEAREST);
            if (fgMon != IntPtr.Zero)
                _lastFocusedScratchpadByMonitor[fgMon] = fg;
        }

        _globalScratchpadOpen = false;

        foreach (var hwnd in _scratchpadWindows.Keys.ToList())
        {
            if (!NativeMethods.IsWindow(hwnd))
                continue;

            // Update remembered monitor in case the user dragged the window to another display while scratchpad was open
            if (NativeMethods.IsWindowVisible(hwnd))
            {
                IntPtr liveMon = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
                if (liveMon != IntPtr.Zero && !IsScratchpadMonitorDisabled(liveMon))
                    _scratchpadWindows[hwnd] = liveMon;

                if (NativeMethods.GetWindowRect(hwnd, out var rect) && rect.Width > 0 && rect.Height > 0)
                    _lastKnownRects[hwnd] = rect;
            }

            CacheWindowIdentity(hwnd);
            SetWindowTopmostInternal(hwnd, topmost: false);
            ShowWindowInternal(hwnd, NativeMethods.SW_HIDE);
        }

        ScratchpadOverlaysChanged?.Invoke();
        SyncHiddenJournal();

        if (activeMonitorHandle != IntPtr.Zero)
            RestoreFocusForWorkspace(activeMonitorHandle, GetActiveWorkspace(activeMonitorHandle));
    }

    private void OpenScratchpadOnMonitor(IntPtr targetMonHandle, IntPtr preferredFocusHwnd = default)
    {
        var targetMon = _monitors.GetMonitorByHandle(targetMonHandle);
        if (targetMon is null || IsScratchpadMonitorDisabled(targetMonHandle))
            return;

        var windows = GetScratchpadWindowsOnSpecificMonitor(targetMonHandle);
        if (windows.Count == 0)
        {
            _scratchpadOpenByMonitor[targetMonHandle] = false;
            return;
        }

        _scratchpadOpenByMonitor[targetMonHandle] = true;

        // Notify App first so dim/shield overlays appear UNDERNEATH the topmost scratchpad windows
        ScratchpadOverlaysChanged?.Invoke();

        foreach (var hwnd in windows)
        {
            ApplyScratchpadWindowOpacity(hwnd);
            ShowWindowInternal(hwnd, NativeMethods.SW_SHOWNA);
            if (NativeMethods.IsIconic(hwnd))
                ShowWindowInternal(hwnd, NativeMethods.SW_RESTORE);
            SetWindowTopmostInternal(hwnd, topmost: true);
        }

        IntPtr toFocus = preferredFocusHwnd != IntPtr.Zero && windows.Contains(preferredFocusHwnd)
            ? preferredFocusHwnd
            : (_lastFocusedScratchpadByMonitor.TryGetValue(targetMonHandle, out var last) && windows.Contains(last)
                ? last
                : windows[0]);

        if (toFocus != IntPtr.Zero && NativeMethods.IsWindow(toFocus))
            SetForegroundInternal(toFocus);

        ScratchpadZOrderNeedsSync?.Invoke();
        SyncHiddenJournal();
    }

    private void CloseScratchpadOnMonitor(IntPtr monitorHandle)
    {
        var fg = NativeMethods.GetForegroundWindow();
        var windows = GetScratchpadWindowsOnSpecificMonitor(monitorHandle);

        if (fg != IntPtr.Zero && windows.Contains(fg))
        {
            _lastFocusedScratchpadByMonitor[monitorHandle] = fg;
            _lastGlobalFocusedScratchpad = fg;
        }

        _scratchpadOpenByMonitor[monitorHandle] = false;

        foreach (var hwnd in windows)
        {
            if (!NativeMethods.IsWindow(hwnd))
                continue;

            if (NativeMethods.IsWindowVisible(hwnd)
                && NativeMethods.GetWindowRect(hwnd, out var rect)
                && rect.Width > 0 && rect.Height > 0)
            {
                _lastKnownRects[hwnd] = rect;
            }

            CacheWindowIdentity(hwnd);
            SetWindowTopmostInternal(hwnd, topmost: false);
            ShowWindowInternal(hwnd, NativeMethods.SW_HIDE);
        }

        ScratchpadOverlaysChanged?.Invoke();
        SyncHiddenJournal();
        RestoreFocusForWorkspace(monitorHandle, GetActiveWorkspace(monitorHandle));
    }

    private void SyncScratchpadAfterConfig(bool wasGlobalMode)
    {
        if (!_scratchpadConfig.Enabled)
        {
            foreach (var (hwnd, ownerMon) in _scratchpadWindows.ToList())
                ReleaseWindowFromScratchpadToWorkspace(hwnd, ownerMon);

            _scratchpadOpenByMonitor.Clear();
            _globalScratchpadOpen = false;
            ScratchpadOverlaysChanged?.Invoke();
            return;
        }

        foreach (var (hwnd, ownerMon) in _scratchpadWindows.ToList())
        {
            if (!NativeMethods.IsWindow(hwnd))
            {
                CleanupScratchpadTracking(hwnd);
                continue;
            }

            if (IsScratchpadMonitorDisabled(ownerMon))
            {
                ReleaseWindowFromScratchpadToWorkspace(hwnd, ownerMon);
                _scratchpadOpenByMonitor.Remove(ownerMon);
            }
        }

        bool isNowGlobal = _scratchpadConfig.Mode == ScratchpadMode.Global;
        if (wasGlobalMode != isNowGlobal)
        {
            if (wasGlobalMode && _globalScratchpadOpen)
                CloseGlobalScratchpad(_monitors.GetActiveMonitor(TargetMode));
            else
            {
                foreach (var mon in _scratchpadOpenByMonitor.Where(kv => kv.Value).Select(kv => kv.Key).ToList())
                    CloseScratchpadOnMonitor(mon);
            }
            _globalScratchpadOpen = false;
            _scratchpadOpenByMonitor.Clear();
        }
        else
        {
            foreach (var mon in GetOpenScratchpadMonitors())
            {
                foreach (var hwnd in GetScratchpadWindowsOnSpecificMonitor(mon))
                {
                    if (NativeMethods.IsWindow(hwnd) && NativeMethods.IsWindowVisible(hwnd))
                        ApplyScratchpadWindowOpacity(hwnd);
                }
            }
        }

        EnforceScratchpadSuppression();
        ScratchpadOverlaysChanged?.Invoke();
    }

    private void ReleaseWindowFromScratchpadToWorkspace(IntPtr hwnd, IntPtr targetMon, bool focusReleasedWindow = false)
    {
        if (NativeMethods.IsWindow(hwnd))
        {
            RestoreScratchpadWindowAppearance(hwnd);
            SetWindowTopmostInternal(hwnd, topmost: false);
            ShowWindowInternal(hwnd, NativeMethods.SW_SHOWNA);

            if (!IsMonitorDisabled(targetMon))
            {
                _activeWorkspacePerMonitor.TryAdd(targetMon, 1);
                int ws = _activeWorkspacePerMonitor[targetMon];
                _windowMap[hwnd] = (targetMon, ws);
                if (focusReleasedWindow)
                    _lastFocusedPerWorkspace[(targetMon, ws)] = hwnd;
            }

            if (focusReleasedWindow)
                SetForegroundInternal(hwnd);
        }

        CleanupScratchpadTracking(hwnd);
    }

    private void CloseEmptyOpenScratchpads()
    {
        bool changed = false;
        if (_scratchpadConfig.Mode == ScratchpadMode.Global)
        {
            if (_globalScratchpadOpen && !_scratchpadWindows.Any(kv => !IsScratchpadMonitorDisabled(kv.Value)))
            {
                _globalScratchpadOpen = false;
                changed = true;
            }
        }
        else
        {
            foreach (var mon in _scratchpadOpenByMonitor.Where(kv => kv.Value).Select(kv => kv.Key).ToList())
            {
                if (!_scratchpadWindows.Values.Contains(mon))
                {
                    _scratchpadOpenByMonitor[mon] = false;
                    changed = true;
                }
            }
        }

        if (changed)
            ScratchpadOverlaysChanged?.Invoke();
    }

    private bool IsScratchpadOpenForWindow(IntPtr hwnd, IntPtr ownerMon) =>
        _scratchpadConfig.Mode == ScratchpadMode.Global
            ? _globalScratchpadOpen && !IsScratchpadMonitorDisabled(ownerMon)
            : IsScratchpadOpenOnMonitor(ownerMon);

    private List<IntPtr> GetScratchpadWindowsOnSpecificMonitor(IntPtr monitorHandle) =>
        _scratchpadWindows
            .Where(kv => kv.Value == monitorHandle && NativeMethods.IsWindow(kv.Key))
            .Select(kv => kv.Key)
            .ToList();

    private void CleanupScratchpadTracking(IntPtr hwnd)
    {
        _scratchpadWindows.Remove(hwnd);
        _scratchpadOriginalExStyle.Remove(hwnd);
        if (_lastGlobalFocusedScratchpad == hwnd)
            _lastGlobalFocusedScratchpad = IntPtr.Zero;
        foreach (var key in _lastFocusedScratchpadByMonitor.Where(kv => kv.Value == hwnd).Select(kv => kv.Key).ToList())
            _lastFocusedScratchpadByMonitor.Remove(key);
    }

    private void ApplyScratchpadWindowOpacity(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            return;

        int pct = Math.Clamp(_scratchpadConfig.WindowOpacity, 40, 100);
        if (pct >= 100)
        {
            RestoreScratchpadWindowAppearance(hwnd);
            return;
        }

        try
        {
            long exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            if (!_scratchpadOriginalExStyle.ContainsKey(hwnd))
            {
                if ((exStyle & NativeMethods.WS_EX_LAYERED) != 0)
                    return;

                _scratchpadOriginalExStyle[hwnd] = exStyle;
                NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)(exStyle | NativeMethods.WS_EX_LAYERED));
            }

            byte alpha = (byte)Math.Clamp((int)Math.Round(pct * 2.55), 80, 255);
            NativeMethods.SetLayeredWindowAttributes(hwnd, 0, alpha, NativeMethods.LWA_ALPHA);
        }
        catch { }
    }

    private void RestoreScratchpadWindowAppearance(IntPtr hwnd)
    {
        if (!_scratchpadOriginalExStyle.Remove(hwnd, out long originalExStyle))
            return;

        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            return;

        try
        {
            NativeMethods.SetLayeredWindowAttributes(hwnd, 0, 255, NativeMethods.LWA_ALPHA);
            long current = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            long restored = (originalExStyle & NativeMethods.WS_EX_LAYERED) != 0
                ? current
                : (current & ~NativeMethods.WS_EX_LAYERED);
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)restored);
        }
        catch { }
    }

    private void SetWindowTopmostInternal(IntPtr hwnd, bool topmost)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            return;

        MarkInternalWindowOp(hwnd);
        NativeMethods.SetWindowPos(
            hwnd,
            topmost ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_NOTOPMOST,
            0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    /// <summary>
    /// Handles real-time Win32 window show / uncloak / foreground events:
    /// 0) Wakes stashed scratchpad windows or enforces BlockBackgroundInteraction focus guard.
    /// 1) If an already-tracked hidden workspace window wakes up externally, switches to its workspace.
    /// 2) If a newly opened window matches a Workspace App rule, routes it automatically.
    /// </summary>
    public (bool Handled, bool NeedsDelayedRetry) HandleExternalWindowEvent(IntPtr hwnd, uint eventType)
    {
        if (hwnd == IntPtr.Zero || _internalOpDepth > 0 || !NativeMethods.IsWindow(hwnd))
            return (false, false);

        if (IsRecentInternalOp(hwnd))
            return (false, false);

        // Remember last real manageable foreground app so tray menu actions work even after taskbar takes focus
        if (eventType == NativeMethods.EVENT_SYSTEM_FOREGROUND && _tracker.IsManageable(hwnd, _ignoredProcesses))
        {
            _lastKnownForegroundWindow = hwnd;
        }

        // PATH 0: A window stashed in the Scratchpad woke up externally (e.g. clicked in Start Menu / tray, or focused while open)
        if (_scratchpadWindows.TryGetValue(hwnd, out var spOwnerMon))
        {
            bool externallyActivated = NativeMethods.IsWindowVisible(hwnd) || NativeMethods.GetForegroundWindow() == hwnd;
            if (externallyActivated && _scratchpadConfig.Enabled && !IsScratchpadMonitorDisabled(spOwnerMon))
            {
                if (_scratchpadConfig.Mode == ScratchpadMode.Global)
                {
                    if (!_globalScratchpadOpen)
                    {
                        if (!IsScratchpadSuppressedForTarget(spOwnerMon))
                            OpenGlobalScratchpad(preferredMonitorHandle: spOwnerMon, preferredFocusHwnd: hwnd);
                    }
                    else
                    {
                        _lastGlobalFocusedScratchpad = hwnd;
                        _lastFocusedScratchpadByMonitor[spOwnerMon] = hwnd;
                        ScratchpadZOrderNeedsSync?.Invoke();
                    }
                }
                else
                {
                    if (!IsScratchpadOpenOnMonitor(spOwnerMon))
                    {
                        if (!IsScratchpadSuppressedForTarget(spOwnerMon))
                            OpenScratchpadOnMonitor(spOwnerMon, preferredFocusHwnd: hwnd);
                    }
                    else
                    {
                        _lastFocusedScratchpadByMonitor[spOwnerMon] = hwnd;
                        ScratchpadZOrderNeedsSync?.Invoke();
                    }
                }
                return (true, false);
            }
            return (false, false);
        }

        // PATH 0A: Auto-hide open scratchpad immediately if a fullscreen app/game or suppressed program just became active
        if (_scratchpadConfig.Enabled && GetOpenScratchpadMonitors().Count > 0)
        {
            if (EnforceScratchpadSuppression())
                return (false, false);
        }

        // PATH 0B: Focus guard when BlockBackgroundInteraction is enabled — keep Alt-Tab / taskbar focus from interacting with background workspace apps.
        // In Independent mode, only guard monitors where the scratchpad is open (or dimmed when not suppressed), so a fullscreen game or app on another monitor is never interrupted.
        if (eventType == NativeMethods.EVENT_SYSTEM_FOREGROUND
            && _scratchpadConfig.Enabled
            && _scratchpadConfig.BlockBackgroundInteraction
            && _windowMap.ContainsKey(hwnd)
            && !_scratchpadWindows.ContainsKey(hwnd))
        {
            var openMons = GetOpenScratchpadMonitors();
            if (openMons.Count > 0)
            {
                IntPtr bgMon = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
                bool shouldGuardMonitor = openMons.Contains(bgMon)
                    || ((_scratchpadConfig.Mode == ScratchpadMode.Global || _scratchpadConfig.DimOtherMonitors)
                        && !IsMonitorSuppressedForScratchpad(bgMon));

                if (shouldGuardMonitor)
                {
                    RefocusActiveScratchpad(openMons.Contains(bgMon) ? bgMon : IntPtr.Zero);
                    ScratchpadZOrderNeedsSync?.Invoke();
                }
                return (false, false);
            }
        }

        // PATH A: An already-tracked hidden window woke up externally (e.g. Start Menu, tray, or background app event).
        // ONLY apps explicitly pinned to a workspace rule with SwitchToWorkspace = true may auto-switch workspaces.
        if (_hiddenWindows.Contains(hwnd) && _windowMap.TryGetValue(hwnd, out var mapped))
        {
            bool isForeground = NativeMethods.GetForegroundWindow() == hwnd;
            bool externallyActivated = NativeMethods.IsWindowVisible(hwnd) || isForeground;
            if (!externallyActivated)
                return (false, false);

            SyncMonitors();
            string? proc = WindowTracker.GetProcessName(hwnd);
            AppWorkspaceRule? existingRule = (!string.IsNullOrEmpty(proc) && _workspaceAppRules.TryGetValue(proc, out var matchedRule))
                ? matchedRule
                : null;

            // Unpinned apps NEVER trigger an automatic workspace switch
            if (existingRule is null)
            {
                if (isForeground)
                {
                    // User deliberately activated an unpinned app on the current workspace -> adopt it here without switching
                    _hiddenWindows.Remove(hwnd);
                    IntPtr liveMon = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
                    if (liveMon == IntPtr.Zero) liveMon = mapped.Monitor;

                    if (IsMonitorDisabled(liveMon))
                    {
                        UntrackWorkspaceWindow(hwnd);
                    }
                    else
                    {
                        _activeWorkspacePerMonitor.TryAdd(liveMon, 1);
                        int curWs = _activeWorkspacePerMonitor[liveMon];
                        _windowMap[hwnd] = (liveMon, curWs);
                        _lastFocusedPerWorkspace[(liveMon, curWs)] = hwnd;
                        if (NativeMethods.GetWindowRect(hwnd, out var liveRect) && liveRect.Width > 0 && liveRect.Height > 0)
                            _lastKnownRects[hwnd] = liveRect;
                    }

                    SyncHiddenJournal();
                    return (true, false);
                }

                // Background wake-up from a non-pinned hidden window: keep it hidden on its workspace
                ShowWindowInternal(hwnd, NativeMethods.SW_HIDE);
                return (false, false);
            }

            // Pinned app rule matched
            IntPtr targetMon = mapped.Monitor;
            int targetWs = Math.Clamp(existingRule.Workspace, 1, WorkspaceCount);

            if (!string.IsNullOrWhiteSpace(existingRule.MonitorDeviceName))
            {
                var ruleMon = _monitors.Monitors.FirstOrDefault(m =>
                    m.DeviceName.Equals(existingRule.MonitorDeviceName, StringComparison.OrdinalIgnoreCase)
                    && !_disabledMonitors.Contains(m.DeviceName));
                if (ruleMon is not null && ruleMon.Handle != targetMon)
                {
                    targetMon = ruleMon.Handle;
                    RelocateWindowToMonitor(hwnd, ruleMon);
                }
            }

            if (IsMonitorDisabled(targetMon))
            {
                _hiddenWindows.Remove(hwnd);
                UntrackWorkspaceWindow(hwnd);
                SyncHiddenJournal();
                return (false, false);
            }

            _windowMap[hwnd] = (targetMon, targetWs);
            _lastFocusedPerWorkspace[(targetMon, targetWs)] = hwnd;

            int activeWs = GetActiveWorkspace(targetMon);
            if (activeWs != targetWs)
            {
                if (!existingRule.SwitchToWorkspace)
                {
                    // Silent rule: keep hidden on its assigned workspace without switching away
                    CacheWindowIdentity(hwnd);
                    _hiddenWindows.Add(hwnd);
                    ShowWindowInternal(hwnd, NativeMethods.SW_HIDE);
                    if (isForeground)
                        RestoreFocusForWorkspace(targetMon, activeWs, excludeHwnd: hwnd);
                    SyncHiddenJournal();
                    return (true, false);
                }

                _hiddenWindows.Remove(hwnd);
                SwitchWorkspaceOnMonitorInternal(targetMon, targetWs, forceNotify: false, excludeFromCaptureHwnd: hwnd);
            }
            else
            {
                _hiddenWindows.Remove(hwnd);
            }

            if (NativeMethods.IsIconic(hwnd))
                ShowWindowInternal(hwnd, NativeMethods.SW_RESTORE);
            else if (!NativeMethods.IsWindowVisible(hwnd))
                ShowWindowInternal(hwnd, NativeMethods.SW_SHOWNA);

            SetForegroundInternal(hwnd);
            SyncHiddenJournal();
            return (true, false);
        }

        // PATH B: Newly opened window matching a Workspace App Rule
        if (_workspaceAppRules.Count == 0)
            return (false, false);

        if (_windowMap.ContainsKey(hwnd) || _handledAssignedWindows.Contains(hwnd))
            return (false, false);

        if (!_tracker.IsManageable(hwnd, _ignoredProcesses))
        {
            // Electron/Chromium/WPF windows frequently fire EVENT_OBJECT_SHOW a few ms before setting their window title.
            // Signal caller to re-check once after a brief delay if the window is otherwise visible & unowned.
            if (eventType is NativeMethods.EVENT_OBJECT_SHOW or NativeMethods.EVENT_OBJECT_UNCLOAKED
                && NativeMethods.IsWindowVisible(hwnd)
                && NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER) == IntPtr.Zero
                && NativeMethods.GetWindowTextLength(hwnd) == 0)
            {
                long exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
                if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) == 0)
                    return (false, true);
            }

            return (false, false);
        }

        if (IsPinned(hwnd))
            return (false, false);

        string? procName = WindowTracker.GetProcessName(hwnd);
        if (string.IsNullOrEmpty(procName) || !_workspaceAppRules.TryGetValue(procName, out var rule))
            return (false, false);

        _handledAssignedWindows.Add(hwnd);
        SyncMonitors();

        IntPtr openedMonHandle = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        MonitorState? targetMonState = null;

        if (!string.IsNullOrWhiteSpace(rule.MonitorDeviceName))
        {
            targetMonState = _monitors.Monitors.FirstOrDefault(m =>
                m.DeviceName.Equals(rule.MonitorDeviceName, StringComparison.OrdinalIgnoreCase)
                && !_disabledMonitors.Contains(m.DeviceName));
        }

        targetMonState ??= _monitors.GetMonitorByHandle(openedMonHandle);
        if (targetMonState is null || _disabledMonitors.Contains(targetMonState.DeviceName))
            return (false, false);

        if (targetMonState.Handle != openedMonHandle)
            RelocateWindowToMonitor(hwnd, targetMonState);

        int assignedWs = Math.Clamp(rule.Workspace, 1, WorkspaceCount);
        _activeWorkspacePerMonitor.TryAdd(targetMonState.Handle, 1);

        if (NativeMethods.GetWindowRect(hwnd, out var rect) && rect.Width > 0 && rect.Height > 0)
            _lastKnownRects[hwnd] = rect;

        _windowMap[hwnd] = (targetMonState.Handle, assignedWs);
        _lastFocusedPerWorkspace[(targetMonState.Handle, assignedWs)] = hwnd;

        int currentWs = _activeWorkspacePerMonitor[targetMonState.Handle];
        if (currentWs != assignedWs)
        {
            if (rule.SwitchToWorkspace)
            {
                SwitchWorkspaceOnMonitorInternal(targetMonState.Handle, assignedWs, forceNotify: false, excludeFromCaptureHwnd: hwnd);

                if (NativeMethods.IsIconic(hwnd))
                    ShowWindowInternal(hwnd, NativeMethods.SW_RESTORE);
                else if (!NativeMethods.IsWindowVisible(hwnd))
                    ShowWindowInternal(hwnd, NativeMethods.SW_SHOWNA);

                SetForegroundInternal(hwnd);
                SyncHiddenJournal();
            }
            else
            {
                CacheWindowIdentity(hwnd);
                if (_hiddenWindows.Add(hwnd))
                    ShowWindowInternal(hwnd, NativeMethods.SW_HIDE);

                SyncHiddenJournal();
                RestoreFocusForWorkspace(targetMonState.Handle, currentWs, excludeHwnd: hwnd);
            }
        }
        else
        {
            MarkInternalWindowOp(hwnd);
        }

        return (true, false);
    }

    public (string ProcessName, string Title, string MonitorDeviceName, int Workspace)? GetActiveAppForWorkspaceBinding()
    {
        IntPtr hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == IntPtr.Zero || !_tracker.IsManageable(hwnd, _ignoredProcesses))
        {
            if (_lastKnownForegroundWindow != IntPtr.Zero
                && NativeMethods.IsWindow(_lastKnownForegroundWindow)
                && _tracker.IsManageable(_lastKnownForegroundWindow, _ignoredProcesses))
            {
                hwnd = _lastKnownForegroundWindow;
            }
            else
            {
                return null;
            }
        }

        string? proc = WindowTracker.GetProcessName(hwnd);
        if (string.IsNullOrWhiteSpace(proc))
            return null;

        SyncMonitors();
        IntPtr monHandle = _windowMap.TryGetValue(hwnd, out var mapped)
            ? mapped.Monitor
            : NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);

        var mon = _monitors.GetMonitorByHandle(monHandle);
        if (mon is null || _disabledMonitors.Contains(mon.DeviceName))
            return null;

        int ws = _windowMap.TryGetValue(hwnd, out var wsState)
            ? Math.Clamp(wsState.Workspace, 1, WorkspaceCount)
            : GetActiveWorkspace(monHandle);

        return (NormalizeProcName(proc), WindowTracker.GetWindowTitle(hwnd), mon.DeviceName, ws);
    }

    private void RelocateWindowToMonitor(IntPtr hwnd, MonitorState target)
    {
        bool wasMaximized = NativeMethods.IsZoomed(hwnd);
        MarkInternalWindowOp(hwnd);
        if (wasMaximized)
            ShowWindowInternal(hwnd, NativeMethods.SW_RESTORE);

        MoveWindowIntoMonitorWorkArea(hwnd, target);

        if (wasMaximized)
            ShowWindowInternal(hwnd, NativeMethods.SW_MAXIMIZE);
    }

    private void ShowWindowInternal(IntPtr hwnd, int cmd)
    {
        MarkInternalWindowOp(hwnd);
        _internalOpDepth++;
        try
        {
            NativeMethods.ShowWindow(hwnd, cmd);
        }
        finally
        {
            _internalOpDepth--;
        }
    }

    private void SetForegroundInternal(IntPtr hwnd)
    {
        MarkInternalWindowOp(hwnd);
        _internalOpDepth++;
        try
        {
            NativeMethods.SetForegroundWindow(hwnd);
        }
        finally
        {
            _internalOpDepth--;
        }
    }

    private void MarkInternalWindowOp(IntPtr hwnd)
    {
        long now = Environment.TickCount64;
        _recentInternalOps[hwnd] = now;

        if (_recentInternalOps.Count > 64)
        {
            foreach (var stale in _recentInternalOps.Where(kv => now - kv.Value > 1500).Select(kv => kv.Key).ToList())
                _recentInternalOps.Remove(stale);
        }
    }

    private bool IsRecentInternalOp(IntPtr hwnd) =>
        _recentInternalOps.TryGetValue(hwnd, out long stamp) && (Environment.TickCount64 - stamp) < 400;

    private void CacheWindowIdentity(IntPtr hwnd)
    {
        if (_windowIdentityCache.ContainsKey(hwnd))
            return;

        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return;

        string procName = WindowTracker.GetProcessName(hwnd) ?? string.Empty;
        _windowIdentityCache[hwnd] = (pid, procName);
    }

    private void SyncHiddenJournal(bool synchronous = false)
    {
        var allHidden = new HashSet<IntPtr>(_hiddenWindows);
        foreach (var (hwnd, _) in _scratchpadWindows)
        {
            if (NativeMethods.IsWindow(hwnd) && !NativeMethods.IsWindowVisible(hwnd))
                allHidden.Add(hwnd);
        }

        if (allHidden.Count == 0)
        {
            _journal.WriteSnapshot([], synchronous);
            return;
        }

        var entries = new List<JournaledWindowEntry>(allHidden.Count);
        foreach (var hwnd in allHidden)
        {
            if (!NativeMethods.IsWindow(hwnd))
                continue;

            if (!_windowIdentityCache.TryGetValue(hwnd, out var id))
            {
                CacheWindowIdentity(hwnd);
                _windowIdentityCache.TryGetValue(hwnd, out id);
            }

            if (id.Pid == 0)
                continue;

            entries.Add(new JournaledWindowEntry
            {
                Hwnd = hwnd.ToInt64(),
                Pid = id.Pid,
                ProcessName = id.ProcessName
            });
        }

        _journal.WriteSnapshot(entries, synchronous);
    }

    private static string NormalizeProcName(string raw)
    {
        string s = raw.Trim();
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            s = s[..^4];
        return s;
    }
}
