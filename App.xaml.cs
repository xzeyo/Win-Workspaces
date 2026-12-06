using System.Drawing;
using System.Windows;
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
        _config.ConfigChanged += cfg => Dispatcher.Invoke(() => ApplyConfiguration(cfg));

        AppDomain.CurrentDomain.UnhandledException += (_, _) => _engine.RestoreAllWindows();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => _engine.RestoreAllWindows();
        DispatcherUnhandledException += (_, _) => _engine.RestoreAllWindows();

        ApplyConfiguration(_config.Current);
        SetupTrayIcon();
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

        if (HotkeyParser.TryParseHotkey(cfg.Keybinds.Overview, out uint ovMod, out uint ovVk))
        {
            if (!_hotkeys.Register(ovMod, ovVk, ToggleOverview))
                warnings.Add($"{cfg.Keybinds.Overview} unavailable");
        }
        else
        {
            warnings.Add($"Invalid overview hotkey '{cfg.Keybinds.Overview}'");
        }

        if (HotkeyParser.TryParseHotkey(cfg.Keybinds.ToggleMode, out uint tmMod, out uint tmVk))
        {
            if (!_hotkeys.Register(tmMod, tmVk, ToggleMode))
                warnings.Add($"{cfg.Keybinds.ToggleMode} unavailable");
        }
        else
        {
            warnings.Add($"Invalid toggle mode hotkey '{cfg.Keybinds.ToggleMode}'");
        }

        if (HotkeyParser.TryParseHotkey(cfg.Keybinds.RestoreAll, out uint raMod, out uint raVk))
        {
            if (!_hotkeys.Register(raMod, raVk, () => _engine.RestoreAllWindows()))
                warnings.Add($"{cfg.Keybinds.RestoreAll} unavailable");
        }
        else
        {
            warnings.Add($"Invalid restore hotkey '{cfg.Keybinds.RestoreAll}'");
        }

        return warnings;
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

            _settingsWindow = new SettingsWindow(_config, updated =>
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
