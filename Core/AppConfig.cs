namespace Workspaces.Core;

public sealed class AppConfig
{
    public WorkspaceMode Mode { get; set; } = WorkspaceMode.Independent;
    public MonitorTargetMode TargetMode { get; set; } = MonitorTargetMode.Cursor;
    public int WorkspaceCount { get; set; } = 4;
    public bool WrapAround { get; set; } = true;
    public AppTheme Theme { get; set; } = AppTheme.Midnight;
    public WindowBackdrop Backdrop { get; set; } = WindowBackdrop.Acrylic;
    public int PanelOpacity { get; set; } = 70;
    public int WindowOpacity { get; set; } = 40; // backdrop tint strength (0 = pure blur, 100 = dense tint)
    public CustomThemeConfig CustomTheme { get; set; } = new();
    public bool ShowOsd { get; set; } = true;
    public OsdPosition OsdPosition { get; set; } = OsdPosition.Bottom;
    public OsdOrientation OsdOrientation { get; set; } = OsdOrientation.Auto;
    public bool ShowPersistentBar { get; set; } = false;
    public bool AutoHidePersistentBar { get; set; } = false;
    public bool ShowBarHoverPreview { get; set; } = true;
    public BarPosition PersistentBarPosition { get; set; } = BarPosition.Bottom;
    public SwitchAnimationStyle AnimationStyle { get; set; } = SwitchAnimationStyle.Slide;
    public int AnimationDurationMs { get; set; } = 180;
    public bool StartWithWindows { get; set; } = false;
    public bool SaveAndRestoreSession { get; set; } = true;
    public List<string> DisabledMonitors { get; set; } = [];
    public KeybindConfig Keybinds { get; set; } = new();
    public WindowRulesConfig Rules { get; set; } = new();
    public ScratchpadConfig Scratchpad { get; set; } = new();
    public EdgePeekConfig EdgePeek { get; set; } = new();
    public UpdateConfig Updates { get; set; } = new();


    public AppConfig Clone() => new()
    {
        Mode = Mode,
        TargetMode = TargetMode,
        WorkspaceCount = WorkspaceCount,
        WrapAround = WrapAround,
        Theme = Theme,
        Backdrop = Backdrop,
        PanelOpacity = PanelOpacity,
        WindowOpacity = WindowOpacity,
        CustomTheme = new CustomThemeConfig
        {
            Base = CustomTheme.Base,
            Canvas = CustomTheme.Canvas,
            Text = CustomTheme.Text,
            Accent = CustomTheme.Accent
        },
        ShowOsd = ShowOsd,
        OsdPosition = OsdPosition,
        OsdOrientation = OsdOrientation,
        ShowPersistentBar = ShowPersistentBar,
        AutoHidePersistentBar = AutoHidePersistentBar,
        ShowBarHoverPreview = ShowBarHoverPreview,
        PersistentBarPosition = PersistentBarPosition,
        AnimationStyle = AnimationStyle,
        AnimationDurationMs = AnimationDurationMs,
        StartWithWindows = StartWithWindows,
        SaveAndRestoreSession = SaveAndRestoreSession,
        DisabledMonitors = [.. DisabledMonitors],
        Keybinds = new KeybindConfig
        {
            SwitchModifier = Keybinds.SwitchModifier,
            MoveModifier = Keybinds.MoveModifier,
            SwapModifier = Keybinds.SwapModifier,
            SwapNextWorkspace = Keybinds.SwapNextWorkspace,
            SwapPrevWorkspace = Keybinds.SwapPrevWorkspace,
            NextWorkspace = Keybinds.NextWorkspace,
            PrevWorkspace = Keybinds.PrevWorkspace,
            MoveToNextMonitor = Keybinds.MoveToNextMonitor,
            MoveToPrevMonitor = Keybinds.MoveToPrevMonitor,
            TogglePin = Keybinds.TogglePin,
            Overview = Keybinds.Overview,
            ToggleMode = Keybinds.ToggleMode,
            RestoreAll = Keybinds.RestoreAll,
            ToggleScratchpad = Keybinds.ToggleScratchpad,
            MoveToScratchpad = Keybinds.MoveToScratchpad
        },
        Rules = new WindowRulesConfig
        {
            SwitchToWorkspaceOnOpen = Rules.SwitchToWorkspaceOnOpen,
            IgnoredProcesses = [.. Rules.IgnoredProcesses],
            PinnedProcesses = [.. Rules.PinnedProcesses],
            WorkspaceApps = Rules.WorkspaceApps
                .Select(r => new AppWorkspaceRule
                {
                    ProcessName = r.ProcessName,
                    Workspace = r.Workspace,
                    MonitorDeviceName = r.MonitorDeviceName,
                    SwitchToWorkspace = r.SwitchToWorkspace
                })
                .ToList()
        },
        Scratchpad = new ScratchpadConfig
        {
            Enabled = Scratchpad.Enabled,
            Mode = Scratchpad.Mode,
            WindowOpacity = Scratchpad.WindowOpacity,
            DimActiveMonitor = Scratchpad.DimActiveMonitor,
            ActiveMonitorDimOpacity = Scratchpad.ActiveMonitorDimOpacity,
            DimOtherMonitors = Scratchpad.DimOtherMonitors,
            OtherMonitorsDimOpacity = Scratchpad.OtherMonitorsDimOpacity,
            BlockBackgroundInteraction = Scratchpad.BlockBackgroundInteraction,
            HideOnFullscreenApps = Scratchpad.HideOnFullscreenApps,
            SuppressedProcesses = [.. Scratchpad.SuppressedProcesses],
            ShowToast = Scratchpad.ShowToast,
            ToastPosition = Scratchpad.ToastPosition,
            ToastSize = Scratchpad.ToastSize,
            ToastDurationMs = Scratchpad.ToastDurationMs,
            ToastOpacity = Scratchpad.ToastOpacity,
            DisabledMonitors = [.. Scratchpad.DisabledMonitors]
        },
        EdgePeek = new EdgePeekConfig
        {
            Enabled = EdgePeek.Enabled,
            PreviewMode = EdgePeek.PreviewMode,
            HoverDelayMs = EdgePeek.HoverDelayMs,
            PeekWidthPercent = EdgePeek.PeekWidthPercent,
            EdgeTriggerPx = EdgePeek.EdgeTriggerPx,
            HideOnFullscreenApps = EdgePeek.HideOnFullscreenApps,
            IgnoreSharedMonitorEdges = EdgePeek.IgnoreSharedMonitorEdges
        },
        Updates = new UpdateConfig
        {
            CheckOnStartup = Updates.CheckOnStartup,
            IncludePrereleases = Updates.IncludePrereleases,
            Repository = Updates.Repository
        }
    };

