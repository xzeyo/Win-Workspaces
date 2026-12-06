using System.Windows.Media;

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

public enum SwitchAnimationStyle
{
    None,
    Fade,
    Slide
}

public enum BarPosition
{
    Bottom,
    Top
}

public sealed record MonitorState(
    IntPtr Handle,
    string DeviceName,
    bool IsPrimary,
    NativeMethods.RECT Bounds,
    NativeMethods.RECT WorkArea,
    double DpiScale);

public sealed record WindowSnapshot(
    IntPtr Handle,
    string Title,
    NativeMethods.RECT Bounds,
    ImageSource? Icon,
    bool IsPinned);

public sealed record WorkspaceOverviewData(
    MonitorState Monitor,
    int ActiveWorkspace,
    int WorkspaceCount,
    WorkspaceMode Mode,
    Dictionary<int, List<WindowSnapshot>> WindowsByWorkspace);
