namespace Workspaces.Core;

public enum WorkspaceMode
{
    Independent,
    Global
}

public enum MonitorTargetMode
{
    Cursor,
    FocusedWindow
}

public record MonitorState(IntPtr Handle, string DeviceName, bool IsPrimary);
