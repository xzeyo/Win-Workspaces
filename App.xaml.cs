using System.Drawing;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using Workspaces.Core;
using Workspaces.UI;

namespace Workspaces;

public partial class App : System.Windows.Application
{
    private Mutex? _instanceMutex;
    private ConfigManager _config = null!;
    private SessionManager _session = null!;
    private HiddenWindowJournal _journal = null!;
    private MonitorManager _monitors = null!;
    private WindowTracker _tracker = null!;
    private WorkspaceEngine _engine = null!;
    private HotkeyManager _hotkeys = null!;
    private WindowEventWatcher _windowWatcher = null!;
    private Forms.NotifyIcon _trayIcon = null!;
    private Forms.ContextMenuStrip _trayMenu = null!;
    private Forms.ToolStripMenuItem? _updateMenuItem;
    private UpdateInfo? _availableUpdate;
    private Icon? _customTrayIcon;

    private readonly Dictionary<IntPtr, WorkspaceOsdWindow> _osdByMonitor = [];
    private readonly Dictionary<IntPtr, WorkspaceBarWindow> _barsByMonitor = [];
    private readonly Dictionary<IntPtr, WorkspaceTransitionOverlay> _transitionOverlays = [];
    private readonly Dictionary<IntPtr, ScratchpadDimOverlayWindow> _scratchpadDimOverlays = [];
    private readonly Dictionary<IntPtr, ScratchpadToastWindow> _scratchpadToastsByMonitor = [];
    private readonly Dictionary<IntPtr, int> _pendingTransitionDirection = [];
    private DispatcherTimer _sessionSaveTimer = null!;
    private DispatcherTimer _scratchpadSuppressionTimer = null!;
    private readonly WorkspaceSnapshotCache _snapshotCache = new();
    private DispatcherTimer _edgePeekTimer = null!;
    private WorkspaceEdgePeekWindow? _edgePeekWindow;
    private IntPtr _edgeHoverMonitor;
    private EdgePeekSide? _edgeHoverSide;
    private long _edgeHoverStartTick;
    private long _edgePeekLeaveTick;
    private long _edgePeekCooldownUntilTick;
    private bool _edgePeekRequireLeaveEdge;
    private bool _edgePeekIsDemoPreview;
    private WorkspaceOverviewWindow? _overviewWindow;
    private SettingsWindow? _settingsWindow;
    private bool _isShuttingDown;
    private readonly Queue<long> _recentUiExceptionTicks = new();

    private ThemePalette CurrentTheme => ThemeManager.GetPalette(_config.Current.Theme);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instanceMutex = new Mutex(initiallyOwned: true, "Workspaces_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            _instanceMutex.Dispose();
            _instanceMutex = null;
            Shutdown();
            return;
        }

        _config = new ConfigManager();
        _edgePeekTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _edgePeekTimer.Tick += (_, _) =>
        {
            if (_isShuttingDown) return;
            try { PollEdgePeek(); }
            catch (Exception ex)
            {
                CrashLogger.Log("PollEdgePeek", ex);
                try { DismissEdgePeek(immediate: true); } catch { }
            }
        };
        _scratchpadSuppressionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _scratchpadSuppressionTimer.Tick += (_, _) =>
        {
            if (_isShuttingDown) return;
            try { _engine.EnforceScratchpadSuppression(); }
            catch (Exception ex) { CrashLogger.Log("ScratchpadSuppressionTimer", ex); }
        };
        _sessionSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        _sessionSaveTimer.Tick += (_, _) =>
        {
            _sessionSaveTimer.Stop();
            if (_isShuttingDown || !_config.Current.SaveAndRestoreSession) return;
            try
            {
                var snapshot = _engine.ExportSessionState();
                _ = Task.Run(() => _session.Save(snapshot));
            }
            catch (Exception ex) { CrashLogger.Log("SessionSaveTimer", ex); }
        };
        _session = new SessionManager();
        _journal = new HiddenWindowJournal();
        int recoveredCount = _journal.RecoverOrphanedHiddenWindows();

        _monitors = new MonitorManager();
        _tracker = new WindowTracker();
        _engine = new WorkspaceEngine(_monitors, _tracker, _journal);
        _hotkeys = new HotkeyManager();
        _windowWatcher = new WindowEventWatcher();
        _windowWatcher.WindowEvent += OnExternalWindowEvent;

        ThemeManager.ApplyToApplicationResources(_config.Current.Theme);

