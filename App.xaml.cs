using System.Drawing;
using System.Windows;
using Forms = System.Windows.Forms;
using Workspaces.Core;

namespace Workspaces;

public partial class App : System.Windows.Application
{
    private MonitorManager _monitors = null!;
    private WindowTracker _tracker = null!;
    private WorkspaceEngine _engine = null!;
    private HotkeyManager _hotkeys = null!;
    private Forms.NotifyIcon _trayIcon = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _monitors = new MonitorManager();
        _tracker = new WindowTracker();
        _engine = new WorkspaceEngine(_monitors, _tracker);
        _hotkeys = new HotkeyManager();

        AppDomain.CurrentDomain.UnhandledException += (_, _) => _engine.RestoreAllWindows();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => _engine.RestoreAllWindows();
        DispatcherUnhandledException += (_, _) => _engine.RestoreAllWindows();

        RegisterDefaultHotkeys();
        SetupTrayIcon();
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

        _hotkeys.Register(NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, 0x4D, ToggleMode);
        _hotkeys.Register(NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, 0x52, () => _engine.RestoreAllWindows());
    }

    private void ToggleMode()
    {
        _engine.Mode = _engine.Mode == WorkspaceMode.Independent
            ? WorkspaceMode.Global
            : WorkspaceMode.Independent;

        _trayIcon.ShowBalloonTip(1500, "Workspaces", $"Mode: {_engine.Mode}", Forms.ToolTipIcon.Info);
    }

    private void SetupTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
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
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _engine.RestoreAllWindows();
        _hotkeys.Dispose();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        base.OnExit(e);
    }
}