    public void Normalize()
    {
        WorkspaceCount = Math.Clamp(WorkspaceCount, 2, 9);
        AnimationDurationMs = Math.Clamp(AnimationDurationMs, 60, 600);
        PanelOpacity = Math.Clamp(PanelOpacity, 30, 100);
        WindowOpacity = Math.Clamp(WindowOpacity, 0, 100);
        CustomTheme ??= new CustomThemeConfig();
        DisabledMonitors ??= [];
        Keybinds ??= new KeybindConfig();
        Rules ??= new WindowRulesConfig();
        Scratchpad ??= new ScratchpadConfig();
        Scratchpad.WindowOpacity = Math.Clamp(Scratchpad.WindowOpacity, 40, 100);
        Scratchpad.ActiveMonitorDimOpacity = Math.Clamp(Scratchpad.ActiveMonitorDimOpacity, 0, 90);
        Scratchpad.OtherMonitorsDimOpacity = Math.Clamp(Scratchpad.OtherMonitorsDimOpacity, 10, 95);
        Scratchpad.ToastDurationMs = Math.Clamp(Scratchpad.ToastDurationMs, 600, 5000);
        Scratchpad.ToastOpacity = Math.Clamp(Scratchpad.ToastOpacity, 40, 100);
        Scratchpad.DisabledMonitors ??= [];
        Scratchpad.SuppressedProcesses = (Scratchpad.SuppressedProcesses ?? [])
            .Select(s => s?.Trim() ?? string.Empty)
            .Select(s => s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s[..^4].Trim() : s)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        EdgePeek ??= new EdgePeekConfig();
        EdgePeek.HoverDelayMs = Math.Clamp(EdgePeek.HoverDelayMs, 150, 1500);
        EdgePeek.PeekWidthPercent = Math.Clamp(EdgePeek.PeekWidthPercent, 25, 60);
        EdgePeek.EdgeTriggerPx = Math.Clamp(EdgePeek.EdgeTriggerPx, 1, 12);
        Updates ??= new UpdateConfig();
        if (string.IsNullOrWhiteSpace(Updates.Repository)) Updates.Repository = "ZeyoYT/Win-Workspaces";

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
        if (string.IsNullOrWhiteSpace(Keybinds.ToggleScratchpad)) Keybinds.ToggleScratchpad = "Alt+S";
        if (string.IsNullOrWhiteSpace(Keybinds.MoveToScratchpad)) Keybinds.MoveToScratchpad = "Alt+Shift+S";

        Rules.IgnoredProcesses ??= [];
        Rules.PinnedProcesses ??= [];
        Rules.WorkspaceApps ??= [];

        var seenApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var normalizedApps = new List<AppWorkspaceRule>();
        foreach (var rule in Rules.WorkspaceApps)
        {
            if (rule is null || string.IsNullOrWhiteSpace(rule.ProcessName))
                continue;

            string proc = rule.ProcessName.Trim();
            if (proc.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                proc = proc[..^4];

            if (string.IsNullOrWhiteSpace(proc) || !seenApps.Add(proc))
                continue;

            normalizedApps.Add(new AppWorkspaceRule
            {
                ProcessName = proc,
                Workspace = Math.Clamp(rule.Workspace, 1, WorkspaceCount),
                MonitorDeviceName = rule.MonitorDeviceName?.Trim() ?? string.Empty,
                SwitchToWorkspace = rule.SwitchToWorkspace
            });
        }
        Rules.WorkspaceApps = normalizedApps;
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
    public string ToggleScratchpad { get; set; } = "Alt+S";
    public string MoveToScratchpad { get; set; } = "Alt+Shift+S";
}

public sealed class CustomThemeConfig
{
    public string Base { get; set; } = "#10141C";   // window surface
    public string Canvas { get; set; } = "#0B0F16"; // overview / diagram canvas
    public string Text { get; set; } = "#F2F5FB";   // primary text
    public string Accent { get; set; } = "#4F8CFF"; // accent
}

public sealed class AppWorkspaceRule
{
    public string ProcessName { get; set; } = string.Empty;
    public int Workspace { get; set; } = 1;
    public string MonitorDeviceName { get; set; } = string.Empty; // Empty = any/current monitor
    public bool SwitchToWorkspace { get; set; } = true; // True = switch to workspace when app opens; False = send silently
}

public sealed class WindowRulesConfig
{
    public bool SwitchToWorkspaceOnOpen { get; set; } = true;
    public List<string> IgnoredProcesses { get; set; } = [];
    public List<string> PinnedProcesses { get; set; } = [];
    public List<AppWorkspaceRule> WorkspaceApps { get; set; } = [];
}

public sealed class UpdateConfig
{
    public bool CheckOnStartup { get; set; } = true;
    public bool IncludePrereleases { get; set; } = false;
    public string Repository { get; set; } = "ZeyoYT/Win-Workspaces";
}

public sealed class ScratchpadConfig
{
    public bool Enabled { get; set; } = true;
    public ScratchpadMode Mode { get; set; } = ScratchpadMode.Independent;
    public int WindowOpacity { get; set; } = 95;
    public bool DimActiveMonitor { get; set; } = true;
    public int ActiveMonitorDimOpacity { get; set; } = 35;
    public bool DimOtherMonitors { get; set; } = false;
    public int OtherMonitorsDimOpacity { get; set; } = 55;
    public bool BlockBackgroundInteraction { get; set; } = false;
    public bool HideOnFullscreenApps { get; set; } = true;
    public List<string> SuppressedProcesses { get; set; } = [];
    public bool ShowToast { get; set; } = true;
    public ToastPosition ToastPosition { get; set; } = ToastPosition.TopCenter;
    public ToastSize ToastSize { get; set; } = ToastSize.Medium;
    public int ToastDurationMs { get; set; } = 1800;
    public int ToastOpacity { get; set; } = 88;
    public List<string> DisabledMonitors { get; set; } = [];
}

public sealed class EdgePeekConfig
{
    public bool Enabled { get; set; } = true;
    public EdgePeekPreviewMode PreviewMode { get; set; } = EdgePeekPreviewMode.StatePreview;
    public int HoverDelayMs { get; set; } = 350;
    public int PeekWidthPercent { get; set; } = 40;
    public int EdgeTriggerPx { get; set; } = 4;
    public bool HideOnFullscreenApps { get; set; } = true;
    public bool IgnoreSharedMonitorEdges { get; set; } = false;
}