        _engine.BeforeWorkspaceSwitch += OnBeforeWorkspaceSwitch;
        _engine.WorkspaceSwitched += OnWorkspaceSwitched;
        _engine.WorkspacesSwapped += (monHandle, wsA, wsB) => BeginInvokeOnUi(() => _snapshotCache.SwapSnapshots(monHandle, wsA, wsB));
        _engine.ScratchpadOverlaysChanged += OnScratchpadOverlaysChanged;
        _engine.ScratchpadZOrderNeedsSync += OnScratchpadZOrderNeedsSync;
        _hotkeys.DisplayChanged += OnDisplaySettingsChanged;
        SystemEvents.DisplaySettingsChanged += OnSystemDisplaySettingsChanged;
        _config.ConfigChanged += cfg => BeginInvokeOnUi(() => { ApplyConfiguration(cfg); _settingsWindow?.RefreshRulesFromConfig(); });

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            CrashLogger.Log("AppDomain.UnhandledException", args.ExceptionObject as Exception);
            try { _engine?.RestoreAllWindows(); } catch { }
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { _engine?.RestoreAllWindows(); } catch { }
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            CrashLogger.Log("TaskScheduler.UnobservedTaskException", args.Exception);
            args.SetObserved();
        };
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        ApplyConfiguration(_config.Current);

        if (_config.Current.SaveAndRestoreSession)
        {
            var savedSession = _session.Load();
            if (savedSession is not null)
            {
                _engine.RestoreSessionState(savedSession);
                SyncPersistentBars();
            }
        }

        SetupTrayIcon();

        if (recoveredCount > 0)
        {
            ShowScratchpadToast(
                IntPtr.Zero,
                "Crash Recovery",
                $"Restored {recoveredCount} hidden {(recoveredCount == 1 ? "window" : "windows")} from previous exit",
                isWarning: false,
                iconPathData: VectorIcons.RotateCcw);
        }

        if (_config.Current.Updates.CheckOnStartup)
            _ = CheckForUpdatesOnStartupAsync();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        CrashLogger.Log("DispatcherUnhandledException", e.Exception);

        // Fatal runtime errors must terminate cleanly after restoring all hidden windows
        if (e.Exception is OutOfMemoryException or StackOverflowException or AccessViolationException)
        {
            try { _engine?.RestoreAllWindows(); } catch { }
            return;
        }

        // Circuit breaker: if a crash storm happens (8+ unhandled UI exceptions in 10s), restore windows and exit
        long now = Environment.TickCount64;
        while (_recentUiExceptionTicks.Count > 0 && now - _recentUiExceptionTicks.Peek() > 10_000)
            _recentUiExceptionTicks.Dequeue();

        _recentUiExceptionTicks.Enqueue(now);
        if (_recentUiExceptionTicks.Count >= 8 || _isShuttingDown)
        {
            try { _engine?.RestoreAllWindows(); } catch { }
            return;
        }

        // Recover gracefully from transient Win32/WPF exceptions so background workspace management keeps running
        e.Handled = true;
    }

    private void InvokeOnUi(Action action)
    {
        if (_isShuttingDown || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
            return;

        try
        {
            if (Dispatcher.CheckAccess())
                action();
            else
                Dispatcher.Invoke(action);
        }
        catch (TaskCanceledException) { }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            CrashLogger.Log("InvokeOnUi", ex);
        }
    }

    private void BeginInvokeOnUi(Action action)
    {
        if (_isShuttingDown || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
            return;

        try
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (_isShuttingDown)
                    return;
                try { action(); }
                catch (Exception ex) { CrashLogger.Log("BeginInvokeOnUi", ex); }
            });
        }
        catch (Exception ex)
        {
            CrashLogger.Log("BeginInvokeOnUi.Schedule", ex);
        }
    }

    private async Task CheckForUpdatesOnStartupAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(4));
            var cfg = _config.Current.Updates;
            var result = await UpdateManager.CheckForUpdatesAsync(cfg.Repository, cfg.IncludePrereleases);
            if (!result.Success || result.Info is null || !result.Info.IsUpdateAvailable)
                return;

            _availableUpdate = result.Info;
            Dispatcher.Invoke(() =>
            {
                if (_updateMenuItem is not null)
                    _updateMenuItem.Text = $"Update Available (v{result.Info.LatestVersion})...";

                _trayIcon.ShowBalloonTip(
                    5000,
                    "Workspaces Update Available",
                    $"v{result.Info.LatestVersion} is ready. Click to open Settings → Updates.",
                    Forms.ToolTipIcon.Info);
            });
        }
        catch { }
    }

    private void PrepareForUpdateExit()
    {
        try
        {
            _sessionSaveTimer.Stop();
            if (_config.Current.SaveAndRestoreSession)
                _session.Save(_engine.ExportSessionState());
            _engine.RestoreAllWindows();
        }
        catch { }

        ReleaseInstanceMutex();
    }

    private void ReleaseInstanceMutex()
    {
        if (_instanceMutex is not null)
        {
            try { _instanceMutex.ReleaseMutex(); } catch { }
            _instanceMutex.Dispose();
            _instanceMutex = null;
        }
    }

    private void OnExternalWindowEvent(IntPtr hwnd, uint eventType)
    {
        BeginInvokeOnUi(() =>
        {
            var (handled, needsRetry) = _engine.HandleExternalWindowEvent(hwnd, eventType);
            if (handled)
            {
                ScheduleSessionSave();
                return;
            }

            if (needsRetry)
            {
                _ = RetryExternalWindowEventAsync(hwnd, eventType);
            }
        });
    }

    private async Task RetryExternalWindowEventAsync(IntPtr hwnd, uint eventType)
    {
        try
        {
            await Task.Delay(120);
            if (_isShuttingDown || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
                return;

            await Dispatcher.InvokeAsync(() =>
            {
                if (_isShuttingDown)
                    return;
                try
                {
                    var (handled, _) = _engine.HandleExternalWindowEvent(hwnd, eventType);
                    if (handled)
                        ScheduleSessionSave();
                }
                catch (Exception ex)
                {
                    CrashLogger.Log("RetryExternalWindowEvent", ex);
                }
            });
        }
        catch (TaskCanceledException) { }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            CrashLogger.Log("RetryExternalWindowEventAsync", ex);
        }
    }

    private void BindActiveAppToCurrentWorkspace()
    {
        var active = _engine.GetActiveAppForWorkspaceBinding();
        if (active is null)
        {
            ShowScratchpadToast(IntPtr.Zero, "Pin App to Workspace", "Focus an app window first", isWarning: true, iconPathData: VectorIcons.Pin);
            return;
        }

        var (procName, _, monDevice, ws) = active.Value;
        var rules = _config.Current.Rules.WorkspaceApps;
        rules.RemoveAll(r => r.ProcessName.Equals(procName, StringComparison.OrdinalIgnoreCase));
        bool autoSwitch = _config.Current.Rules.SwitchToWorkspaceOnOpen;
        rules.Add(new AppWorkspaceRule
        {
            ProcessName = procName,
            Workspace = ws,
            MonitorDeviceName = monDevice,
            SwitchToWorkspace = autoSwitch
        });

        _config.Save(_config.Current, notify: false);
        ApplyConfiguration(_config.Current);
        _settingsWindow?.RefreshRulesFromConfig();
        string behavior = autoSwitch
            ? $"Opening it will automatically switch to Workspace {ws}."
            : $"Opening it will route silently to Workspace {ws}.";
        ShowScratchpadToast(
            IntPtr.Zero,
            $"Pinned {procName} → Workspace {ws}",
            autoSwitch ? "Auto-switches when opened" : "Routes silently when opened",
            isWarning: false,
            iconPathData: VectorIcons.Pin);
    }

    private void OnSystemDisplaySettingsChanged(object? sender, EventArgs e) => OnDisplaySettingsChanged();

    private void OnDisplaySettingsChanged()
    {
        InvokeOnUi(() =>
        {
            _engine.HandleDisplaySettingsChanged();
            var activeHandles = _monitors.Monitors.Select(m => m.Handle).ToHashSet();
            foreach (var stale in _osdByMonitor.Keys.Where(h => !activeHandles.Contains(h)).ToList())
            {
                _osdByMonitor[stale].Close();
                _osdByMonitor.Remove(stale);
            }
            foreach (var stale in _transitionOverlays.Keys.Where(h => !activeHandles.Contains(h)).ToList())
            {
                _transitionOverlays[stale].Close();
                _transitionOverlays.Remove(stale);
                _pendingTransitionDirection.Remove(stale);
            }
            foreach (var stale in _scratchpadDimOverlays.Keys.Where(h => !activeHandles.Contains(h)).ToList())
            {
                _scratchpadDimOverlays[stale].Close();
                _scratchpadDimOverlays.Remove(stale);
            }
            foreach (var stale in _scratchpadToastsByMonitor.Keys.Where(h => !activeHandles.Contains(h)).ToList())
            {
                _scratchpadToastsByMonitor[stale].Close();
                _scratchpadToastsByMonitor.Remove(stale);
            }
            _snapshotCache.PruneMonitors(activeHandles);
            DismissEdgePeek(immediate: true);
            SyncScratchpadDimOverlays();
            SyncPersistentBars();
        });
    }

    private List<string> ApplyConfiguration(AppConfig cfg)
    {
        ThemeManager.SetCustomColors(cfg.CustomTheme.Base, cfg.CustomTheme.Canvas, cfg.CustomTheme.Text, cfg.CustomTheme.Accent);
        ThemeManager.ApplyToApplicationResources(cfg.Theme);
        Surfaces.PanelAlpha = (int)Math.Round(Math.Clamp(cfg.PanelOpacity, 0, 100) * 2.55);
        Surfaces.NotifyChanged();
        if (StartupManager.IsEnabled() != cfg.StartWithWindows)
            StartupManager.SetEnabled(cfg.StartWithWindows);
        _engine.ApplyConfig(cfg);
        UpdateTrayAppearance();
        SyncPersistentBars();
        _snapshotCache.PruneAboveWorkspace(cfg.WorkspaceCount);
        SyncScratchpadDimOverlays();
        SyncEdgePeekTimer();
        return RegisterConfiguredHotkeys(cfg);
    }

    private void SyncPersistentBars()
    {
        if (!_config.Current.ShowPersistentBar)
        {
            foreach (var bar in _barsByMonitor.Values)
                bar.Close();
            _barsByMonitor.Clear();
            return;
        }

        _monitors.Refresh();
        var theme = CurrentTheme;
        var enabledMonitors = new Dictionary<IntPtr, MonitorState>();
        foreach (var m in _monitors.Monitors)
        {
            if (!_engine.IsMonitorDisabled(m.Handle))
                enabledMonitors[m.Handle] = m;
        }

        foreach (var stale in _barsByMonitor.Keys.Where(h => !enabledMonitors.ContainsKey(h)).ToList())
        {
            _barsByMonitor[stale].Close();
            _barsByMonitor.Remove(stale);
        }

        foreach (var (handle, mon) in enabledMonitors)
        {
            int activeWs = _engine.GetActiveWorkspace(handle);
            bool spEnabledHere = _config.Current.Scratchpad.Enabled && !_engine.IsScratchpadMonitorDisabled(handle);
            bool spOpenHere = _engine.IsScratchpadOpenOnMonitor(handle);
            int spCountHere = _engine.GetScratchpadWindowCount(handle);

            if (_barsByMonitor.TryGetValue(handle, out var bar))
            {
                bar.UpdateState(mon, activeWs, _config.Current.WorkspaceCount, _config.Current.PersistentBarPosition, _config.Current.AutoHidePersistentBar, _config.Current.ShowBarHoverPreview, theme, _config.Current.Backdrop, _config.Current.WindowOpacity);
                bar.UpdateScratchpadBadge(spEnabledHere, spOpenHere, spCountHere);
            }
            else
            {
                var newBar = new WorkspaceBarWindow(
                    mon,
                    activeWs,
                    _config.Current.WorkspaceCount,
                    _config.Current.PersistentBarPosition,
                    _config.Current.AutoHidePersistentBar,
                    _config.Current.ShowBarHoverPreview,
                    theme,
                    _config.Current.Backdrop,
                    _config.Current.WindowOpacity,
                    (monHandle, ws) => _engine.SwitchWorkspaceOnMonitor(monHandle, ws),
                    monHandle => ToggleOverviewForMonitor(monHandle),
                    OpenSettings,
                    (monHandle, ws) => _engine.GetPreviewForWorkspace(monHandle, ws),
                    monHandle => ToggleScratchpadForMonitor(monHandle),
                    spEnabledHere,
                    spOpenHere,
                    spCountHere);
                _barsByMonitor[handle] = newBar;
                if (!_config.Current.AutoHidePersistentBar)
                {
                    newBar.Show();
                    newBar.Reposition();
                }
            }
        }
    }

    private void OnBeforeWorkspaceSwitch(MonitorState monitor, int fromWs, int toWs)
    {
        InvokeOnUi(() =>
        {
            DismissEdgePeek(immediate: true);

            bool needStateSnapshot = _config.Current.EdgePeek.Enabled
                && _config.Current.EdgePeek.PreviewMode == EdgePeekPreviewMode.StatePreview;

            if (_config.Current.AnimationStyle == SwitchAnimationStyle.None)
            {
                if (needStateSnapshot)
                    _snapshotCache.CaptureWorkArea(monitor, fromWs);
                return;
            }

            if (!_transitionOverlays.TryGetValue(monitor.Handle, out var overlay))
            {
                overlay = new WorkspaceTransitionOverlay();
                _transitionOverlays[monitor.Handle] = overlay;
            }

            if (overlay.PrepareBeforeSwitch(monitor))
            {
                // Reuse the exact BitBlt already captured by WorkspaceTransitionOverlay (zero second screen readback!)
                if (needStateSnapshot)
                    overlay.SaveOutgoingSnapshot(_snapshotCache, monitor, fromWs);

                _pendingTransitionDirection[monitor.Handle] = toWs >= fromWs ? 1 : -1;

                // Keep Persistent Bar and OSD cleanly stacked above the transition surface
                if (_barsByMonitor.TryGetValue(monitor.Handle, out var bar))
                    bar.BringToTopNoActivate();
                if (_osdByMonitor.TryGetValue(monitor.Handle, out var osd))
                    osd.BringToTopNoActivate();
            }
            else if (needStateSnapshot)
            {
                _snapshotCache.CaptureWorkArea(monitor, fromWs);
            }
        });
    }

    private void OnWorkspaceSwitched(MonitorState monitor, int activeWs, int totalWs, WorkspaceMode mode)
    {
        InvokeOnUi(() =>
        {
            var theme = CurrentTheme;

            if (_pendingTransitionDirection.Remove(monitor.Handle, out int direction)
                && _transitionOverlays.TryGetValue(monitor.Handle, out var overlay))
            {
                overlay.BeginTransitionAsync(
                    _config.Current.AnimationStyle,
                    _config.Current.AnimationDurationMs,
                    direction);
            }

            // Fast zero-allocation active-pill highlight (avoids visual-tree rebuild during transition)
            if (!_engine.EnforceScratchpadSuppression() && _engine.IsScratchpadOpenOnMonitor(monitor.Handle))
                SyncScratchpadDimOverlays();

            if (_barsByMonitor.TryGetValue(monitor.Handle, out var bar))
            {
                bar.UpdateActiveWorkspace(activeWs);
                bar.BringToTopNoActivate();
            }

            // Debounce session persistence so window enumeration & disk I/O never stutter animations
            if (_config.Current.SaveAndRestoreSession)
            {
                _sessionSaveTimer.Stop();
                _sessionSaveTimer.Start();
            }

            if (_config.Current.ShowOsd)
            {
                if (!_osdByMonitor.TryGetValue(monitor.Handle, out var osd))
                {
                    osd = new WorkspaceOsdWindow();
                    _osdByMonitor[monitor.Handle] = osd;
                }
                osd.ShowIndicator(
                    monitor,
                    activeWs,
                    totalWs,
                    mode,
                    _config.Current.OsdPosition,
                    _config.Current.OsdOrientation,
                    theme);
            }
        });
    }

    private List<string> RegisterConfiguredHotkeys(AppConfig cfg)
    {
        var warnings = new List<string>();
        _hotkeys.UnregisterAll();

        if (HotkeyParser.TryParseModifiers(cfg.Keybinds.SwitchModifier, out uint switchMod))
        {
            for (int i = 1; i <= cfg.WorkspaceCount; i++)
            {
                int ws = i;
                uint vk = (uint)(0x30 + i);
                if (!_hotkeys.Register(switchMod, vk, () => _engine.SwitchWorkspace(ws)))
                    warnings.Add($"{cfg.Keybinds.SwitchModifier}+{i} unavailable");
            }
        }
        else
        {
            warnings.Add($"Invalid switch modifier '{cfg.Keybinds.SwitchModifier}'");
        }

        if (HotkeyParser.TryParseModifiers(cfg.Keybinds.MoveModifier, out uint moveMod))
        {
            for (int i = 1; i <= cfg.WorkspaceCount; i++)
            {
                int ws = i;
                uint vk = (uint)(0x30 + i);
                if (!_hotkeys.Register(moveMod, vk, () => _engine.MoveActiveWindowToWorkspace(ws)))
                    warnings.Add($"{cfg.Keybinds.MoveModifier}+{i} unavailable");
            }
        }
        else
        {
            warnings.Add($"Invalid move modifier '{cfg.Keybinds.MoveModifier}'");
        }

        if (HotkeyParser.TryParseModifiers(cfg.Keybinds.SwapModifier, out uint swapMod))
        {
            for (int i = 1; i <= cfg.WorkspaceCount; i++)
            {
                int ws = i;
                uint vk = (uint)(0x30 + i);
                if (!_hotkeys.Register(swapMod, vk, () => _engine.SwapWithWorkspace(ws)))
                    warnings.Add($"{cfg.Keybinds.SwapModifier}+{i} unavailable");
            }
        }
        else
        {
            warnings.Add($"Invalid swap modifier '{cfg.Keybinds.SwapModifier}'");
        }

        RegisterSingle(cfg.Keybinds.NextWorkspace, "next workspace", () => _engine.SwitchRelativeWorkspace(1), warnings);
        RegisterSingle(cfg.Keybinds.PrevWorkspace, "previous workspace", () => _engine.SwitchRelativeWorkspace(-1), warnings);
        RegisterSingle(cfg.Keybinds.SwapNextWorkspace, "swap next workspace", () => _engine.SwapWithAdjacentWorkspace(1), warnings);
        RegisterSingle(cfg.Keybinds.SwapPrevWorkspace, "swap prev workspace", () => _engine.SwapWithAdjacentWorkspace(-1), warnings);
        RegisterSingle(cfg.Keybinds.MoveToNextMonitor, "next monitor", () => _engine.MoveActiveWindowToAdjacentMonitor(1), warnings);
        RegisterSingle(cfg.Keybinds.MoveToPrevMonitor, "previous monitor", () => _engine.MoveActiveWindowToAdjacentMonitor(-1), warnings);
        RegisterSingle(cfg.Keybinds.TogglePin, "toggle pin", TogglePin, warnings);
        RegisterSingle(cfg.Keybinds.Overview, "overview", ToggleOverview, warnings);
        RegisterSingle(cfg.Keybinds.ToggleMode, "toggle mode", ToggleMode, warnings);
        RegisterSingle(cfg.Keybinds.RestoreAll, "restore all", () => _engine.RestoreAllWindows(), warnings);
        RegisterSingle(cfg.Keybinds.ToggleScratchpad, "toggle scratchpad", ToggleScratchpad, warnings);
        RegisterSingle(cfg.Keybinds.MoveToScratchpad, "send/remove scratchpad", ToggleActiveWindowScratchpad, warnings);

        return warnings;
    }

    private void RegisterSingle(string combo, string label, Action callback, List<string> warnings)
    {
        if (HotkeyParser.TryParseHotkey(combo, out uint mod, out uint vk))
        {
            if (!_hotkeys.Register(mod, vk, callback))
                warnings.Add($"{combo} unavailable");
        }
        else
        {
            warnings.Add($"Invalid {label} hotkey '{combo}'");
        }
    }

    private void ScheduleSessionSave()
    {
        if (!_config.Current.SaveAndRestoreSession)
            return;

        _sessionSaveTimer.Stop();
        _sessionSaveTimer.Start();
    }

    private void SaveSessionManual()
    {
        _session.Save(_engine.ExportSessionState());
        ShowScratchpadToast(IntPtr.Zero, "Session Saved", "Workspace and Scratchpad layout saved", isWarning: false, iconPathData: VectorIcons.Check);
    }

    private void OnScratchpadOverlaysChanged()
    {
        if (Dispatcher.CheckAccess())
            SyncScratchpadDimOverlays();
        else
            Dispatcher.Invoke(SyncScratchpadDimOverlays);
    }

    private void OnScratchpadZOrderNeedsSync()
    {
        if (Dispatcher.CheckAccess())
            EnsureScratchpadOverlayZOrder();
        else
            Dispatcher.BeginInvoke(EnsureScratchpadOverlayZOrder);
    }

    private void OnSettingsWindowFocusChanged()
    {
        // Defer one tick so Windows finishes its focus Z-order swap before we anchor DimOverlay underneath
        Dispatcher.BeginInvoke(EnsureScratchpadOverlayZOrder);
    }

    private void RefreshPersistentBarScratchpadBadges()
    {
        bool spEnabled = _config.Current.Scratchpad.Enabled;
        foreach (var (handle, bar) in _barsByMonitor)
        {
            bool enabledHere = spEnabled && !_engine.IsScratchpadMonitorDisabled(handle);
            bool openHere = _engine.IsScratchpadOpenOnMonitor(handle);
            int countHere = _engine.GetScratchpadWindowCount(handle);
            bar.UpdateScratchpadBadge(enabledHere, openHere, countHere);
        }
    }

    private IntPtr FindLowestInteractiveTopmostHandle()
    {
        var interactive = new HashSet<IntPtr>(_engine.GetAllOpenScratchpadWindows());
        if (_settingsWindow is { IsVisible: true })
        {
            IntPtr settingsHwnd = _settingsWindow.NativeHandle;
            if (settingsHwnd != IntPtr.Zero)
                interactive.Add(settingsHwnd);
        }

        if (interactive.Count == 0)
            return IntPtr.Zero;

        IntPtr lowest = IntPtr.Zero;
        IntPtr cur = NativeMethods.GetTopWindow(IntPtr.Zero);
        int safety = 0;

        while (cur != IntPtr.Zero && safety++ < 256)
        {
            long exStyle = NativeMethods.GetWindowLongPtr(cur, NativeMethods.GWL_EXSTYLE).ToInt64();
            if ((exStyle & NativeMethods.WS_EX_TOPMOST) == 0)
                break;

            if (interactive.Contains(cur))
                lowest = cur;

            cur = NativeMethods.GetWindow(cur, NativeMethods.GW_HWNDNEXT);
        }

        return lowest;
    }

    private void EnsureScratchpadOverlayZOrder()
    {
        var openMonitors = _engine.GetOpenScratchpadMonitors();
        if (!_config.Current.Scratchpad.Enabled || openMonitors.Count == 0)
        {
            if (_settingsWindow is { IsVisible: true })
                _settingsWindow.SetScratchpadTopmost(false);
            return;
        }

        // Ensure Settings stays in the topmost band alongside scratchpad apps (without yanking it above a focused scratchpad window)
        if (_settingsWindow is { IsVisible: true })
            _settingsWindow.SetScratchpadTopmost(true, raiseToTop: false);

        IntPtr lowestInteractive = FindLowestInteractiveTopmostHandle();

        foreach (var (monHandle, dim) in _scratchpadDimOverlays)
        {
            if (dim.IsVisible)
                dim.PlaceBehind(lowestInteractive);

            if (_barsByMonitor.TryGetValue(monHandle, out var bar))
                bar.BringToTopNoActivate();
            if (_osdByMonitor.TryGetValue(monHandle, out var osd))
                osd.BringToTopNoActivate();
            if (_scratchpadToastsByMonitor.TryGetValue(monHandle, out var toast))
                toast.BringToTopNoActivate();
        }
    }

    private void SyncScratchpadDimOverlays()
    {
        _monitors.Refresh();
        var spCfg = _config.Current.Scratchpad;
        var openMonitors = _engine.GetOpenScratchpadMonitors();
        var theme = CurrentTheme;

        RefreshPersistentBarScratchpadBadges();

        if (!spCfg.Enabled || openMonitors.Count == 0)
        {
            _scratchpadSuppressionTimer.Stop();
            foreach (var dim in _scratchpadDimOverlays.Values)
                dim.HideDim();

            if (_settingsWindow is { IsVisible: true })
                _settingsWindow.SetScratchpadTopmost(false);
            return;
        }

        if (!_scratchpadSuppressionTimer.IsEnabled && (spCfg.HideOnFullscreenApps || spCfg.SuppressedProcesses.Count > 0))
            _scratchpadSuppressionTimer.Start();
        else if (_scratchpadSuppressionTimer.IsEnabled && !spCfg.HideOnFullscreenApps && spCfg.SuppressedProcesses.Count == 0)
            _scratchpadSuppressionTimer.Stop();

        bool blockBg = spCfg.BlockBackgroundInteraction;

        // Promote Settings into the topmost band BEFORE placing dim overlays so we can anchor overlays strictly beneath it
        if (_settingsWindow is { IsVisible: true })
            _settingsWindow.SetScratchpadTopmost(true, raiseToTop: false);

        IntPtr lowestInteractive = FindLowestInteractiveTopmostHandle();

        foreach (var mon in _monitors.Monitors)
        {
            IntPtr monHandle = mon.Handle;
            bool isOpenHere = openMonitors.Contains(monHandle);

            // Never dim/block a non-active monitor running a fullscreen game or suppressed program
            bool skipSuppressedOther = !isOpenHere && _engine.IsMonitorSuppressedForScratchpad(monHandle);

            int dimPct = skipSuppressedOther
                ? 0
                : (isOpenHere
                    ? (spCfg.DimActiveMonitor ? spCfg.ActiveMonitorDimOpacity : 0)
                    : (spCfg.DimOtherMonitors ? spCfg.OtherMonitorsDimOpacity : 0));

            bool blockHere = blockBg && !skipSuppressedOther && (isOpenHere || spCfg.Mode == ScratchpadMode.Global || spCfg.DimOtherMonitors);
            bool shouldShowOverlay = !skipSuppressedOther && (dimPct > 0 || blockHere);

            if (shouldShowOverlay)
            {
                if (!_scratchpadDimOverlays.TryGetValue(monHandle, out var dim))
                {
                    dim = new ScratchpadDimOverlayWindow();
                    _scratchpadDimOverlays[monHandle] = dim;
                }

                dim.ShowOverlay(
                    mon,
                    theme,
                    dimPct,
                    blockHere,
                    blockHere ? () => _engine.RefocusActiveScratchpad(isOpenHere ? monHandle : IntPtr.Zero) : null,
                    lowestInteractive);
            }
            else if (_scratchpadDimOverlays.TryGetValue(monHandle, out var existing))
            {
                existing.HideDim();
            }

            if (isOpenHere)
                _engine.RaiseOpenScratchpadWindows(monHandle);
        }

        // Final exact pass so DimOverlay is guaranteed strictly below Settings & all open scratchpad apps
        EnsureScratchpadOverlayZOrder();
    }

    private void ShowScratchpadToast(
        IntPtr targetMonitorHandle,
        string title,
        string detail,
        bool isWarning,
        ScratchpadConfig? overrideConfig = null,
        ThemePalette? overrideTheme = null,
        WindowBackdrop? overrideBackdrop = null,
        string? iconPathData = null)
    {
        var spCfg = overrideConfig ?? _config.Current.Scratchpad;
        if (!spCfg.ShowToast && overrideConfig is null)
            return;

        var theme = overrideTheme ?? CurrentTheme;
        var backdrop = overrideBackdrop ?? _config.Current.Backdrop;
        var targets = _engine.GetToastTargetMonitors(targetMonitorHandle, spCfg.Mode);

        foreach (var mon in targets)
        {
            if (!_scratchpadToastsByMonitor.TryGetValue(mon.Handle, out var toast))
            {
                toast = new ScratchpadToastWindow();
                _scratchpadToastsByMonitor[mon.Handle] = toast;
            }

            toast.ShowToast(mon, title, detail, isWarning, spCfg, theme, backdrop, iconPathData);
        }
    }

    private void ToggleScratchpad()
    {
        var result = _engine.ToggleScratchpadOnActiveMonitor();
        HandleScratchpadToggleResult(result);
    }

    private void ToggleScratchpadForMonitor(IntPtr monitorHandle)
    {
        var result = _engine.ToggleScratchpadOnMonitor(monitorHandle);
        HandleScratchpadToggleResult(result);
    }

    private void HandleScratchpadToggleResult((bool IsOpen, int WindowCount, bool Disabled, string? SuppressedReason, IntPtr TargetMonitor)? result)
    {
        if (result is null)
            return;

        IntPtr targetMon = result.Value.TargetMonitor;

        if (!string.IsNullOrEmpty(result.Value.SuppressedReason))
        {
            ShowScratchpadToast(targetMon, "Scratchpad Unavailable", result.Value.SuppressedReason, isWarning: true);
            return;
        }

        if (result.Value.Disabled)
        {
            string reason = _config.Current.Scratchpad.Enabled
                ? "Disabled on this monitor"
                : "Disabled in Settings";
            ShowScratchpadToast(targetMon, "Scratchpad Disabled", reason, isWarning: true);
            return;
        }

        if (!result.Value.IsOpen && result.Value.WindowCount == 0)
        {
            ShowScratchpadToast(
                targetMon,
                "Scratchpad Empty",
                $"Press {_config.Current.Keybinds.MoveToScratchpad} to stash an app",
                isWarning: false);
        }
    }

    private void ToggleActiveWindowScratchpad()
    {
        var result = _engine.ToggleActiveWindowScratchpad();
        if (result is null)
            return;

        ScheduleSessionSave();

        string title = string.IsNullOrWhiteSpace(result.Value.Title) ? "Window" : result.Value.Title;
        if (result.Value.AddedToScratchpad)
        {
            ShowScratchpadToast(
                IntPtr.Zero,
                $"Sent to Scratchpad ({result.Value.Count})",
                $"{title} · {_config.Current.Keybinds.ToggleScratchpad} to toggle",
                isWarning: false,
                iconPathData: VectorIcons.Scratchpad);
        }
        else
        {
            ShowScratchpadToast(
                IntPtr.Zero,
                "Removed from Scratchpad",
                title,
                isWarning: false,
                iconPathData: VectorIcons.Scratchpad);
        }
    }

    private void SyncEdgePeekTimer()
    {
        if (_config.Current.EdgePeek.Enabled)
        {
            if (!_edgePeekTimer.IsEnabled)
                _edgePeekTimer.Start();
        }
        else
        {
            _edgePeekTimer.Stop();
            DismissEdgePeek(immediate: true);
        }
    }

    private void DismissEdgePeek(bool immediate = false)
    {
        _edgeHoverMonitor = IntPtr.Zero;
        _edgeHoverSide = null;
        _edgeHoverStartTick = 0;
        _edgePeekLeaveTick = 0;
        _edgePeekIsDemoPreview = false;
        _edgePeekWindow?.HidePeek(immediate);
    }

    private static bool IsAnyMouseButtonPressed() =>
        (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LBUTTON) & 0x8000) != 0
        || (NativeMethods.GetAsyncKeyState(NativeMethods.VK_RBUTTON) & 0x8000) != 0
        || (NativeMethods.GetAsyncKeyState(NativeMethods.VK_MBUTTON) & 0x8000) != 0;

    private bool HasAdjacentMonitorOnEdge(MonitorState monitor, EdgePeekSide side, int cursorY)
    {
        const int seamTolerance = 10;
        foreach (var other in _monitors.Monitors)
        {
            if (other.Handle == monitor.Handle)
                continue;

            bool verticalOverlap = cursorY >= other.Bounds.Top - seamTolerance && cursorY <= other.Bounds.Bottom + seamTolerance;
            if (!verticalOverlap)
                continue;

            if (side == EdgePeekSide.Left && Math.Abs(other.Bounds.Right - monitor.Bounds.Left) <= seamTolerance)
                return true;
            if (side == EdgePeekSide.Right && Math.Abs(other.Bounds.Left - monitor.Bounds.Right) <= seamTolerance)
                return true;
        }
        return false;
    }

    private void PollEdgePeek()
    {
        var epCfg = _config.Current.EdgePeek;
        if (!epCfg.Enabled && !_edgePeekIsDemoPreview)
            return;

        if (!NativeMethods.GetCursorPos(out var pt))
            return;

        long now = Environment.TickCount64;

        // If a peek window is currently visible, keep it open while the cursor stays on the preview or its trigger edge
        if (_edgePeekWindow is { IsPeeking: true })
        {
            if (_overviewWindow is { IsVisible: true })
            {
                DismissEdgePeek(immediate: true);
                return;
            }

            bool onPreview = _edgePeekWindow.ContainsScreenPoint(pt.X, pt.Y, padPx: 14);
            bool onTriggerEdge = false;
            var peekMon = _monitors.GetMonitorByHandle(_edgePeekWindow.MonitorHandle);
            if (peekMon is not null)
            {
                double scale = peekMon.DpiScale > 0 ? peekMon.DpiScale : 1.0;
                int trigPx = Math.Max(4, (int)Math.Round(epCfg.EdgeTriggerPx * scale) + 6);
                bool inY = pt.Y >= peekMon.WorkArea.Top && pt.Y <= peekMon.WorkArea.Bottom;
                if (inY)
                {
                    onTriggerEdge = _edgePeekWindow.ActiveSide == EdgePeekSide.Left
                        ? (pt.X >= peekMon.Bounds.Left && pt.X <= peekMon.Bounds.Left + trigPx)
                        : (pt.X <= peekMon.Bounds.Right && pt.X >= peekMon.Bounds.Right - trigPx);
                }
            }

            if (onPreview || onTriggerEdge)
            {
                _edgePeekLeaveTick = 0;
                return;
            }

            if (_edgePeekLeaveTick == 0)
            {
                _edgePeekLeaveTick = now;
                return;
            }

            int graceMs = _edgePeekIsDemoPreview ? 450 : 180;
            if (now - _edgePeekLeaveTick >= graceMs)
                DismissEdgePeek(immediate: false);
            return;
        }

        if (!epCfg.Enabled)
            return;

        if (now < _edgePeekCooldownUntilTick)
            return;

        // Never trigger while dragging windows, selecting text, or while Overview is open
        if (IsAnyMouseButtonPressed() || _overviewWindow is { IsVisible: true })
        {
            _edgeHoverMonitor = IntPtr.Zero;
            _edgeHoverSide = null;
            return;
        }

        IntPtr monHandle = NativeMethods.MonitorFromPoint(pt, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var mon = _monitors.GetMonitorByHandle(monHandle);
        if (mon is null || _engine.IsMonitorDisabled(monHandle) || _engine.IsScratchpadOpenOnMonitor(monHandle))
        {
            _edgeHoverMonitor = IntPtr.Zero;
            _edgeHoverSide = null;
            _edgePeekRequireLeaveEdge = false;
            return;
        }

        double dpiScale = mon.DpiScale > 0 ? mon.DpiScale : 1.0;
        int triggerPx = Math.Max(1, (int)Math.Round(epCfg.EdgeTriggerPx * dpiScale));
        int cornerDeadZonePx = (int)Math.Round(56 * dpiScale);

        bool inVerticalSafeZone =
            pt.Y >= mon.WorkArea.Top + cornerDeadZonePx &&
            pt.Y <= mon.WorkArea.Bottom - cornerDeadZonePx;

        EdgePeekSide? side = null;
        if (inVerticalSafeZone)
        {
            if (pt.X >= mon.Bounds.Left && pt.X < mon.Bounds.Left + triggerPx)
                side = EdgePeekSide.Left;
            else if (pt.X <= mon.Bounds.Right && pt.X > mon.Bounds.Right - triggerPx)
                side = EdgePeekSide.Right;
        }

        if (side is null)
        {
            _edgeHoverMonitor = IntPtr.Zero;
            _edgeHoverSide = null;
            _edgePeekRequireLeaveEdge = false;
            return;
        }

        if (_edgePeekRequireLeaveEdge)
            return;

        if (epCfg.IgnoreSharedMonitorEdges && HasAdjacentMonitorOnEdge(mon, side.Value, pt.Y))
        {
            _edgeHoverMonitor = IntPtr.Zero;
            _edgeHoverSide = null;
            return;
        }

        if (_edgeHoverMonitor != monHandle || _edgeHoverSide != side.Value)
        {
            _edgeHoverMonitor = monHandle;
            _edgeHoverSide = side.Value;
            _edgeHoverStartTick = now;
            return;
        }

        if (now - _edgeHoverStartTick < Math.Clamp(epCfg.HoverDelayMs, 150, 1500))
            return;

        // Re-verify fullscreen suppression only once dwell delay completes (zero idle polling cost!)
        if (epCfg.HideOnFullscreenApps && _engine.IsMonitorRunningFullscreenApp(monHandle))
        {
            _edgePeekRequireLeaveEdge = true;
            return;
        }

        int delta = side.Value == EdgePeekSide.Left ? -1 : 1;
        int? targetWs = _engine.GetAdjacentWorkspaceNumber(monHandle, delta);
        if (targetWs is null)
        {
            _edgePeekRequireLeaveEdge = true;
            return;
        }

        var previewData = _engine.GetPreviewForWorkspace(monHandle, targetWs.Value);
        if (previewData is null)
            return;

        EnsureEdgePeekWindow();
        var snapshot = epCfg.PreviewMode == EdgePeekPreviewMode.StatePreview
            ? _snapshotCache.GetSnapshot(monHandle, targetWs.Value)
            : null;

        _edgePeekIsDemoPreview = false;
        _edgePeekLeaveTick = 0;
        _edgePeekWindow!.ShowPeek(
            previewData,
            side.Value,
            snapshot,
            epCfg,
            CurrentTheme,
            _config.Current.Backdrop,
            _config.Current.WindowOpacity,
            pt.Y);
    }

    private void EnsureEdgePeekWindow()
    {
        if (_edgePeekWindow is null || _edgePeekWindow.IsClosed)
        {
            _edgePeekWindow = new WorkspaceEdgePeekWindow((monHandle, ws, focusHwnd) =>
            {
                _edgePeekCooldownUntilTick = Environment.TickCount64 + 650;
                _edgePeekRequireLeaveEdge = true;
                _edgeHoverMonitor = IntPtr.Zero;
                _edgeHoverSide = null;
                if (focusHwnd != IntPtr.Zero)
                    _engine.SwitchWorkspaceAndFocusWindow(monHandle, ws, focusHwnd);
                else
                    _engine.SwitchWorkspaceOnMonitor(monHandle, ws);
            });
            _edgePeekWindow.Closed += (_, _) => _edgePeekWindow = null;
        }
    }

    private void PreviewEdgePeekFromSettings(
        EdgePeekConfig draftCfg,
        ThemePalette previewTheme,
        WindowBackdrop previewBackdrop,
        int previewWindowOpacity)
    {
        _monitors.Refresh();
        IntPtr activeMon = _monitors.GetActiveMonitor(_config.Current.TargetMode);
        if (_engine.IsMonitorDisabled(activeMon))
        {
            var firstEnabled = _monitors.Monitors.FirstOrDefault(m => !_engine.IsMonitorDisabled(m.Handle));
            if (firstEnabled is null)
            {
                ShowScratchpadToast(activeMon, "Edge Peek Preview", "All monitors have Workspaces disabled", isWarning: true, iconPathData: VectorIcons.EdgePeek);
                return;
            }
            activeMon = firstEnabled.Handle;
        }

        int? targetWs = _engine.GetAdjacentWorkspaceNumber(activeMon, 1)
            ?? _engine.GetAdjacentWorkspaceNumber(activeMon, -1);
        int wsToShow = targetWs ?? _engine.GetActiveWorkspace(activeMon);

        var data = _engine.GetPreviewForWorkspace(activeMon, wsToShow);
        if (data is null)
            return;

        var snapshot = draftCfg.PreviewMode == EdgePeekPreviewMode.StatePreview
            ? _snapshotCache.GetSnapshot(activeMon, wsToShow)
            : null;

        // If previewing StatePreview and no cached snapshot exists for that workspace yet, capture current monitor as a live demo sample
        if (draftCfg.PreviewMode == EdgePeekPreviewMode.StatePreview && snapshot is null)
        {
            _snapshotCache.CaptureWorkArea(data.Monitor, _engine.GetActiveWorkspace(activeMon));
            snapshot = _snapshotCache.GetSnapshot(activeMon, _engine.GetActiveWorkspace(activeMon));
        }

        EnsureEdgePeekWindow();
        if (!_edgePeekTimer.IsEnabled)
            _edgePeekTimer.Start();

        _edgePeekIsDemoPreview = true;
        _edgePeekLeaveTick = Environment.TickCount64;
        _edgePeekWindow!.ShowPeek(
            data,
            EdgePeekSide.Right,
            snapshot,
            draftCfg,
            previewTheme,
            previewBackdrop,
            previewWindowOpacity,
            cursorScreenY: null,
            isPreviewDemo: true);
    }

    private void TogglePin()
    {
        var result = _engine.TogglePinActiveWindow();
        if (result is null) return;

        string header = result.Value.IsPinned ? "Window Pinned" : "Window Unpinned";
        string title = string.IsNullOrWhiteSpace(result.Value.Title) ? "Active window" : result.Value.Title;
        ShowScratchpadToast(IntPtr.Zero, header, title, isWarning: false, iconPathData: VectorIcons.Pin);
    }

    private void ToggleOverview()
    {
        var activeMon = _monitors.GetActiveMonitor(_config.Current.TargetMode);
        ToggleOverviewForMonitor(activeMon);
    }

    private void ToggleOverviewForMonitor(IntPtr monitorHandle)
    {
        DismissEdgePeek(immediate: true);
        Dispatcher.Invoke(() =>
        {
            if (_overviewWindow is { IsVisible: true })
            {
                _overviewWindow.SafeClose();
                _overviewWindow = null;
                return;
            }

            var data = _engine.GetOverviewForMonitor(monitorHandle);
            if (data is null)
                return;

            _overviewWindow = new WorkspaceOverviewWindow(
                data,
                CurrentTheme,
                _config.Current.Backdrop,
                _config.Current.WindowOpacity,
                ws => _engine.SwitchWorkspaceOnMonitor(monitorHandle, ws),
                targetWs =>
                {
                    int activeWs = _engine.GetActiveWorkspace(monitorHandle);
                    _engine.SwapWorkspacesOnMonitor(monitorHandle, activeWs, targetWs, followActive: true);
                    return _engine.GetOverviewForMonitor(monitorHandle);
                },
                (hwnd, targetWs) =>
                {
                    if (_engine.MoveWindowToWorkspace(hwnd, monitorHandle, targetWs))
                        ScheduleSessionSave();
                    return _engine.GetOverviewForMonitor(monitorHandle);
                },
                (hwnd, ws) => _engine.SwitchWorkspaceAndFocusWindow(monitorHandle, ws, hwnd),
                hwnd =>
                {
                    if (_engine.TogglePinWindow(hwnd) is not null)
                        ScheduleSessionSave();
                    return _engine.GetOverviewForMonitor(monitorHandle);
                });
            _overviewWindow.Closed += (_, _) => _overviewWindow = null;
            _overviewWindow.Show();
        });
    }

    private void OpenSettings() => OpenSettingsTab("General");

    private void OpenSettingsTab(string initialTab)
    {
        Dispatcher.Invoke(() =>
        {
            if (_settingsWindow is { IsVisible: true })
            {
                if (_engine.GetOpenScratchpadMonitors().Count > 0)
                    _settingsWindow.SetScratchpadTopmost(true, raiseToTop: true);
                _settingsWindow.OpenTab(initialTab, _availableUpdate);
                EnsureScratchpadOverlayZOrder();
                return;
            }

            _settingsWindow = new SettingsWindow(
                _config,
                _monitors,
                updated =>
                {
                    _config.Save(updated, notify: false);
                    return ApplyConfiguration(updated);
                },
                PrepareForUpdateExit,
                initialTab,
                _availableUpdate,
                (draftSpCfg, previewTheme, previewBackdrop) =>
                {
                    IntPtr targetMon = _monitors.GetActiveMonitor(_config.Current.TargetMode);
                    string scopeNote = draftSpCfg.Mode == ScratchpadMode.Global ? "Global" : "Independent";
                    ShowScratchpadToast(
                        targetMon,
                        "Scratchpad Unavailable",
                        $"Fullscreen app active · {scopeNote} preview",
                        isWarning: true,
                        overrideConfig: draftSpCfg,
                        overrideTheme: previewTheme,
                        overrideBackdrop: previewBackdrop,
                        iconPathData: VectorIcons.Scratchpad);
                },
                PreviewEdgePeekFromSettings);
            _settingsWindow.WindowFocusChanged += OnSettingsWindowFocusChanged;
            _settingsWindow.Closed += (_, _) =>
            {
                _settingsWindow = null;
                EnsureScratchpadOverlayZOrder();
            };
            if (_engine.GetOpenScratchpadMonitors().Count > 0)
                _settingsWindow.Topmost = true;
            _settingsWindow.Show();
            if (_engine.GetOpenScratchpadMonitors().Count > 0)
            {
                _settingsWindow.SetScratchpadTopmost(true, raiseToTop: true);
                EnsureScratchpadOverlayZOrder();
            }
        });
    }

    private void ToggleMode()
    {
        var nextMode = _engine.Mode == WorkspaceMode.Independent
            ? WorkspaceMode.Global
            : WorkspaceMode.Independent;

        _config.Current.Mode = nextMode;
        _config.Save(_config.Current, notify: false);
        _engine.SetMode(nextMode);
        UpdateTrayAppearance();
        ShowScratchpadToast(
            IntPtr.Zero,
            $"Workspace Mode: {nextMode}",
            nextMode == WorkspaceMode.Global ? "All monitors switch together" : "Monitors switch independently",
            isWarning: false,
            iconPathData: VectorIcons.Sliders);
    }

    private Icon LoadAppIcon()
    {
        try
        {
            var streamInfo = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (streamInfo?.Stream is not null)
            {
                using var stream = streamInfo.Stream;
                _customTrayIcon = new Icon(stream);
                return _customTrayIcon;
            }
        }
        catch { }
        return SystemIcons.Application;
    }

    private void UpdateTrayAppearance()
    {
        if (_trayIcon is not null)
            _trayIcon.Text = $"Workspaces — {_engine.Mode}";
        if (_trayMenu is not null)
            _trayMenu.Renderer = new ModernTrayMenuRenderer(CurrentTheme);
    }

    private void SetupTrayIcon()
    {
        _trayMenu = new Forms.ContextMenuStrip
        {
            ShowImageMargin = false,
            Font = new Font("Segoe UI", 9.5f),
            Padding = new Forms.Padding(2, 4, 2, 4),
            Renderer = new ModernTrayMenuRenderer(CurrentTheme)
        };

        _trayMenu.HandleCreated += (_, _) => ModernTrayMenuRenderer.ApplyRoundedCorners(_trayMenu.Handle);

        var headerItem = new Forms.ToolStripMenuItem($"Workspaces v{UpdateManager.CurrentVersionString}")
        {
            Enabled = false,
            Font = new Font("Segoe UI", 9.5f, System.Drawing.FontStyle.Bold)
        };
        _trayMenu.Items.Add(headerItem);
        _trayMenu.Items.Add(new Forms.ToolStripSeparator());

        _trayMenu.Items.Add("Workspace Overview", null, (_, _) => ToggleOverview());
        _trayMenu.Items.Add("Toggle Scratchpad", null, (_, _) => ToggleScratchpad());
        _trayMenu.Items.Add("Send / Remove Active App (Scratchpad)", null, (_, _) => ToggleActiveWindowScratchpad());
        _trayMenu.Items.Add("Pin / Unpin Active Window", null, (_, _) => TogglePin());
        _trayMenu.Items.Add("Pin Active App to This Workspace", null, (_, _) => BindActiveAppToCurrentWorkspace());
        _trayMenu.Items.Add("Settings...", null, (_, _) => OpenSettings());
        _trayMenu.Items.Add("Toggle Independent / Global", null, (_, _) => ToggleMode());
        _trayMenu.Items.Add("Save Session Now", null, (_, _) => SaveSessionManual());
        _trayMenu.Items.Add("Restore All Windows", null, (_, _) => _engine.RestoreAllWindows());
        _updateMenuItem = new Forms.ToolStripMenuItem("Check for Updates...", null, (_, _) => OpenSettingsTab("Updates"));
        _trayMenu.Items.Add(_updateMenuItem);
        _trayMenu.Items.Add(new Forms.ToolStripSeparator());
        _trayMenu.Items.Add("Exit", null, (_, _) => Shutdown());

        foreach (Forms.ToolStripItem item in _trayMenu.Items)
        {
            if (item is Forms.ToolStripMenuItem)
                item.Padding = new Forms.Padding(8, 5, 8, 5);
        }

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = LoadAppIcon(),
            Text = $"Workspaces — {_engine.Mode}",
            ContextMenuStrip = _trayMenu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => OpenSettings();
        _trayIcon.BalloonTipClicked += (_, _) => { if (_availableUpdate is not null) OpenSettingsTab("Updates"); };
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _isShuttingDown = true;
        SystemEvents.DisplaySettingsChanged -= OnSystemDisplaySettingsChanged;
        if (_config is not null && _engine is not null)
        {
            if (_config.Current.SaveAndRestoreSession)
                _session?.Save(_engine.ExportSessionState());

            _engine.RestoreAllWindows();
        }
        _windowWatcher?.Dispose();
        _hotkeys?.Dispose();
        _config?.Dispose();
        foreach (var osd in _osdByMonitor.Values)
            osd.Close();
        foreach (var bar in _barsByMonitor.Values)
            bar.Close();
        _sessionSaveTimer?.Stop();
        _scratchpadSuppressionTimer?.Stop();
        _edgePeekTimer?.Stop();
        _edgePeekWindow?.Close();
        _snapshotCache.Dispose();
        foreach (var overlay in _transitionOverlays.Values)
            overlay.Close();
        foreach (var dim in _scratchpadDimOverlays.Values)
            dim.Close();
        foreach (var toast in _scratchpadToastsByMonitor.Values)
            toast.Close();
        _overviewWindow?.SafeClose();
        _settingsWindow?.Close();
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _customTrayIcon?.Dispose();
        ReleaseInstanceMutex();
        base.OnExit(e);
    }
}
