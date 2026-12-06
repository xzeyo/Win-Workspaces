namespace Workspaces.Core;

public sealed class AppConfig
{
    public WorkspaceMode Mode { get; set; } = WorkspaceMode.Independent;
    public MonitorTargetMode TargetMode { get; set; } = MonitorTargetMode.Cursor;
    public int WorkspaceCount { get; set; } = 4;
    public bool WrapAround { get; set; } = true;
    public AppTheme Theme { get; set; } = AppTheme.Midnight;
    public WindowBackdrop Backdrop { get; set; } = WindowBackdrop.Acrylic;
    public bool ShowOsd { get; set; } = true;
    public OsdPosition OsdPosition { get; set; } = OsdPosition.Bottom;
    public OsdOrientation OsdOrientation { get; set; } = OsdOrientation.Auto;
    public bool ShowPersistentBar { get; set; } = false;
    public bool AutoHidePersistentBar { get; set; } = false;
    public BarPosition PersistentBarPosition { get; set; } = BarPosition.Bottom;
    public SwitchAnimationStyle AnimationStyle { get; set; } = SwitchAnimationStyle.Slide;
    public int AnimationDurationMs { get; set; } = 180;
    public bool StartWithWindows { get; set; } = false;
    public bool SaveAndRestoreSession { get; set; } = true;
    public List<string> DisabledMonitors { get; set; } = [];
    public KeybindConfig Keybinds { get; set; } = new();
    public WindowRulesConfig Rules { get; set; } = new();

    public void Normalize()
    {
        WorkspaceCount = Math.Clamp(WorkspaceCount, 2, 9);
        AnimationDurationMs = Math.Clamp(AnimationDurationMs, 60, 600);
        DisabledMonitors ??= [];
        Keybinds ??= new KeybindConfig();
        Rules ??= new WindowRulesConfig();

        if (string.IsNullOrWhiteSpace(Keybinds.SwitchModifier)) Keybinds.SwitchModifier = "Alt";
        if (string.IsNullOrWhiteSpace(Keybinds.MoveModifier)) Keybinds.MoveModifier = "Alt+Shift";
        if (string.IsNullOrWhiteSpace(Keybinds.SwapModifier)) Keybinds.SwapModifier = "Ctrl+Alt";
        if (string.IsNullOrWhiteSpace(Keybinds.SwapNextWorkspace)) Keybinds.SwapNextWorkspace = "Alt+Shift+Right";
        if (string.IsNullOrWhiteSpace(Keybinds.SwapPrevWorkspace)) Keybinds.SwapPrevWorkspace = "Alt+Shift+Left";
        if (string.IsNullOrWhiteSpace(Keybinds.NextWorkspace)) Keybinds.NextWorkspace = "Ctrl+Alt+Right";
        if (string.IsNullOrWhiteSpace(Keybinds.PrevWorkspace)) Keybinds.PrevWorkspace = "Ctrl+Alt+Left";
        if (string.IsNullOrWhiteSpace(Keybinds.MoveToNextMonitor)) Keybinds.MoveToNextMonitor = "Ctrl+Alt+Shift+Right";
        if (string.IsNullOrWhiteSpace(Keybinds.MoveToPrevMonitor)) Keybinds.MoveToPrevMonitor = "Ctrl+Alt+Shift+Left";
        if (string.IsNullOrWhiteSpace(Keybinds.TogglePin)) Keybinds.TogglePin = "Alt+P";
        if (string.IsNullOrWhiteSpace(Keybinds.Overview)) Keybinds.Overview = "Alt+O";
        if (string.IsNullOrWhiteSpace(Keybinds.ToggleMode)) Keybinds.ToggleMode = "Ctrl+Alt+M";
        if (string.IsNullOrWhiteSpace(Keybinds.RestoreAll)) Keybinds.RestoreAll = "Ctrl+Alt+R";

        Rules.IgnoredProcesses ??= [];
        Rules.PinnedProcesses ??= [];
    }
}

public sealed class KeybindConfig
{
    public string SwitchModifier { get; set; } = "Alt";
    public string MoveModifier { get; set; } = "Alt+Shift";
    public string SwapModifier { get; set; } = "Ctrl+Alt";
    public string SwapNextWorkspace { get; set; } = "Alt+Shift+Right";
    public string SwapPrevWorkspace { get; set; } = "Alt+Shift+Left";
    public string NextWorkspace { get; set; } = "Ctrl+Alt+Right";
    public string PrevWorkspace { get; set; } = "Ctrl+Alt+Left";
    public string MoveToNextMonitor { get; set; } = "Ctrl+Alt+Shift+Right";
    public string MoveToPrevMonitor { get; set; } = "Ctrl+Alt+Shift+Left";
    public string TogglePin { get; set; } = "Alt+P";
    public string Overview { get; set; } = "Alt+O";
    public string ToggleMode { get; set; } = "Ctrl+Alt+M";
    public string RestoreAll { get; set; } = "Ctrl+Alt+R";
}

public sealed class WindowRulesConfig
{
    public List<string> IgnoredProcesses { get; set; } = [];
    public List<string> PinnedProcesses { get; set; } = [];
}
