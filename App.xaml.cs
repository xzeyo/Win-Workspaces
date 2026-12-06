using System.Drawing;
using System.Windows;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using Workspaces.Core;
using Workspaces.UI;

namespace Workspaces;

public partial class App : System.Windows.Application
{
    private ConfigManager _config = null!;
    private MonitorManager _monitors = null!;
    private WindowTracker _tracker = null!;
    private WorkspaceEngine _engine = null!;
    private HotkeyManager _hotkeys = null!;
    private Forms.NotifyIcon _trayIcon = null!;

    private readonly Dictionary<IntPtr, WorkspaceOsdWindow> _osdByMonitor = [];
    private WorkspaceOverviewWindow? _overviewWindow;
    private SettingsWindow? _settingsWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _config = new ConfigManager();
        _monitors = new MonitorManager();
        _tracker = new WindowTracker();
        _engine = new WorkspaceEngine(_monitors, _tracker);
        _hotkeys = new HotkeyManager();

        _engine.WorkspaceSwitched += OnWorkspaceSwitched;
        _hotkeys.DisplayChanged += OnDisplaySettingsChanged;
        SystemEvents.DisplaySettingsChanged += OnSystemDisplaySettingsChanged;
        _config.ConfigChanged += cfg => Dispatcher.Invoke(() => ApplyConfiguration(cfg));

        AppDomain.CurrentDomain.UnhandledException += (_, _) => _engine.RestoreAllWindows();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => _engine.RestoreAllWindows();
        DispatcherUnhandledException += (_, _) => _engine.RestoreAllWindows();

        ApplyConfiguration(_config.Current);
        SetupTrayIcon();
    }

    private void OnSystemDisplaySettingsChanged(object? sender, EventArgs e) => OnDisplaySettingsChanged();

    private void OnDisplaySettingsChanged()
    {
        Dispatcher.Invoke(() =>
        {
            _engine.HandleDisplaySettingsChanged();
            var activeHandles = _monitors.Monitors.Select(m => m.Handle).ToHashSet();
            foreach (var stale in _osdByMonitor.Keys.Where(h => !activeHandles.Contains(h)).ToList())
            {
                _osdByMonitor[stale].Close();
                _osdByMonitor.Remove(stale);
            }
        });
    }

    private List<string> ApplyConfiguration(AppConfig cfg)
    {
        _engine.ApplyConfig(cfg);
        return RegisterConfiguredHotkeys(cfg);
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

        RegisterSingle(cfg.Keybinds.NextWorkspace, "next workspace", () => _engine.SwitchRelativeWorkspace(1), warnings);
        RegisterSingle(cfg.Keybinds.PrevWorkspace, "previous workspace", () => _engine.SwitchRelativeWorkspace(-1), warnings);
        RegisterSingle(cfg.Keybinds.MoveToNextMonitor, "next monitor", () => _engine.MoveActiveWindowToAdjacentMonitor(1), warnings);
        RegisterSingle(cfg.Keybinds.MoveToPrevMonitor, "previous monitor", () => _engine.MoveActiveWindowToAdjacentMonitor(-1), warnings);
        RegisterSingle(cfg.Keybinds.TogglePin, "toggle pin", TogglePin, warnings);
        RegisterSingle(cfg.Keybinds.Overview, "overview", ToggleOverview, warnings);
        RegisterSingle(cfg.Keybinds.ToggleMode, "toggle mode", ToggleMode, warnings);
        RegisterSingle(cfg.Keybinds.RestoreAll, "restore all", () => _engine.RestoreAllWindows(), warnings);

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

    private void TogglePin()
    {
        var result = _engine.TogglePinActiveWindow();
        if (result is null) return;

        string status = result.Value.IsPinned ? "Pinned across all workspaces" : "Unpinned";
        string title = string.IsNullOrWhiteSpace(result.Value.Title) ? "Window" : result.Value.Title;
        _trayIcon.ShowBalloonTip(1500, "Workspaces", $"{title}: {status}", Forms.ToolTipIcon.Info);
    }

    private void OnWorkspaceSwitched(MonitorState monitor, int activeWs, int totalWs, WorkspaceMode mode)
    {
        if (!_config.Current.ShowOsd)
            return;

        Dispatcher.Invoke(() =>
        {
            if (!_osdByMonitor.TryGetValue(monitor.Handle, out var osd))
            {
                osd = new WorkspaceOsdWindow();
                _osdByMonitor[monitor.Handle] = osd;
            }
            osd.ShowIndicator(monitor, activeWs, totalWs, mode);
        });
    }

    private void ToggleOverview()
    {
        Dispatcher.Invoke(() =>
        {
            if (_overviewWindow is { IsVisible: true })
            {
                _overviewWindow.Close();
                _overviewWindow = null;
                return;
            }

            var data = _engine.GetOverviewForActiveMonitor();
            if (data is null)
                return;

            _overviewWindow = new WorkspaceOverviewWindow(data, ws => _engine.SwitchWorkspace(ws));
            _overviewWindow.Closed += (_, _) => _overviewWindow = null;
            _overviewWindow.Show();
        });
    }

    private void OpenSettings()
    {
        Dispatcher.Invoke(() =>
        {
            if (_settingsWindow is { IsVisible: true })
            {
                _settingsWindow.Activate();
                return;
            }

            _settingsWindow = new SettingsWindow(_config, _monitors, updated =>
            {
                _config.Save(updated, notify: false);
                return ApplyConfiguration(updated);
            });
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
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
        _trayIcon.ShowBalloonTip(1500, "Workspaces", $"Mode: {nextMode}", Forms.ToolTipIcon.Info);
    }

    private void SetupTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Workspace Overview", null, (_, _) => ToggleOverview());
        menu.Items.Add("Pin / Unpin Active Window", null, (_, _) => TogglePin());
        menu.Items.Add("Settings...", null, (_, _) => OpenSettings());
        menu.Items.Add("Toggle Independent / Global", null, (_, _) => ToggleMode());
        menu.Items.Add("Restore All Windows", null, (_, _) => _engine.RestoreAllWindows());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Shutdown());

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "Workspaces",
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => OpenSettings();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnSystemDisplaySettingsChanged;
        _engine.RestoreAllWindows();
        _hotkeys.Dispose();
        _config.Dispose();
        foreach (var osd in _osdByMonitor.Values)
            osd.Close();
        _overviewWindow?.Close();
        _settingsWindow?.Close();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        base.OnExit(e);
    }
}
