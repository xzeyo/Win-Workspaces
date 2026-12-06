namespace Workspaces.Core;

public sealed class AppConfig
{
    public WorkspaceMode Mode { get; set; } = WorkspaceMode.Independent;
    public MonitorTargetMode TargetMode { get; set; } = MonitorTargetMode.Cursor;
    public int WorkspaceCount { get; set; } = 4;
    public bool ShowOsd { get; set; } = true;
    public KeybindConfig Keybinds { get; set; } = new();

    public void Normalize()
    {
        WorkspaceCount = Math.Clamp(WorkspaceCount, 2, 9);
        Keybinds ??= new KeybindConfig();
        if (string.IsNullOrWhiteSpace(Keybinds.SwitchModifier)) Keybinds.SwitchModifier = "Alt";
        if (string.IsNullOrWhiteSpace(Keybinds.MoveModifier)) Keybinds.MoveModifier = "Alt+Shift";
        if (string.IsNullOrWhiteSpace(Keybinds.Overview)) Keybinds.Overview = "Alt+O";
        if (string.IsNullOrWhiteSpace(Keybinds.ToggleMode)) Keybinds.ToggleMode = "Ctrl+Alt+M";
        if (string.IsNullOrWhiteSpace(Keybinds.RestoreAll)) Keybinds.RestoreAll = "Ctrl+Alt+R";
    }
}

public sealed class KeybindConfig
{
    public string SwitchModifier { get; set; } = "Alt";
    public string MoveModifier { get; set; } = "Alt+Shift";
    public string Overview { get; set; } = "Alt+O";
    public string ToggleMode { get; set; } = "Ctrl+Alt+M";
    public string RestoreAll { get; set; } = "Ctrl+Alt+R";
}
