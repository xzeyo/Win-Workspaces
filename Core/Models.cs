using System.Windows.Media;

namespace Workspaces.Core;

public enum WorkspaceMode
{
    Independent,
    Global
}

public enum ScratchpadMode
{
    Independent,
    Global
}

public enum ToastPosition
{
    TopLeft,
    TopCenter,
    TopRight,
    BottomLeft,
    BottomCenter,
    BottomRight
}

public enum ToastSize
{
    Compact,
    Medium,
    Large
}

public enum EdgePeekSide
{
    Left,
    Right
}

public enum EdgePeekPreviewMode
{
    StatePreview,
    Privacy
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
    Slide,
    SlideVertical,
    SlideAuto,
    Parallax,
    Deck,
    Wipe,
    Spring,
    Zoom,
    SlideZoom
}

public enum WindowBackdrop
{
    Acrylic,
    Mica,
    MicaAlt,
    Solid
}

public enum BarPosition
{
    Bottom,
    Top
}

public enum OsdPosition
{
    Bottom,
    Top,
    Left,
    Right,
    Center
}

public enum OsdOrientation
{
    Auto,
    Horizontal,
    Vertical
}

public enum AppTheme
{
    Midnight,
    CatppuccinMocha,
    CatppuccinLatte,
    TokyoNight,
    Nord,
    Dracula,
    RosePine,
    Everforest,
    GruvboxDark,
    OneDark,
    GitHubDark,
    SolarizedDark,
    Kanagawa,
    Synthwave84,
    Monochrome,
    Light,
    Custom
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
    bool IsPinned,
    string ProcessName = "");

public sealed record WorkspaceOverviewData(
    MonitorState Monitor,
    int ActiveWorkspace,
    int WorkspaceCount,
    WorkspaceMode Mode,
    Dictionary<int, List<WindowSnapshot>> WindowsByWorkspace);

public sealed record SingleWorkspacePreviewData(
    MonitorState Monitor,
    int Workspace,
    bool IsActive,
    List<WindowSnapshot> Windows);
