using System.Drawing;
using System.Windows;
using Forms = System.Windows.Forms;
using Workspaces.Core;
using Workspaces.UI;

namespace Workspaces;

public partial class App : System.Windows.Application
{
    private MonitorManager _monitors = null!;
    private WindowTracker _tracker = null!;
    private WorkspaceEngine _engine = null!;
    private HotkeyManager _hotkeys = null!;
    private Forms.NotifyIcon _trayIcon = null!;

    private readonly Dictionary<IntPtr, WorkspaceOsdWindow> _osdByMonitor = [];
    private WorkspaceOverviewWindow? _overviewWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _monitors = new MonitorManager();
        _tracker = new WindowTracker();
        _engine = new WorkspaceEngine(_monitors, _tracker);
        _hotkeys = new HotkeyManager();

        _engine.WorkspaceSwitched += OnWorkspaceSwitched;

        AppDomain.CurrentDomain.UnhandledException += (_, _) => _engine.RestoreAllWindows();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => _engine.RestoreAllWindows();
        DispatcherUnhandledException += (_, _) => _engine.RestoreAllWindows();

        RegisterDefaultHotkeys();
        SetupTrayIcon();
    }

    private void OnWorkspaceSwitched(MonitorState monitor, int activeWs, int totalWs, WorkspaceMode mode)
    {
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

    private void RegisterDefaultHotkeys()
    {
        for (int i = 1; i <= 4; i++)
        {
            int ws = i;
            uint vk = (uint)(0x30 + i);
            _hotkeys.Register(NativeMethods.MOD_ALT, vk, () => _engine.SwitchWorkspace(ws));
            _hotkeys.Register(NativeMethods.MOD_ALT | NativeMethods.MOD_SHIFT, vk, () => _engine.MoveActiveWindowToWorkspace(ws));
        }

        _hotkeys.Register(NativeMethods.MOD_ALT, 0x4F, ToggleOverview); // Alt + O
        _hotkeys.Register(NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, 0x4D, ToggleMode); // Ctrl + Alt + M
        _hotkeys.Register(NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, 0x52, () => _engine.RestoreAllWindows()); // Ctrl + Alt + R
    }

    private void ToggleMode()
    {
        var nextMode = _engine.Mode == WorkspaceMode.Independent
            ? WorkspaceMode.Global
            : WorkspaceMode.Independent;

        _engine.SetMode(nextMode);
        _trayIcon.ShowBalloonTip(1500, "Workspaces", $"Mode: {nextMode}", Forms.ToolTipIcon.Info);
    }

    private void SetupTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Workspace Overview (Alt + O)", null, (_, _) => ToggleOverview());
        menu.Items.Add("Toggle Independent / Global (Ctrl + Alt + M)", null, (_, _) => ToggleMode());
        menu.Items.Add("Restore All Windows (Ctrl + Alt + R)", null, (_, _) => _engine.RestoreAllWindows());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Shutdown());

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "Workspaces",
            ContextMenuStrip = menu,
            Visible = true
        };
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _engine.RestoreAllWindows();
        _hotkeys.Dispose();
        foreach (var osd in _osdByMonitor.Values)
            osd.Close();
        _overviewWindow?.Close();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        base.OnExit(e);
    }
}
