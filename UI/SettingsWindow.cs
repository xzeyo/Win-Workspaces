using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using WpfPath = System.Windows.Shapes.Path;
using WpfShape = System.Windows.Shapes.Shape;
using WinForms = System.Windows.Forms;
using System.Windows.Shell;
using System.Windows.Threading;
using Workspaces.Core;

namespace Workspaces.UI;

public sealed class SettingsWindow : Window
{
    private sealed record NavTabInfo(string Key, string IconPath, string Title, string Subtitle);

    private static readonly NavTabInfo[] Tabs =
    [
        new("General", VectorIcons.Sliders, "General", "Workspace behavior, monitor targeting, startup, and session restore"),
        new("Appearance", VectorIcons.Palette, "Appearance", "Curated color themes, overlay translucency, and the native Windows 11 backdrop"),
        new("Animations", VectorIcons.Sparkles, "Animations", "Visual workspace switch transitions and timing"),
        new("OsdBar", VectorIcons.Dock, "OSD & Bar", "Interactive switch indicator positioning and floating monitor bar"),
        new("Scratchpad", VectorIcons.Scratchpad, "Scratchpad", "Floating mini virtual desktop for quick-access apps over any workspace"),
        new("EdgePeek", VectorIcons.EdgePeek, "Edge Peek", "Hover monitor side edges to preview and click-switch adjacent workspaces"),
        new("Monitors", VectorIcons.Monitors, "Monitors", "Visual display topology and per-monitor workspace controls"),
        new("Keybinds", VectorIcons.Keyboard, "Keybinds", "Global keyboard shortcuts for switching, moving, and swapping"),
        new("Rules", VectorIcons.Pin, "App Rules", "Always-pinned and ignored applications"),
        new("Updates", VectorIcons.Download, "Updates", "Check GitHub Releases and install updates seamlessly")
    ];

    private static readonly string[] ModifierPresets =
    [
        "Alt",
        "Ctrl+Alt",
        "Alt+Shift",
        "Ctrl+Shift",
        "Ctrl+Alt+Shift",
        "Win+Alt",
        "Ctrl+Win"
    ];

    private sealed record AnimCardMeta(SwitchAnimationStyle Style, string Title, string Desc, string IconPath);

    private static readonly AnimCardMeta[] AnimCards =
    [
        new(SwitchAnimationStyle.Slide, "Push Horizontal", "Seamless side-by-side GPU push", VectorIcons.SlideH),
        new(SwitchAnimationStyle.SlideVertical, "Push Vertical", "Smooth up / down GPU push", VectorIcons.SlideV),
        new(SwitchAnimationStyle.SlideAuto, "Smart Auto", "Horizontal on wide, vertical on portrait", VectorIcons.Monitors),
        new(SwitchAnimationStyle.Parallax, "Parallax Glide", "Incoming glides smoothly over dimmed old", VectorIcons.Parallax),
        new(SwitchAnimationStyle.Deck, "Card Deck", "Old workspace recedes while new sweeps in", VectorIcons.Deck),
        new(SwitchAnimationStyle.Spring, "Spring Push", "Lively directional push with subtle settle", VectorIcons.Spring),
        new(SwitchAnimationStyle.Wipe, "Edge Wipe", "Crisp directional reveal wipe", VectorIcons.Wipe),
        new(SwitchAnimationStyle.SlideZoom, "Slide + Zoom", "Push transition with subtle depth dip", VectorIcons.Sparkles),
        new(SwitchAnimationStyle.Zoom, "Cross Zoom", "Smooth depth zoom crossfade", VectorIcons.ZoomOut),
        new(SwitchAnimationStyle.Fade, "Crossfade", "Clean GPU opacity dissolve", VectorIcons.Fade),
        new(SwitchAnimationStyle.None, "Instant", "Zero delay, no capture", VectorIcons.Instant)
    ];

    private readonly ConfigManager _configManager;
    private readonly MonitorManager _monitors;
    private readonly Func<AppConfig, List<string>> _onSaveAndApply;
    public event Action? WindowFocusChanged;
    public IntPtr NativeHandle => new WindowInteropHelper(this).Handle;
    private readonly Action? _onPrepareExitForUpdate;
    private readonly Action<ScratchpadConfig, ThemePalette, WindowBackdrop>? _onPreviewScratchpadToast;
    private readonly Action<EdgePeekConfig, ThemePalette, WindowBackdrop, int>? _onPreviewEdgePeek;
    private readonly CancellationTokenSource _updateCts = new();
    private UpdateInfo? _latestUpdateInfo;
    private bool _isUpdateBusy;

    // Live editable state
    private WorkspaceMode _selectedMode;
    private MonitorTargetMode _selectedTarget;
    private int _selectedWorkspaceCount;
    private AppTheme _selectedTheme;
    private WindowBackdrop _selectedBackdrop;
    private SwitchAnimationStyle _selectedAnimStyle;
    private OsdPosition _selectedOsdPos;
    private OsdOrientation _selectedOsdOrient;
    private BarPosition _selectedBarPos;
    private ScratchpadMode _selectedScratchpadMode;
    private ToastPosition _selectedToastPos;
    private ToastSize _selectedToastSize;
    private EdgePeekPreviewMode _selectedEdgePeekMode;

    private ThemePalette _theme;
    private bool _backdropActive;
    private string _activeTabKey = "General";

    // Shell references for in-place re-theming
    private readonly Grid _rootShell;
    private readonly Border _titleBar;
    private readonly Border _modeBadge;
    private readonly TextBlock _modeBadgeText;
    private readonly TextBlock _titleBarLabel;
    private StackPanel? _captionPanel; // assigned in BuildShell; runtime-swapped by ApplyWindowBackdrop
    private WpfPath? _maximizeIcon;
    private readonly Border _sidebarBorder;
    private readonly Border _contentHostBorder;
    private readonly Border _footerBar;
    private readonly TextBlock _pageTitle;
    private readonly TextBlock _pageSubtitle;
    private readonly ContentPresenter _pagePresenter;
    private readonly TextBlock _statusText;
    private readonly Button _saveButton;
    private readonly List<Button> _secondaryButtons = [];
    private readonly List<WpfPath> _captionIcons = [];

    private readonly Dictionary<string, (Border Container, Border Indicator, WpfPath Icon, TextBlock Label)> _navButtons = [];
    private readonly Dictionary<string, UIElement> _pages = [];

    // Setting card elements for in-place theming
    private readonly List<Border> _settingCards = [];
    private readonly List<TextBlock> _primaryLabels = [];
    private readonly List<TextBlock> _secondaryLabels = [];
    private readonly List<TextBlock> _groupHeaders = [];
    private readonly List<ToggleButton> _toggleSwitches = [];
    private readonly List<Border> _segmentedShells = [];

    // Interactive selector groups
    private readonly Dictionary<WorkspaceMode, (Border Pill, TextBlock Label)> _modePills = [];
    private readonly Dictionary<MonitorTargetMode, (Border Pill, TextBlock Label)> _targetPills = [];
    private readonly Dictionary<int, (Border Pill, TextBlock Label)> _countPills = [];
    private readonly Dictionary<WindowBackdrop, (Border Pill, TextBlock Label)> _backdropPills = [];
    private readonly Dictionary<AppTheme, (Border Card, Border CheckBadge)> _themeSwatches = [];
    private readonly Dictionary<SwitchAnimationStyle, (Border Card, WpfPath Icon, TextBlock Title, TextBlock Desc)> _animCardMap = [];
    private readonly Dictionary<OsdPosition, (Border Pill, TextBlock Label)> _osdPosButtons = [];
    private readonly Dictionary<OsdOrientation, (Border Pill, TextBlock Label)> _osdOrientPills = [];
    private readonly Dictionary<BarPosition, (Border Pill, TextBlock Label)> _barPosPills = [];
    private readonly Dictionary<ScratchpadMode, (Border Pill, TextBlock Label)> _scratchpadModePills = [];
    private readonly Dictionary<ToastPosition, (Border Pill, TextBlock Label)> _toastPosButtons = [];
    private readonly Dictionary<ToastSize, (Border Pill, TextBlock Label)> _toastSizePills = [];
    private readonly Dictionary<EdgePeekPreviewMode, (Border Pill, TextBlock Label)> _edgePeekModePills = [];
    private readonly Dictionary<string, (Border Box, TextBlock Title, TextBlock Sub)> _monitorDiagramBoxes = [];
    private readonly List<Border> _durationPresetPills = [];
    private readonly List<Border> _runningAppChips = [];

    private Border? _osdMonitorFrame;
    private Border? _toastMonitorFrame;
    private Border? _monitorsTopologyCanvasBorder;
    private UniformGrid? _themeSwatchGrid;
    private UniformGrid? _animCardsGrid;

    // Controls
    private readonly ToggleButton _wrapAroundToggle;
    private readonly ToggleButton _startupToggle;
    private readonly ToggleButton _saveSessionToggle;

    private readonly Slider _animDurationSlider;
    private readonly TextBlock _animDurationBadgeText;
    private readonly Border _animDurationBadge;

    private readonly Slider _panelOpacitySlider;
    private readonly TextBlock _panelOpacityBadgeText;
    private readonly Border _panelOpacityBadge;
    private readonly Slider _windowOpacitySlider;
    private readonly TextBlock _windowOpacityBadgeText;
    private readonly Border _windowOpacityBadge;
    private int _windowOpacity;
    private readonly List<Border> _surfacePresetPills = [];

    private readonly ToggleButton _showOsdToggle;
    private readonly ToggleButton _showBarToggle;
    private readonly ToggleButton _autoHideBarToggle;
    private readonly ToggleButton _barHoverPreviewToggle;

    private readonly Dictionary<string, ToggleButton> _monitorToggles = [];
    private readonly Dictionary<string, ToggleButton> _monitorScratchpadToggles = [];
    private readonly HashSet<string> _disconnectedDisabledMonitors = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _disconnectedDisabledScratchpadMonitors = new(StringComparer.OrdinalIgnoreCase);

    // Scratchpad tab controls
    private readonly ToggleButton _scratchpadEnabledToggle;
    private readonly ToggleButton _scratchpadBlockBgToggle;
    private readonly ToggleButton _scratchpadHideFullscreenToggle;
    private readonly ToggleButton _scratchpadShowToastToggle;
    private readonly Slider _scratchpadToastDurationSlider;
    private readonly TextBlock _scratchpadToastDurationBadgeText;
    private readonly Border _scratchpadToastDurationBadge;
    private readonly Slider _scratchpadToastOpacitySlider;
    private readonly TextBlock _scratchpadToastOpacityBadgeText;
    private readonly Border _scratchpadToastOpacityBadge;
    private readonly Button _previewToastBtn;

    // Edge Peek tab controls
    private readonly ToggleButton _edgePeekEnabledToggle;
    private readonly Slider _edgePeekDelaySlider;
    private readonly TextBlock _edgePeekDelayBadgeText;
    private readonly Border _edgePeekDelayBadge;
    private readonly Slider _edgePeekWidthSlider;
    private readonly TextBlock _edgePeekWidthBadgeText;
    private readonly Border _edgePeekWidthBadge;
    private readonly Slider _edgePeekTriggerSlider;
    private readonly TextBlock _edgePeekTriggerBadgeText;
    private readonly Border _edgePeekTriggerBadge;
    private readonly ToggleButton _edgePeekHideFullscreenToggle;
    private readonly ToggleButton _edgePeekIgnoreSharedToggle;
    private readonly Button _previewEdgePeekBtn;
    private readonly List<string> _scratchpadSuppressedProcs;
    private readonly TextBox _scratchpadSuppressProcBox;
    private readonly Button _addScratchpadSuppressBtn;
    private readonly StackPanel _scratchpadSuppressedListPanel;
    private readonly List<Border> _scratchpadSuppressedRows = [];
    private readonly List<TextBlock> _scratchpadSuppressedTexts = [];
    private readonly List<Button> _scratchpadSuppressedRemoveBtns = [];
    private readonly List<Border> _scratchpadQuickAddChips = [];
    private readonly Slider _scratchpadWindowOpacitySlider;
    private readonly TextBlock _scratchpadWindowOpacityBadgeText;
    private readonly Border _scratchpadWindowOpacityBadge;
    private readonly ToggleButton _scratchpadDimActiveToggle;
    private readonly Slider _scratchpadActiveDimSlider;
    private readonly TextBlock _scratchpadActiveDimBadgeText;
    private readonly Border _scratchpadActiveDimBadge;
    private readonly ToggleButton _scratchpadDimOthersToggle;
    private readonly Slider _scratchpadOthersDimSlider;
    private readonly TextBlock _scratchpadOthersDimBadgeText;
    private readonly Border _scratchpadOthersDimBadge;
    private readonly TextBox _toggleScratchpadBox;
    private readonly TextBox _moveScratchpadBox;

    private readonly ComboBox _switchModCombo;
    private readonly ComboBox _moveModCombo;
    private readonly ComboBox _swapModCombo;
    private readonly TextBox _nextWsBox;
    private readonly TextBox _prevWsBox;
    private readonly TextBox _swapNextWsBox;
    private readonly TextBox _swapPrevWsBox;
    private readonly TextBox _nextMonBox;
    private readonly TextBox _prevMonBox;
    private readonly TextBox _togglePinBox;
    private readonly TextBox _overviewBox;
    private readonly TextBox _toggleModeBox;
    private readonly TextBox _restoreAllBox;

    private readonly TextBox _pinnedProcsBox;
    private readonly TextBox _ignoredProcsBox;

    // App-to-Workspace pinning controls
    private readonly List<AppWorkspaceRule> _workspaceAppRules;
    private readonly TextBox _ruleProcBox;
    private readonly ComboBox _ruleWorkspaceCombo;
    private readonly ComboBox _ruleMonitorCombo;
    private readonly ToggleButton _ruleSwitchToggle;
    private readonly Button _addWorkspaceRuleBtn;
    private readonly Button _cancelEditRuleBtn;
    private readonly StackPanel _workspaceRulesListPanel;
    private readonly List<(Border Row, string ProcessName)> _workspaceRuleRows = [];
    private readonly List<TextBlock> _workspaceRulePrimaryTexts = [];
    private readonly List<TextBlock> _workspaceRuleSecondaryTexts = [];
    private readonly List<Border> _workspaceRuleBadges = [];
    private readonly List<TextBlock> _workspaceRuleBadgeTexts = [];
    private readonly List<(Border Pill, TextBlock Label, bool IsAutoSwitch)> _workspaceRuleModePills = [];
    private readonly List<Button> _workspaceRuleActionButtons = [];
    private TextBlock? _ruleSwitchLabel;
    private bool _defaultRuleSwitchToWorkspace;
    private readonly List<(string Label, string DeviceName)> _monitorRuleChoices = [];
    private readonly DispatcherTimer _rulesAutoSaveTimer;
    private string? _editingRuleOriginalProcess;
    private bool _suppressRulesAutoSave;

    // Updates tab controls
    private readonly ToggleButton _checkUpdatesStartupToggle;
    private readonly ToggleButton _includePrereleasesToggle;
    private readonly TextBox _updateRepoBox;
    private readonly TextBlock _updateHeadlineText;
    private readonly TextBlock _updateDetailText;
    private readonly Border _installKindBadge;
    private readonly TextBlock _installKindBadgeText;
    private readonly Button _checkUpdateBtn;
    private readonly Button _installUpdateBtn;
    private readonly Button _openReleaseBtn;
    private readonly StackPanel _downloadProgressPanel;
    private readonly Border _downloadProgressTrack;
    private readonly Border _downloadProgressFill;
    private readonly TextBlock _downloadProgressText;
    private readonly Border _releaseNotesCard;
    private readonly TextBlock _releaseNotesTitle;
    private readonly TextBlock _releaseNotesText;

    // Custom theme editor
    private StackPanel _customEditor = null!;
    private Color _customBase;
    private Color _customCanvas;
    private Color _customText;
    private Color _customAccent;
    private readonly Dictionary<string, (Border Chip, TextBlock HexLabel)> _customChips = [];

    public SettingsWindow(
        ConfigManager configManager,
        MonitorManager monitors,
        Func<AppConfig, List<string>> onSaveAndApply,
        Action? onPrepareExitForUpdate = null,
        string initialTab = "General",
        UpdateInfo? preloadedUpdate = null,
        Action<ScratchpadConfig, ThemePalette, WindowBackdrop>? onPreviewScratchpadToast = null,
        Action<EdgePeekConfig, ThemePalette, WindowBackdrop, int>? onPreviewEdgePeek = null)
    {
        _configManager = configManager;
        _monitors = monitors;
        _onSaveAndApply = onSaveAndApply;
        _onPrepareExitForUpdate = onPrepareExitForUpdate;
        _onPreviewScratchpadToast = onPreviewScratchpadToast;
        _onPreviewEdgePeek = onPreviewEdgePeek;

        _monitors.Refresh();
        var cfg = configManager.Current;

        _selectedMode = cfg.Mode;
        _selectedTarget = cfg.TargetMode;
        _selectedWorkspaceCount = cfg.WorkspaceCount;
        _selectedTheme = cfg.Theme;
        _selectedBackdrop = cfg.Backdrop;
        _selectedAnimStyle = cfg.AnimationStyle;
        _selectedOsdPos = cfg.OsdPosition;
        _selectedOsdOrient = cfg.OsdOrientation;
        _selectedBarPos = cfg.PersistentBarPosition;
        _selectedScratchpadMode = cfg.Scratchpad.Mode;
        _selectedToastPos = cfg.Scratchpad.ToastPosition;
        _selectedToastSize = cfg.Scratchpad.ToastSize;
        _selectedEdgePeekMode = cfg.EdgePeek.PreviewMode;
        _customBase = ParseHexColor(cfg.CustomTheme.Base, Color.FromRgb(16, 20, 28));
        _customCanvas = ParseHexColor(cfg.CustomTheme.Canvas, Color.FromRgb(11, 15, 22));
        _customText = ParseHexColor(cfg.CustomTheme.Text, Color.FromRgb(242, 245, 251));
        _customAccent = ParseHexColor(cfg.CustomTheme.Accent, Color.FromRgb(79, 140, 255));
        _theme = ThemeManager.GetPalette(_selectedTheme);

        Title = "Workspaces — Settings";
        Width = 920;
        Height = 650;
        MinWidth = 600;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI Variable, Segoe UI");

        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 40,
            GlassFrameThickness = new Thickness(-1),
            ResizeBorderThickness = new Thickness(6),
            UseAeroCaptionButtons = false
        });

        TrySetWindowIcon();

        // Controls
        _wrapAroundToggle = CreateToggleSwitch(cfg.WrapAround);
        _startupToggle = CreateToggleSwitch(StartupManager.IsEnabled());
        _saveSessionToggle = CreateToggleSwitch(cfg.SaveAndRestoreSession);

        _animDurationSlider = new Slider
        {
            Minimum = 60,
            Maximum = 600,
            Value = cfg.AnimationDurationMs,
            TickFrequency = 20,
            IsSnapToTickEnabled = true,
            Width = 195
        };
        _animDurationBadgeText = new TextBlock
        {
            Text = $"{cfg.AnimationDurationMs} ms",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _animDurationBadge = new Border
        {
            MinWidth = 58,
            Padding = new Thickness(8, 4, 8, 4),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _animDurationBadgeText
        };
        _animDurationSlider.ValueChanged += (_, e) =>
            _animDurationBadgeText.Text = $"{(int)Math.Round(e.NewValue)} ms";

        _panelOpacitySlider = new Slider
        {
            Minimum = 30,
            Maximum = 100,
            Value = cfg.PanelOpacity,
            TickFrequency = 5,
            IsSnapToTickEnabled = true,
            Width = 195
        };
        _panelOpacityBadgeText = new TextBlock
        {
            Text = $"{cfg.PanelOpacity} %",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _panelOpacityBadge = new Border
        {
            MinWidth = 58,
            Padding = new Thickness(8, 4, 8, 4),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _panelOpacityBadgeText
        };
        _panelOpacitySlider.ValueChanged += (_, e) =>
        {
            int pct = (int)Math.Round(e.NewValue);
            _panelOpacityBadgeText.Text = $"{pct} %";
            Surfaces.PanelAlpha = (int)Math.Round(pct * 2.55);
            Surfaces.NotifyChanged();
        };

        _windowOpacity = cfg.WindowOpacity;
        _windowOpacitySlider = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            Value = cfg.WindowOpacity,
            TickFrequency = 5,
            IsSnapToTickEnabled = true,
            Width = 195
        };
        _windowOpacityBadgeText = new TextBlock
        {
            Text = $"{cfg.WindowOpacity} %",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _windowOpacityBadge = new Border
        {
            MinWidth = 58,
            Padding = new Thickness(8, 4, 8, 4),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _windowOpacityBadgeText
        };
        _windowOpacitySlider.ValueChanged += (_, e) =>
        {
            int pct = (int)Math.Round(e.NewValue);
            _windowOpacityBadgeText.Text = $"{pct} %";
            _windowOpacity = pct;
            ApplyWindowBackdrop();
            ApplyThemeInPlace();
        };

        _showOsdToggle = CreateToggleSwitch(cfg.ShowOsd);
        _showBarToggle = CreateToggleSwitch(cfg.ShowPersistentBar);
        _autoHideBarToggle = CreateToggleSwitch(cfg.AutoHidePersistentBar);
        _barHoverPreviewToggle = CreateToggleSwitch(cfg.ShowBarHoverPreview);

        var connectedDevices = _monitors.Monitors
            .Select(m => m.DeviceName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var disabledSet = new HashSet<string>(cfg.DisabledMonitors, StringComparer.OrdinalIgnoreCase);
        var disabledSpSet = new HashSet<string>(cfg.Scratchpad.DisabledMonitors, StringComparer.OrdinalIgnoreCase);

        foreach (var dev in disabledSet)
        {
            if (!string.IsNullOrWhiteSpace(dev) && !connectedDevices.Contains(dev))
                _disconnectedDisabledMonitors.Add(dev);
        }
        foreach (var dev in disabledSpSet)
        {
            if (!string.IsNullOrWhiteSpace(dev) && !connectedDevices.Contains(dev))
                _disconnectedDisabledScratchpadMonitors.Add(dev);
        }

        foreach (var m in _monitors.Monitors)
        {
            string dev = m.DeviceName;
            var tgl = CreateToggleSwitch(!disabledSet.Contains(dev));
            tgl.Checked += (_, _) => UpdateMonitorDiagramVisuals();
            tgl.Unchecked += (_, _) => UpdateMonitorDiagramVisuals();
            _monitorToggles[dev] = tgl;

            var spTgl = CreateToggleSwitch(!disabledSpSet.Contains(dev));
            _monitorScratchpadToggles[dev] = spTgl;
        }

        // Scratchpad controls
        _scratchpadEnabledToggle = CreateToggleSwitch(cfg.Scratchpad.Enabled);
        _scratchpadBlockBgToggle = CreateToggleSwitch(cfg.Scratchpad.BlockBackgroundInteraction);
        _scratchpadHideFullscreenToggle = CreateToggleSwitch(cfg.Scratchpad.HideOnFullscreenApps);
        _scratchpadHideFullscreenToggle.Checked += (_, _) =>
        {
            if (!_suppressRulesAutoSave && IsLoaded)
                AutoSaveScratchpadSuppression("Hide Scratchpad on fullscreen apps enabled (auto-saved).");
        };
        _scratchpadHideFullscreenToggle.Unchecked += (_, _) =>
        {
            if (!_suppressRulesAutoSave && IsLoaded)
                AutoSaveScratchpadSuppression("Hide Scratchpad on fullscreen apps disabled (auto-saved).");
        };
        _scratchpadShowToastToggle = CreateToggleSwitch(cfg.Scratchpad.ShowToast);
        _scratchpadToastDurationSlider = new Slider
        {
            Minimum = 600,
            Maximum = 5000,
            Value = cfg.Scratchpad.ToastDurationMs,
            TickFrequency = 100,
            IsSnapToTickEnabled = true,
            Width = 195
        };
        _scratchpadToastDurationBadgeText = new TextBlock
        {
            Text = $"{cfg.Scratchpad.ToastDurationMs} ms",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _scratchpadToastDurationBadge = new Border
        {
            MinWidth = 64,
            Padding = new Thickness(8, 4, 8, 4),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _scratchpadToastDurationBadgeText
        };
        _scratchpadToastDurationSlider.ValueChanged += (_, e) =>
            _scratchpadToastDurationBadgeText.Text = $"{(int)Math.Round(e.NewValue)} ms";
        _scratchpadToastOpacitySlider = new Slider
        {
            Minimum = 40,
            Maximum = 100,
            Value = cfg.Scratchpad.ToastOpacity,
            TickFrequency = 5,
            IsSnapToTickEnabled = true,
            Width = 195
        };
        _scratchpadToastOpacityBadgeText = new TextBlock
        {
            Text = $"{cfg.Scratchpad.ToastOpacity} %",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _scratchpadToastOpacityBadge = new Border
        {
            MinWidth = 58,
            Padding = new Thickness(8, 4, 8, 4),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _scratchpadToastOpacityBadgeText
        };
        _scratchpadToastOpacitySlider.ValueChanged += (_, e) =>
            _scratchpadToastOpacityBadgeText.Text = $"{(int)Math.Round(e.NewValue)} %";
        _previewToastBtn = CreateRoundedButton("Preview Toast", VectorIcons.Scratchpad);
        _previewToastBtn.Padding = new Thickness(12, 6, 12, 6);
        _previewToastBtn.Click += (_, _) => _onPreviewScratchpadToast?.Invoke(BuildCurrentScratchpadDraftConfig(), _theme, _selectedBackdrop);
        _secondaryButtons.Add(_previewToastBtn);

        // Edge Peek controls
        _edgePeekEnabledToggle = CreateToggleSwitch(cfg.EdgePeek.Enabled);
        _edgePeekHideFullscreenToggle = CreateToggleSwitch(cfg.EdgePeek.HideOnFullscreenApps);
        _edgePeekIgnoreSharedToggle = CreateToggleSwitch(cfg.EdgePeek.IgnoreSharedMonitorEdges);

        _edgePeekDelaySlider = new Slider
        {
            Minimum = 150,
            Maximum = 1500,
            Value = cfg.EdgePeek.HoverDelayMs,
            TickFrequency = 50,
            IsSnapToTickEnabled = true,
            Width = 195
        };
        _edgePeekDelayBadgeText = new TextBlock
        {
            Text = $"{cfg.EdgePeek.HoverDelayMs} ms",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _edgePeekDelayBadge = new Border
        {
            MinWidth = 64,
            Padding = new Thickness(8, 4, 8, 4),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _edgePeekDelayBadgeText
        };
        _edgePeekDelaySlider.ValueChanged += (_, e) =>
            _edgePeekDelayBadgeText.Text = $"{(int)Math.Round(e.NewValue)} ms";

        _edgePeekWidthSlider = new Slider
        {
            Minimum = 25,
            Maximum = 60,
            Value = cfg.EdgePeek.PeekWidthPercent,
            TickFrequency = 5,
            IsSnapToTickEnabled = true,
            Width = 195
        };
        _edgePeekWidthBadgeText = new TextBlock
        {
            Text = $"{cfg.EdgePeek.PeekWidthPercent} %",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _edgePeekWidthBadge = new Border
        {
            MinWidth = 58,
            Padding = new Thickness(8, 4, 8, 4),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _edgePeekWidthBadgeText
        };
        _edgePeekWidthSlider.ValueChanged += (_, e) =>
            _edgePeekWidthBadgeText.Text = $"{(int)Math.Round(e.NewValue)} %";

        _edgePeekTriggerSlider = new Slider
        {
            Minimum = 1,
            Maximum = 12,
            Value = cfg.EdgePeek.EdgeTriggerPx,
            TickFrequency = 1,
            IsSnapToTickEnabled = true,
            Width = 195
        };
        _edgePeekTriggerBadgeText = new TextBlock
        {
            Text = $"{cfg.EdgePeek.EdgeTriggerPx} px",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _edgePeekTriggerBadge = new Border
        {
            MinWidth = 58,
            Padding = new Thickness(8, 4, 8, 4),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _edgePeekTriggerBadgeText
        };
        _edgePeekTriggerSlider.ValueChanged += (_, e) =>
            _edgePeekTriggerBadgeText.Text = $"{(int)Math.Round(e.NewValue)} px";

        _previewEdgePeekBtn = CreateRoundedButton("Preview Edge Peek", VectorIcons.EdgePeek);
        _previewEdgePeekBtn.Padding = new Thickness(12, 6, 12, 6);
        _previewEdgePeekBtn.Click += (_, _) => _onPreviewEdgePeek?.Invoke(
            BuildCurrentEdgePeekDraftConfig(),
            _theme,
            _selectedBackdrop,
            (int)Math.Round(_windowOpacitySlider.Value));
        _secondaryButtons.Add(_previewEdgePeekBtn);
        _scratchpadSuppressedProcs = cfg.Scratchpad.SuppressedProcesses
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        _scratchpadSuppressProcBox = CreateTextBox(string.Empty, "Process name without .exe, e.g. cs2, vlc, obs64");
        _scratchpadSuppressProcBox.Width = 210;
        _scratchpadSuppressProcBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                AddScratchpadSuppressedProcess(_scratchpadSuppressProcBox.Text);
            }
        };
        _addScratchpadSuppressBtn = CreateRoundedButton("Add Program", VectorIcons.Check);
        _addScratchpadSuppressBtn.Padding = new Thickness(12, 6, 12, 6);
        _addScratchpadSuppressBtn.Click += (_, _) => AddScratchpadSuppressedProcess(_scratchpadSuppressProcBox.Text);
        _scratchpadSuppressedListPanel = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };

        _scratchpadWindowOpacitySlider = new Slider
        {
            Minimum = 40,
            Maximum = 100,
            Value = cfg.Scratchpad.WindowOpacity,
            TickFrequency = 5,
            IsSnapToTickEnabled = true,
            Width = 195
        };
        _scratchpadWindowOpacityBadgeText = new TextBlock
        {
            Text = $"{cfg.Scratchpad.WindowOpacity} %",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _scratchpadWindowOpacityBadge = new Border
        {
            MinWidth = 58,
            Padding = new Thickness(8, 4, 8, 4),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _scratchpadWindowOpacityBadgeText
        };
        _scratchpadWindowOpacitySlider.ValueChanged += (_, e) =>
            _scratchpadWindowOpacityBadgeText.Text = $"{(int)Math.Round(e.NewValue)} %";

        _scratchpadDimActiveToggle = CreateToggleSwitch(cfg.Scratchpad.DimActiveMonitor);
        _scratchpadActiveDimSlider = new Slider
        {
            Minimum = 0,
            Maximum = 90,
            Value = cfg.Scratchpad.ActiveMonitorDimOpacity,
            TickFrequency = 5,
            IsSnapToTickEnabled = true,
            Width = 195
        };
        _scratchpadActiveDimBadgeText = new TextBlock
        {
            Text = $"{cfg.Scratchpad.ActiveMonitorDimOpacity} %",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _scratchpadActiveDimBadge = new Border
        {
            MinWidth = 58,
            Padding = new Thickness(8, 4, 8, 4),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _scratchpadActiveDimBadgeText
        };
        _scratchpadActiveDimSlider.ValueChanged += (_, e) =>
            _scratchpadActiveDimBadgeText.Text = $"{(int)Math.Round(e.NewValue)} %";

        _scratchpadDimOthersToggle = CreateToggleSwitch(cfg.Scratchpad.DimOtherMonitors);
        _scratchpadOthersDimSlider = new Slider
        {
            Minimum = 10,
            Maximum = 95,
            Value = cfg.Scratchpad.OtherMonitorsDimOpacity,
            TickFrequency = 5,
            IsSnapToTickEnabled = true,
            Width = 195
        };
        _scratchpadOthersDimBadgeText = new TextBlock
        {
            Text = $"{cfg.Scratchpad.OtherMonitorsDimOpacity} %",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _scratchpadOthersDimBadge = new Border
        {
            MinWidth = 58,
            Padding = new Thickness(8, 4, 8, 4),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _scratchpadOthersDimBadgeText
        };
        _scratchpadOthersDimSlider.ValueChanged += (_, e) =>
            _scratchpadOthersDimBadgeText.Text = $"{(int)Math.Round(e.NewValue)} %";

        _toggleScratchpadBox = CreateHotkeyBox(cfg.Keybinds.ToggleScratchpad);
        _moveScratchpadBox = CreateHotkeyBox(cfg.Keybinds.MoveToScratchpad);

        _switchModCombo = CreateModifierCombo(cfg.Keybinds.SwitchModifier);
        _moveModCombo = CreateModifierCombo(cfg.Keybinds.MoveModifier);
        _swapModCombo = CreateModifierCombo(cfg.Keybinds.SwapModifier);

        _nextWsBox = CreateHotkeyBox(cfg.Keybinds.NextWorkspace);
        _prevWsBox = CreateHotkeyBox(cfg.Keybinds.PrevWorkspace);
        _swapNextWsBox = CreateHotkeyBox(cfg.Keybinds.SwapNextWorkspace);
        _swapPrevWsBox = CreateHotkeyBox(cfg.Keybinds.SwapPrevWorkspace);
        _nextMonBox = CreateHotkeyBox(cfg.Keybinds.MoveToNextMonitor);
        _prevMonBox = CreateHotkeyBox(cfg.Keybinds.MoveToPrevMonitor);
        _togglePinBox = CreateHotkeyBox(cfg.Keybinds.TogglePin);
        _overviewBox = CreateHotkeyBox(cfg.Keybinds.Overview);
        _toggleModeBox = CreateHotkeyBox(cfg.Keybinds.ToggleMode);
        _restoreAllBox = CreateHotkeyBox(cfg.Keybinds.RestoreAll);

        _pinnedProcsBox = CreateTextBox(string.Join(", ", cfg.Rules.PinnedProcesses), "Comma-separated process names, e.g. Spotify, Discord");
        _ignoredProcsBox = CreateTextBox(string.Join(", ", cfg.Rules.IgnoredProcesses), "Comma-separated process names, e.g. Taskmgr, ShareX");

        // App-to-Workspace rules (clamped dynamically to current workspace count)
        _workspaceAppRules = cfg.Rules.WorkspaceApps
            .Select(r => new AppWorkspaceRule
            {
                ProcessName = r.ProcessName,
                Workspace = Math.Clamp(r.Workspace, 1, _selectedWorkspaceCount),
                MonitorDeviceName = r.MonitorDeviceName ?? string.Empty,
                SwitchToWorkspace = r.SwitchToWorkspace
            })
            .ToList();

        _ruleProcBox = CreateTextBox(string.Empty, "Process name without .exe, e.g. Spotify, Discord, Code");
        _ruleProcBox.Width = 150;
        _ruleProcBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                AddOrUpdateWorkspaceRuleFromInputs();
            }
            else if (e.Key == Key.Escape && _editingRuleOriginalProcess is not null)
            {
                e.Handled = true;
                CancelEditWorkspaceRule();
            }
        };

        _ruleWorkspaceCombo = new ComboBox { Width = 112 };
        SyncWorkspaceRuleDropdown(_selectedWorkspaceCount, 1);

        _monitorRuleChoices.Add(("Any Monitor", string.Empty));
        for (int i = 0; i < _monitors.Monitors.Count; i++)
        {
            var m = _monitors.Monitors[i];
            string label = m.IsPrimary ? $"Monitor {i + 1} (Primary)" : $"Monitor {i + 1}";
            _monitorRuleChoices.Add((label, m.DeviceName));
        }
        _ruleMonitorCombo = new ComboBox { Width = 148 };
        foreach (var choice in _monitorRuleChoices)
            _ruleMonitorCombo.Items.Add(choice.Label);
        _ruleMonitorCombo.SelectedIndex = 0;

        _defaultRuleSwitchToWorkspace = cfg.Rules.SwitchToWorkspaceOnOpen;
        _ruleSwitchToggle = CreateToggleSwitch(_defaultRuleSwitchToWorkspace);
        _ruleSwitchToggle.Checked += (_, _) => OnRuleSwitchToggleChanged();
        _ruleSwitchToggle.Unchecked += (_, _) => OnRuleSwitchToggleChanged();

        _addWorkspaceRuleBtn = CreateRoundedButton("Pin App", VectorIcons.Pin);
        _addWorkspaceRuleBtn.Padding = new Thickness(12, 6, 12, 6);
        _addWorkspaceRuleBtn.Click += (_, _) => AddOrUpdateWorkspaceRuleFromInputs();

        _cancelEditRuleBtn = CreateRoundedButton("Cancel");
        _cancelEditRuleBtn.Padding = new Thickness(10, 6, 10, 6);
        _cancelEditRuleBtn.Visibility = Visibility.Collapsed;
        _cancelEditRuleBtn.Click += (_, _) => CancelEditWorkspaceRule();
        _secondaryButtons.Add(_cancelEditRuleBtn);

        _workspaceRulesListPanel = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };

        _rulesAutoSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        _rulesAutoSaveTimer.Tick += (_, _) =>
        {
            _rulesAutoSaveTimer.Stop();
            if (!_suppressRulesAutoSave)
                AutoSaveRules("App rules auto-saved.");
        };

        _pinnedProcsBox.TextChanged += (_, _) => ScheduleRulesTextAutoSave();
        _ignoredProcsBox.TextChanged += (_, _) => ScheduleRulesTextAutoSave();
        _pinnedProcsBox.LostKeyboardFocus += (_, _) => FlushRulesTextAutoSave();
        _ignoredProcsBox.LostKeyboardFocus += (_, _) => FlushRulesTextAutoSave();

        // Updates tab controls
        _checkUpdatesStartupToggle = CreateToggleSwitch(cfg.Updates.CheckOnStartup);
        _includePrereleasesToggle = CreateToggleSwitch(cfg.Updates.IncludePrereleases);
        _updateRepoBox = CreateTextBox(cfg.Updates.Repository, "GitHub repository in owner/repo format (e.g. ZeyoYT/Win-Workspaces)");

        var detectedKind = UpdateManager.DetectInstallKind();
        _installKindBadgeText = new TextBlock
        {
            Text = detectedKind == InstallKind.Installed ? "INSTALLED" : "PORTABLE",
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center
        };
        _installKindBadge = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2.5, 8, 2.5),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _installKindBadgeText
        };

        _updateHeadlineText = new TextBlock
        {
            Text = $"Workspaces v{UpdateManager.CurrentVersionString}",
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        _updateDetailText = new TextBlock
        {
            Text = detectedKind == InstallKind.Installed
                ? "Installed edition detected — updates download and run the silent Windows Setup installer."
                : "Portable edition detected — updates replace Workspaces.exe in-place and relaunch automatically.",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        };

        _checkUpdateBtn = CreateRoundedButton("Check for Updates", VectorIcons.Refresh);
        _checkUpdateBtn.Click += async (_, _) => await RunUpdateCheckAsync();
        _secondaryButtons.Add(_checkUpdateBtn);

        _installUpdateBtn = CreateRoundedButton("Download & Install", VectorIcons.Download);
        _installUpdateBtn.Margin = new Thickness(8, 0, 0, 0);
        _installUpdateBtn.Visibility = Visibility.Collapsed;
        _installUpdateBtn.Click += async (_, _) => await RunUpdateInstallAsync();

        _openReleaseBtn = CreateRoundedButton("View Release", VectorIcons.ExternalLink);
        _openReleaseBtn.Margin = new Thickness(8, 0, 0, 0);
        _openReleaseBtn.Visibility = Visibility.Collapsed;
        _openReleaseBtn.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(_latestUpdateInfo?.HtmlUrl))
                try { Process.Start(new ProcessStartInfo { FileName = _latestUpdateInfo.HtmlUrl, UseShellExecute = true }); } catch (Exception ex) { CrashLogger.Log("OpenRelease", ex); }
        };
        _secondaryButtons.Add(_openReleaseBtn);

        _downloadProgressFill = new Border
        {
            Height = 6,
            Width = 0,
            HorizontalAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(3)
        };
        _downloadProgressTrack = new Border
        {
            Height = 6,
            CornerRadius = new CornerRadius(3),
            ClipToBounds = true,
            Child = _downloadProgressFill
        };
        _downloadProgressText = new TextBlock
        {
            FontSize = 11.5,
            Margin = new Thickness(0, 6, 0, 0)
        };
        _downloadProgressPanel = new StackPanel
        {
            Margin = new Thickness(0, 12, 0, 0),
            Visibility = Visibility.Collapsed,
            Children = { _downloadProgressTrack, _downloadProgressText }
        };

        _releaseNotesTitle = new TextBlock
        {
            Text = "Release Notes",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 6)
        };
        _releaseNotesText = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 19
        };
        _releaseNotesCard = new Border
        {
            CornerRadius = new CornerRadius(UiTokens.RadiusCard),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 13, 16, 13),
            Margin = new Thickness(0, 0, 0, 9),
            Visibility = Visibility.Collapsed,
            Child = new StackPanel
            {
                Children =
                {
                    _releaseNotesTitle,
                    new ScrollViewer
                    {
                        MaxHeight = 190,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        Content = _releaseNotesText
                    }
                }
            }
        };

        // Shell elements
        _rootShell = new Grid();
        _titleBar = new Border { Height = 40, BorderThickness = new Thickness(0), Padding = new Thickness(16, 0, 6, 0) };
        _titleBarLabel = new TextBlock
        {
            Text = "Workspaces",
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        _modeBadgeText = new TextBlock
        {
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center
        };
        _modeBadge = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2.5, 8, 2.5),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _modeBadgeText
        };

        _pageTitle = new TextBlock { FontSize = 23, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        _pageSubtitle = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 16) };
        _pagePresenter = new ContentPresenter
        {
            MaxWidth = 680, // Win11-settings reading width, centered in the host
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        _statusText = new TextBlock
        {
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        _saveButton = CreateRoundedButton("Save & Apply", VectorIcons.Check);
        _saveButton.Click += (_, _) => SaveAndApply();

        _sidebarBorder = new Border { Width = 216, BorderThickness = new Thickness(0), Padding = new Thickness(10, 14, 10, 12) };
        _contentHostBorder = new Border { Padding = new Thickness(28, 20, 28, 12) };
        _footerBar = new Border { BorderThickness = new Thickness(0), Padding = new Thickness(20, 11, 20, 12) };

        BuildPages();
        Content = BuildShell();
        SelectTab(_pages.ContainsKey(initialTab) ? initialTab : "General", animate: false);
        if (preloadedUpdate is not null)
            ApplyUpdateInfoToUi(preloadedUpdate);
        ApplyThemeInPlace();
        UpdateResponsiveLayout();

        SizeChanged += (_, _) => UpdateResponsiveLayout();

        StateChanged += (_, _) =>
        {
            _rootShell.Margin = WindowState == WindowState.Maximized
                ? new Thickness(7)
                : new Thickness(0);
            if (_maximizeIcon is not null)
                _maximizeIcon.Data = Geometry.Parse(WindowState == WindowState.Maximized ? VectorIcons.Restore : VectorIcons.Maximize);
        };

        Closed += (_, _) =>
        {
            FlushRulesTextAutoSave();
            _rulesAutoSaveTimer.Stop();
            _updateCts.Cancel();
            _updateCts.Dispose();
            // Revert any un-saved theme, custom color, or opacity previews back to the stored config.
            var saved = _configManager.Current;
            ThemeManager.SetCustomColors(saved.CustomTheme.Base, saved.CustomTheme.Canvas, saved.CustomTheme.Text, saved.CustomTheme.Accent);
            ThemeManager.ApplyToApplicationResources(saved.Theme);
            Surfaces.PanelAlpha = (int)Math.Round(Math.Clamp(saved.PanelOpacity, 0, 100) * 2.55);
            Surfaces.NotifyChanged();
        };

        Activated += (_, _) => WindowFocusChanged?.Invoke();
        Deactivated += (_, _) => WindowFocusChanged?.Invoke();

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            WindowBackdropHelper.RemoveNativeCaptionButtons(hwnd);
            ApplyWindowBackdrop();
            ApplyThemeInPlace();
        };
    }

    private void TrySetWindowIcon()
    {
        try
        {
            Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/app.ico"));
        }
        catch { }
    }


    public void SetScratchpadTopmost(bool topmost, bool raiseToTop = false)
    {
        IntPtr hwnd = NativeHandle;
        if (topmost)
        {
            if (!Topmost)
                Topmost = true;

            if (hwnd != IntPtr.Zero)
            {
                long ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
                bool alreadyTopmost = (ex & NativeMethods.WS_EX_TOPMOST) != 0;
                if (raiseToTop || !alreadyTopmost)
                {
                    NativeMethods.SetWindowPos(
                        hwnd,
                        NativeMethods.HWND_TOPMOST,
                        0, 0, 0, 0,
                        NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
                }
            }
        }
        else
        {
            if (Topmost)
                Topmost = false;

            if (hwnd != IntPtr.Zero)
            {
                long ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
                if ((ex & NativeMethods.WS_EX_TOPMOST) != 0)
                {
                    NativeMethods.SetWindowPos(
                        hwnd,
                        NativeMethods.HWND_NOTOPMOST,
                        0, 0, 0, 0,
                        NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
                }
            }
        }
    }

    private void ApplyWindowBackdrop()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var pal = ThemeManager.GetPalette(_selectedTheme);
        _backdropActive = WindowBackdropHelper.Apply(hwnd, this, pal, _selectedBackdrop, _windowOpacity);
        if (_captionPanel is not null)
            _captionPanel.Visibility = Visibility.Visible;
    }

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private UIElement BuildShell()
    {
        // Custom seamless title bar
        var titleGrid = new Grid();
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftTitle = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        try
        {
            leftTitle.Children.Add(new Image
            {
                Source = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/app.ico")),
                Width = 18,
                Height = 18,
                Margin = new Thickness(0, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        catch { }
        leftTitle.Children.Add(_titleBarLabel);
        leftTitle.Children.Add(_modeBadge);

        // Caption buttons: DWM paints its own glyphs whenever the glass frame is
        // extended, so there are two modes —
        //   native (system backdrop ok): glass stays, DWM glyphs win, custom hidden;
        //   fallback (accent acrylic / solid): glass goes to 0 → NO system glyphs →
        //   we draw bright theme-colored buttons ourselves (ApplyWindowBackdrop swaps).
        _captionPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _captionPanel.Children.Add(CreateCaptionButton(VectorIcons.Minimize, isClose: false, () => WindowState = WindowState.Minimized));
        _captionPanel.Children.Add(CreateCaptionButton(VectorIcons.Maximize, isClose: false, ToggleMaximize));
        _maximizeIcon = _captionIcons[^1];
        _captionPanel.Children.Add(CreateCaptionButton(VectorIcons.Close, isClose: true, Close));

        Grid.SetColumn(leftTitle, 0);
        Grid.SetColumn(_captionPanel, 1);
        titleGrid.Children.Add(leftTitle);
        titleGrid.Children.Add(_captionPanel);
        _titleBar.Child = titleGrid;

        // Left navigation rail
        var navStack = new StackPanel();
        foreach (var tab in Tabs)
        {
            string key = tab.Key;

            var indicator = new Border
            {
                Width = 3,
                Height = 18,
                CornerRadius = new CornerRadius(2),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Hidden
            };

            var iconPath = VectorIcons.Create(tab.IconPath, ThemePalette.Brush(_theme.TextSecondary), size: 15, strokeThickness: 1.6);
            iconPath.Margin = new Thickness(0, 0, 10, 0);

            var labelTxt = new TextBlock
            {
                Text = tab.Title,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center
            };

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(indicator);
            row.Children.Add(iconPath);
            row.Children.Add(labelTxt);

            var navItem = new Border
            {
                CornerRadius = new CornerRadius(UiTokens.RadiusControl + 2),
                Padding = new Thickness(6, 9, 10, 9),
                Margin = new Thickness(0, 0, 0, 3),
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                Child = row
            };

            navItem.MouseEnter += (_, _) =>
            {
                if (_activeTabKey != key)
                    navItem.Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.TextPrimary, 16));
            };
            navItem.MouseLeave += (_, _) =>
            {
                if (_activeTabKey != key)
                    navItem.Background = Brushes.Transparent;
            };
            navItem.MouseLeftButtonUp += (_, _) => SelectTab(key, animate: true);

            _navButtons[key] = (navItem, indicator, iconPath, labelTxt);
            navStack.Children.Add(navItem);
        }

        var sidebarDock = new DockPanel();
        var versionTag = new TextBlock
        {
            Text = $"Workspaces v{UpdateManager.CurrentVersionString}",
            FontSize = 11,
            Margin = new Thickness(12, 8, 8, 2),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        _secondaryLabels.Add(versionTag);
        DockPanel.SetDock(versionTag, Dock.Bottom);
        sidebarDock.Children.Add(versionTag);
        var navScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = navStack
        };
        sidebarDock.Children.Add(navScroll);
        _sidebarBorder.Child = sidebarDock;

        // Right page host
        var rightStack = new DockPanel();
        var headerStack = new StackPanel();
        headerStack.Children.Add(_pageTitle);
        headerStack.Children.Add(_pageSubtitle);
        DockPanel.SetDock(headerStack, Dock.Top);
        rightStack.Children.Add(headerStack);

        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 6, 0),
            Content = _pagePresenter
        };
        rightStack.Children.Add(scroller);
        _contentHostBorder.Child = rightStack;

        // Footer bar (stacks status above buttons when window is narrow)
        var footerPanel = new ResponsiveSettingPanel(minTextWidth: 150, horizontalGap: 12, verticalGap: 8);
        footerPanel.Children.Add(_statusText);

        var btns = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var openConfigBtn = CreateRoundedButton("config.json", VectorIcons.FileCode);
        openConfigBtn.Margin = new Thickness(0, 2, 8, 2);
        openConfigBtn.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo { FileName = _configManager.ConfigPath, UseShellExecute = true }); } catch (Exception ex) { CrashLogger.Log("OpenConfig", ex); }
        };
        _secondaryButtons.Add(openConfigBtn);

        var resetBtn = CreateRoundedButton("Reset Defaults", VectorIcons.RotateCcw);
        resetBtn.Margin = new Thickness(0, 2, 8, 2);
        resetBtn.Click += (_, _) => ResetDefaults();
        _secondaryButtons.Add(resetBtn);

        _saveButton.Margin = new Thickness(0, 2, 0, 2);

        btns.Children.Add(openConfigBtn);
        btns.Children.Add(resetBtn);
        btns.Children.Add(_saveButton);
        footerPanel.Children.Add(btns);
        _footerBar.Child = footerPanel;

        // Assemble root shell
        _rootShell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _rootShell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _rootShell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _rootShell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _rootShell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        Grid.SetRow(_titleBar, 0);
        Grid.SetColumnSpan(_titleBar, 2);
        Grid.SetRow(_sidebarBorder, 1);
        Grid.SetColumn(_sidebarBorder, 0);
        Grid.SetRow(_contentHostBorder, 1);
        Grid.SetColumn(_contentHostBorder, 1);
        Grid.SetRow(_footerBar, 2);
        Grid.SetColumnSpan(_footerBar, 2);

        _rootShell.Children.Add(_titleBar);
        _rootShell.Children.Add(_sidebarBorder);
        _rootShell.Children.Add(_contentHostBorder);
        _rootShell.Children.Add(_footerBar);
        return _rootShell;
    }

    private Border CreateCaptionButton(string iconData, bool isClose, Action onClick)
    {
        var icon = VectorIcons.Create(iconData, ThemePalette.Brush(_theme.TextSecondary), size: 11, strokeThickness: 1.5);
        _captionIcons.Add(icon);

        var btn = new Border
        {
            Width = 38,
            Height = 30,
            CornerRadius = new CornerRadius(UiTokens.RadiusControl),
            Margin = new Thickness(2, 0, 2, 0),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Child = icon
        };
        WindowChrome.SetIsHitTestVisibleInChrome(btn, true);

        btn.MouseEnter += (_, _) =>
        {
            btn.Background = isClose
                ? ThemePalette.Brush(Color.FromRgb(212, 48, 60))
                : ThemePalette.Brush(ThemePalette.WithAlpha(_theme.TextPrimary, 24));
            if (isClose)
                icon.Stroke = Brushes.White;
        };
        btn.MouseLeave += (_, _) =>
        {
            btn.Background = Brushes.Transparent;
            icon.Stroke = ThemePalette.Brush(_theme.TextSecondary);
        };
        btn.MouseLeftButtonUp += (_, _) => onClick();
        return btn;
    }

    private void BuildPages()
    {
        // === 1. GENERAL ===
        var general = new StackPanel();
        general.Children.Add(CreateSettingCard(
            "Workspace Mode",
            "Independent tracks each monitor separately; Global syncs all enabled displays together.",
            CreateSegmentedControl(
                [(WorkspaceMode.Independent, "Independent"), (WorkspaceMode.Global, "Global")],
                _modePills,
                v => { _selectedMode = v; UpdateAllSelectorsVisuals(); })));

        general.Children.Add(CreateSettingCard(
            "Active Monitor Target",
            "Choose whether hotkeys target the display under your mouse cursor or the focused window.",
            CreateSegmentedControl(
                [(MonitorTargetMode.Cursor, "Cursor"), (MonitorTargetMode.FocusedWindow, "Focused")],
                _targetPills,
                v => { _selectedTarget = v; UpdateAllSelectorsVisuals(); })));

        var countItems = Enumerable.Range(2, 8).Select(n => (n, n.ToString())).ToArray();
        general.Children.Add(CreateSettingCard(
            "Workspaces per Monitor",
            "Choose how many virtual workspaces are available on each display.",
            CreateSegmentedControl(countItems, _countPills, v => { _selectedWorkspaceCount = v; OnWorkspaceCountChanged(v); UpdateAllSelectorsVisuals(); }, pillPadding: new Thickness(9, 5, 9, 5))));

        general.Children.Add(CreateSettingCard("Wrap Around Navigation", "Loop from the last workspace back to 1 when cycling Next / Previous.", _wrapAroundToggle));
        general.Children.Add(CreateSettingCard("Start with Windows", "Launch Workspaces automatically when you sign in to Windows.", _startupToggle));
        general.Children.Add(CreateSettingCard("Save & Restore Session", "Save app-to-workspace assignments in session.json and restore on startup.", _saveSessionToggle));
        _pages["General"] = general;

        // === 2. APPEARANCE ===
        var appearance = new StackPanel();
        appearance.Children.Add(CreateSettingCard(
            "Window Backdrop",
            "Native Windows 11 frosted Acrylic blur, subtle Mica wallpaper tint, or Solid fill.",
            CreateSegmentedControl(
                [(WindowBackdrop.Acrylic, "Acrylic"), (WindowBackdrop.Mica, "Mica"), (WindowBackdrop.MicaAlt, "Mica Alt"), (WindowBackdrop.Solid, "Solid")],
                _backdropPills,
                v =>
                {
                    _selectedBackdrop = v;
                    ApplyWindowBackdrop();
                    ApplyThemeInPlace();
                    _statusText.Text = $"Previewing {v} backdrop. Click Save & Apply to keep.";
                },
                pillPadding: new Thickness(10, 5, 10, 5))));

        var windowOpacityRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        windowOpacityRow.Children.Add(_windowOpacitySlider);
        windowOpacityRow.Children.Add(_windowOpacityBadge);
        var windowTintStack = new StackPanel { Orientation = Orientation.Vertical };
        windowTintStack.Children.Add(windowOpacityRow);
        windowTintStack.Children.Add(CreateSurfacePresetRow(
            new[] { ("Clear", 0), ("Frosted", 35), ("Balanced", 60), ("Dense", 85) },
            v => _windowOpacitySlider.Value = v));
        appearance.Children.Add(CreateSettingCard(
            "Backdrop Tint Strength",
            "Controls how much theme color tints the frosted blur across Settings, Overview, and Hover Previews (0% = pure blur).",
            windowTintStack));

        var swatchGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 8, 0, 2) };
        _themeSwatchGrid = swatchGrid;
        foreach (var themeEnum in Enum.GetValues<AppTheme>())
        {
            var t = themeEnum;
            var pal = ThemeManager.GetPalette(t);

            // Mini desktop mockup inside each theme swatch
            var miniPreview = new Grid { Height = 44, Margin = new Thickness(0, 0, 0, 7) };
            miniPreview.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            miniPreview.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var miniSidebar = new Border
            {
                CornerRadius = new CornerRadius(5, 0, 0, 5),
                Background = ThemePalette.Brush(pal.SurfaceBg),
                Padding = new Thickness(4, 6, 4, 6),
                Child = new StackPanel
                {
                    Children =
                    {
                        new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = ThemePalette.Brush(pal.Accent), Margin = new Thickness(0, 0, 0, 4) },
                        new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = ThemePalette.Brush(pal.PillInactive), Margin = new Thickness(0, 0, 0, 3) },
                        new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = ThemePalette.Brush(pal.PillInactive) }
                    }
                }
            };
            var miniCanvas = new Border
            {
                CornerRadius = new CornerRadius(0, 5, 5, 0),
                Background = ThemePalette.Brush(pal.CanvasBg),
                Padding = new Thickness(5),
                Child = new Grid
                {
                    Children =
                    {
                        new Border
                        {
                            Width = 24,
                            Height = 14,
                            CornerRadius = new CornerRadius(3),
                            HorizontalAlignment = HorizontalAlignment.Left,
                            VerticalAlignment = VerticalAlignment.Top,
                            Background = ThemePalette.Brush(pal.WindowBoxBg),
                            BorderBrush = ThemePalette.Brush(pal.Accent),
                            BorderThickness = new Thickness(1)
                        },
                        new Border
                        {
                            Width = 18,
                            Height = 11,
                            CornerRadius = new CornerRadius(3),
                            HorizontalAlignment = HorizontalAlignment.Right,
                            VerticalAlignment = VerticalAlignment.Bottom,
                            Background = ThemePalette.Brush(pal.PinnedBg),
                            BorderBrush = ThemePalette.Brush(pal.PinnedBorder),
                            BorderThickness = new Thickness(1)
                        }
                    }
                }
            };
            Grid.SetColumn(miniSidebar, 0);
            Grid.SetColumn(miniCanvas, 1);
            miniPreview.Children.Add(miniSidebar);
            miniPreview.Children.Add(miniCanvas);

            var checkBadge = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(8),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -3, -3, 0),
                Background = ThemePalette.Brush(pal.Accent),
                Child = VectorIcons.Create(VectorIcons.Check, ThemePalette.Brush(pal.AccentText), size: 9, strokeThickness: 2.2),
                Visibility = Visibility.Hidden
            };

            var previewOverlay = new Grid();
            previewOverlay.Children.Add(miniPreview);
            previewOverlay.Children.Add(checkBadge);

            var swatchStack = new StackPanel();
            swatchStack.Children.Add(previewOverlay);
            swatchStack.Children.Add(new TextBlock
            {
                Text = FormatEnumName(t.ToString()),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemePalette.Brush(pal.TextPrimary),
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Center
            });

            var swatchCard = new Border
            {
                Margin = new Thickness(4),
                Padding = new Thickness(8, 8, 8, 8),
                CornerRadius = new CornerRadius(UiTokens.RadiusCard),
                Cursor = Cursors.Hand,
                Background = ThemePalette.Brush(pal.WindowBg),
                BorderBrush = ThemePalette.Brush(pal.SurfaceBorder),
                BorderThickness = new Thickness(1.5),
                Child = swatchStack
            };

            swatchCard.MouseLeftButtonUp += (_, _) =>
            {
                _selectedTheme = t;
                _theme = ThemeManager.GetPalette(t);
                ThemeManager.ApplyToApplicationResources(t);
                ApplyWindowBackdrop();
                ApplyThemeInPlace();
                _statusText.Text = $"Previewing {FormatEnumName(t.ToString())}. Click Save & Apply to keep.";
            };

            _themeSwatches[t] = (swatchCard, checkBadge);
            swatchGrid.Children.Add(swatchCard);
        }

        var themeBlock = new StackPanel();
        var themeTitle = new TextBlock { Text = "Color Theme", FontSize = 13.5, FontWeight = FontWeights.SemiBold };
        var themeDesc = new TextBlock { Text = "Click any theme card for an instant live preview across Settings, OSD, Bar, and Overview.", FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) };
        _primaryLabels.Add(themeTitle);
        _secondaryLabels.Add(themeDesc);
        themeBlock.Children.Add(themeTitle);
        themeBlock.Children.Add(themeDesc);
        themeBlock.Children.Add(swatchGrid);

        // Custom theme editor — hidden until the Custom tile is selected.
        _customEditor = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 2) };
        BuildCustomEditor();
        themeBlock.Children.Add(_customEditor);

        var themeCard = new Border
        {
            CornerRadius = new CornerRadius(UiTokens.RadiusCard),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(18, 14, 18, 14),
            Margin = new Thickness(0, 0, 0, 10),
            Child = themeBlock
        };
        _settingCards.Add(themeCard);
        appearance.Children.Add(themeCard);

        appearance.Children.Add(BuildSurfacesCard());

        _pages["Appearance"] = appearance;

        // === 3. ANIMATIONS ===
        var animations = new StackPanel();
        var animGrid = new UniformGrid { Columns = 3, Margin = new Thickness(-4, 4, -4, 6) };
        _animCardsGrid = animGrid;
        foreach (var meta in AnimCards)
        {
            var style = meta.Style;
            var icon = VectorIcons.Create(meta.IconPath, ThemePalette.Brush(_theme.TextSecondary), size: 17, strokeThickness: 1.65);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            icon.Margin = new Thickness(0, 0, 0, 8);

            var title = new TextBlock { Text = meta.Title, FontSize = 12.5, FontWeight = FontWeights.SemiBold };
            var desc = new TextBlock { Text = meta.Desc, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };

            var card = new Border
            {
                Margin = new Thickness(4),
                Padding = new Thickness(13, 11, 13, 11),
                CornerRadius = new CornerRadius(UiTokens.RadiusCard),
                BorderThickness = new Thickness(1.5),
                Cursor = Cursors.Hand,
                Child = new StackPanel { Children = { icon, title, desc } }
            };

            card.MouseLeftButtonUp += (_, _) =>
            {
                _selectedAnimStyle = style;
                UpdateAllSelectorsVisuals();
            };

            _animCardMap[style] = (card, icon, title, desc);
            animGrid.Children.Add(card);
        }

        var animHeaderBlock = new StackPanel();
        var animTitle = new TextBlock { Text = "Transition Style", FontSize = 13.5, FontWeight = FontWeights.SemiBold };
        var animDesc = new TextBlock { Text = "Choose how outgoing workspaces animate away when switching.", FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8) };
        _primaryLabels.Add(animTitle);
        _secondaryLabels.Add(animDesc);
        animHeaderBlock.Children.Add(animTitle);
        animHeaderBlock.Children.Add(animDesc);
        animHeaderBlock.Children.Add(animGrid);

        var animWrapper = new Border
        {
            CornerRadius = new CornerRadius(UiTokens.RadiusCard),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(18, 14, 18, 12),
            Margin = new Thickness(0, 0, 0, 10),
            Child = animHeaderBlock
        };
        _settingCards.Add(animWrapper);
        animations.Children.Add(animWrapper);

        var sliderRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        sliderRow.Children.Add(_animDurationSlider);
        sliderRow.Children.Add(_animDurationBadge);
        animations.Children.Add(CreateSettingCard("Animation Speed", "Slide to fine-tune transition duration (60 ms to 600 ms).", sliderRow));

        var presetsRow = new WrapPanel { MaxWidth = 340 };
        foreach (var (label, ms) in new[] { ("Snappy · 100ms", 100), ("Balanced · 180ms", 180), ("Smooth · 280ms", 280), ("Cinematic · 420ms", 420) })
        {
            int targetMs = ms;
            var presetLabel = new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeights.Medium };
            _secondaryLabels.Add(presetLabel);
            var pill = new Border
            {
                CornerRadius = new CornerRadius(UiTokens.RadiusControl),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(0, 0, 6, 5),
                Cursor = Cursors.Hand,
                Child = presetLabel
            };
            pill.MouseLeftButtonUp += (_, _) => _animDurationSlider.Value = targetMs;
            _durationPresetPills.Add(pill);
            presetsRow.Children.Add(pill);
        }
        animations.Children.Add(CreateSettingCard("Quick Speed Presets", "Click a preset to update the slider immediately.", presetsRow));
        _pages["Animations"] = animations;

        // === 4. OSD & BAR ===
        var osdBar = new StackPanel();
        osdBar.Children.Add(CreateSettingCard("Switch Indicator (OSD)", "Show a sleek click-through pill displaying the active workspace on switch.", _showOsdToggle));

        // Interactive Monitor OSD Position Picker
        var posGrid = new Grid { Width = 230, Height = 122 };
        posGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        posGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        posGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        posGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        posGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        posGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        AddOsdPosNode(posGrid, OsdPosition.Top, "Top", 0, 1);
        AddOsdPosNode(posGrid, OsdPosition.Left, "Left", 1, 0);
        AddOsdPosNode(posGrid, OsdPosition.Center, "Center", 1, 1);
        AddOsdPosNode(posGrid, OsdPosition.Right, "Right", 1, 2);
        AddOsdPosNode(posGrid, OsdPosition.Bottom, "Bottom", 2, 1);

        _osdMonitorFrame = new Border
        {
            CornerRadius = new CornerRadius(UiTokens.RadiusCard),
            BorderThickness = new Thickness(1.5),
            Padding = new Thickness(8),
            Child = posGrid
        };
        osdBar.Children.Add(CreateSettingCard("OSD Position", "Click any zone inside the monitor preview to anchor the switch indicator.", _osdMonitorFrame));

        osdBar.Children.Add(CreateSettingCard(
            "OSD Orientation",
            "Auto uses slim vertical pills on Left/Right edges and horizontal pills on Top/Bottom.",
            CreateSegmentedControl(
                [(OsdOrientation.Auto, "Auto"), (OsdOrientation.Horizontal, "Horizontal"), (OsdOrientation.Vertical, "Vertical")],
                _osdOrientPills,
                v => { _selectedOsdOrient = v; UpdateAllSelectorsVisuals(); })));

        osdBar.Children.Add(CreateSettingCard("Persistent Workspace Bar", "Show a floating, clickable workspace dock on every enabled display.", _showBarToggle));
        osdBar.Children.Add(CreateSettingCard("Auto-Hide Persistent Bar", "Keep the bar hidden until your cursor hovers the monitor edge.", _autoHideBarToggle));
        osdBar.Children.Add(CreateSettingCard("Workspace Hover Preview", "Hovering a workspace pill on the persistent bar shows a mini-layout of its apps right beneath it.", _barHoverPreviewToggle));
        osdBar.Children.Add(CreateSettingCard(
            "Persistent Bar Edge",
            "Choose whether the floating dock appears at the top or bottom edge.",
            CreateSegmentedControl(
                [(BarPosition.Top, "Top"), (BarPosition.Bottom, "Bottom")],
                _barPosPills,
                v => { _selectedBarPos = v; UpdateAllSelectorsVisuals(); })));
        _pages["OsdBar"] = osdBar;

        // === 4B. SCRATCHPAD ===
        var scratchpadPage = new StackPanel();
        scratchpadPage.Children.Add(CreateSettingCard(
            "Enable Scratchpad",
            "Keep a hidden mini virtual desktop of quick-access apps you can summon over any workspace and dismiss anytime.",
            _scratchpadEnabledToggle));

        scratchpadPage.Children.Add(CreateSettingCard(
            "Scratchpad Scope",
            "Independent keeps a separate scratchpad per monitor; Global treats all enabled monitors as one extended scratchpad (apps stay on their own monitors).",
            CreateSegmentedControl(
                [(ScratchpadMode.Independent, "Independent"), (ScratchpadMode.Global, "Global (Extended)")],
                _scratchpadModePills,
                v => { _selectedScratchpadMode = v; UpdateAllSelectorsVisuals(); })));

        scratchpadPage.Children.Add(CreateSettingCard(
            "Block Background App Interaction",
            "Disable mouse clicks and focus on non-scratchpad apps while the scratchpad is open (keeps taskbar and Workspaces controls accessible).",
            _scratchpadBlockBgToggle));

        var spWinOpacityRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        spWinOpacityRow.Children.Add(_scratchpadWindowOpacitySlider);
        spWinOpacityRow.Children.Add(_scratchpadWindowOpacityBadge);
        var spWinOpacityStack = new StackPanel { Orientation = Orientation.Vertical };
        spWinOpacityStack.Children.Add(spWinOpacityRow);
        spWinOpacityStack.Children.Add(CreateSurfacePresetRow(
            new[] { ("Ghost", 70), ("Translucent", 85), ("Subtle", 95), ("Solid", 100) },
            v => _scratchpadWindowOpacitySlider.Value = v));
        scratchpadPage.Children.Add(CreateSettingCard(
            "Scratchpad Window Opacity",
            "Transparency applied to apps while summoned in the scratchpad (100% keeps apps fully opaque; restores automatically on remove/exit).",
            spWinOpacityStack));

        scratchpadPage.Children.Add(CreateGroupHeader("Screen Dimming Overlays"));

        scratchpadPage.Children.Add(CreateSettingCard(
            "Dim Active Monitor Behind Scratchpad",
            "Show a translucent backdrop between your active workspace and the floating scratchpad apps.",
            _scratchpadDimActiveToggle));

        var spActiveDimRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        spActiveDimRow.Children.Add(_scratchpadActiveDimSlider);
        spActiveDimRow.Children.Add(_scratchpadActiveDimBadge);
        var spActiveDimStack = new StackPanel { Orientation = Orientation.Vertical };
        spActiveDimStack.Children.Add(spActiveDimRow);
        spActiveDimStack.Children.Add(CreateSurfacePresetRow(
            new[] { ("Subtle", 20), ("Balanced", 35), ("Deep", 55), ("Heavy", 75) },
            v => _scratchpadActiveDimSlider.Value = v));
        scratchpadPage.Children.Add(CreateSettingCard(
            "Active Monitor Dim Strength",
            "How much to dim the regular workspace behind the summoned scratchpad.",
            spActiveDimStack));

        scratchpadPage.Children.Add(CreateSettingCard(
            "Dim Other Monitors",
            "Overlay a click-through dim layer over all non-active displays while the scratchpad is open.",
            _scratchpadDimOthersToggle));

        var spOthersDimRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        spOthersDimRow.Children.Add(_scratchpadOthersDimSlider);
        spOthersDimRow.Children.Add(_scratchpadOthersDimBadge);
        var spOthersDimStack = new StackPanel { Orientation = Orientation.Vertical };
        spOthersDimStack.Children.Add(spOthersDimRow);
        spOthersDimStack.Children.Add(CreateSurfacePresetRow(
            new[] { ("Light", 30), ("Balanced", 55), ("Dark", 75), ("Focus", 85) },
            v => _scratchpadOthersDimSlider.Value = v));
        scratchpadPage.Children.Add(CreateSettingCard(
            "Other Monitors Dim Strength",
            "Opacity of the dim overlay placed on non-active displays when Dim Other Monitors is enabled.",
            spOthersDimStack));

        scratchpadPage.Children.Add(CreateGroupHeader("Fullscreen & Program Exclusions"));

        scratchpadPage.Children.Add(CreateSettingCard(
            "Hide on Fullscreen Apps & Games",
            "Prevent the scratchpad from appearing (and auto-hide it) whenever a fullscreen game or video is active. Auto-saves immediately.",
            _scratchpadHideFullscreenToggle));

        scratchpadPage.Children.Add(BuildScratchpadSuppressedAppsCard());

        scratchpadPage.Children.Add(CreateGroupHeader("Mini Toast Notifications"));

        scratchpadPage.Children.Add(CreateSettingCard(
            "Show Mini Toast When Unavailable",
            "Display a brief, non-activating mini toast on the monitor under your mouse cursor if the scratchpad cannot open (fullscreen app, excluded program, disabled, or empty).",
            _scratchpadShowToastToggle));

        var toastPosGrid = new Grid { Width = 248, Height = 96 };
        toastPosGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        toastPosGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        toastPosGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toastPosGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toastPosGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        AddToastPosNode(toastPosGrid, ToastPosition.TopLeft, "Top L", 0, 0);
        AddToastPosNode(toastPosGrid, ToastPosition.TopCenter, "Top", 0, 1);
        AddToastPosNode(toastPosGrid, ToastPosition.TopRight, "Top R", 0, 2);
        AddToastPosNode(toastPosGrid, ToastPosition.BottomLeft, "Bot L", 1, 0);
        AddToastPosNode(toastPosGrid, ToastPosition.BottomCenter, "Bottom", 1, 1);
        AddToastPosNode(toastPosGrid, ToastPosition.BottomRight, "Bot R", 1, 2);

        _toastMonitorFrame = new Border
        {
            CornerRadius = new CornerRadius(UiTokens.RadiusCard),
            BorderThickness = new Thickness(1.5),
            Padding = new Thickness(8),
            Child = toastPosGrid
        };
        scratchpadPage.Children.Add(CreateSettingCard(
            "Mini Toast Position",
            "Click any edge or corner zone inside the monitor preview to anchor the mini toast.",
            _toastMonitorFrame));

        scratchpadPage.Children.Add(CreateSettingCard(
            "Mini Toast Size",
            "Choose between a single-line Compact pill, Medium card, or Large notification.",
            CreateSegmentedControl(
                [(ToastSize.Compact, "Compact"), (ToastSize.Medium, "Medium"), (ToastSize.Large, "Large")],
                _toastSizePills,
                v => { _selectedToastSize = v; UpdateAllSelectorsVisuals(); })));

        var toastDurRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        toastDurRow.Children.Add(_scratchpadToastDurationSlider);
        toastDurRow.Children.Add(_scratchpadToastDurationBadge);
        var toastDurStack = new StackPanel { Orientation = Orientation.Vertical };
        toastDurStack.Children.Add(toastDurRow);
        toastDurStack.Children.Add(CreateSurfacePresetRow(
            new[] { ("Quick", 1200), ("Balanced", 1800), ("Long", 3000) },
            v => _scratchpadToastDurationSlider.Value = v,
            formatValue: v => $"{v / 1000.0:0.0}s"));
        scratchpadPage.Children.Add(CreateSettingCard(
            "Mini Toast Duration",
            "How long the mini toast stays visible before fading out.",
            toastDurStack));

        var toastOpRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        toastOpRow.Children.Add(_scratchpadToastOpacitySlider);
        toastOpRow.Children.Add(_scratchpadToastOpacityBadge);
        var toastOpStack = new StackPanel { Orientation = Orientation.Vertical };
        toastOpStack.Children.Add(toastOpRow);
        toastOpStack.Children.Add(CreateSurfacePresetRow(
            new[] { ("Subtle", 65), ("Balanced", 88), ("Solid", 100) },
            v => _scratchpadToastOpacitySlider.Value = v));
        scratchpadPage.Children.Add(CreateSettingCard(
            "Mini Toast Opacity",
            "Backdrop tint strength of the mini toast (matches your active Theme and Window Backdrop).",
            toastOpStack));

        scratchpadPage.Children.Add(CreateSettingCard(
            "Test Mini Toast",
            "Preview your current position, size, duration, and opacity live on the monitor under your cursor.",
            _previewToastBtn));

        scratchpadPage.Children.Add(CreateGroupHeader("Scratchpad Shortcuts (click box and press combo)"));
        scratchpadPage.Children.Add(CreateSettingCard(
            "Toggle Scratchpad",
            "Summon or dismiss the scratchpad on the active monitor.",
            _toggleScratchpadBox));
        scratchpadPage.Children.Add(CreateSettingCard(
            "Send / Remove Active Window",
            "Stash the focused app into the scratchpad, or pull a scratchpad app back into your current workspace.",
            _moveScratchpadBox));
        _pages["Scratchpad"] = scratchpadPage;

        // === 4C. EDGE PEEK ===
        var edgePeekPage = new StackPanel();
        edgePeekPage.Children.Add(CreateSettingCard(
            "Enable Mouse Edge Peek",
            "Hold your cursor at the left or right edge of a monitor to peek at the adjacent workspace. Click an app to shift and focus it.",
            _edgePeekEnabledToggle));

        edgePeekPage.Children.Add(CreateSettingCard(
            "Preview Style",
            "State Preview shows a live-captured screenshot of the apps peeking over; Privacy shows a large layout blueprint with app icons and names only.",
            CreateSegmentedControl(
                [(EdgePeekPreviewMode.StatePreview, "State Preview"), (EdgePeekPreviewMode.Privacy, "Privacy Layout")],
                _edgePeekModePills,
                v => { _selectedEdgePeekMode = v; UpdateAllSelectorsVisuals(); })));

        var epDelayRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        epDelayRow.Children.Add(_edgePeekDelaySlider);
        epDelayRow.Children.Add(_edgePeekDelayBadge);
        var epDelayStack = new StackPanel { Orientation = Orientation.Vertical };
        epDelayStack.Children.Add(epDelayRow);
        epDelayStack.Children.Add(CreateSurfacePresetRow(
            new[] { ("Snappy", 200), ("Balanced", 350), ("Slow", 600), ("Long", 900) },
            v => _edgePeekDelaySlider.Value = v,
            unit: "ms"));
        edgePeekPage.Children.Add(CreateSettingCard(
            "Edge Hover Delay",
            "How long the mouse must rest on the left or right monitor edge before the peek preview appears.",
            epDelayStack));

        var epWidthRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        epWidthRow.Children.Add(_edgePeekWidthSlider);
        epWidthRow.Children.Add(_edgePeekWidthBadge);
        var epWidthStack = new StackPanel { Orientation = Orientation.Vertical };
        epWidthStack.Children.Add(epWidthRow);
        epWidthStack.Children.Add(CreateSurfacePresetRow(
            new[] { ("Compact", 30), ("Balanced", 40), ("Large", 50), ("Wide", 60) },
            v => _edgePeekWidthSlider.Value = v,
            unit: "%"));
        edgePeekPage.Children.Add(CreateSettingCard(
            "Peek Preview Scale",
            "Size of the peeking workspace relative to your monitor (larger values bring apps closer to actual scale).",
            epWidthStack));

        var epTriggerRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        epTriggerRow.Children.Add(_edgePeekTriggerSlider);
        epTriggerRow.Children.Add(_edgePeekTriggerBadge);
        var epTriggerStack = new StackPanel { Orientation = Orientation.Vertical };
        epTriggerStack.Children.Add(epTriggerRow);
        epTriggerStack.Children.Add(CreateSurfacePresetRow(
            new[] { ("Exact", 2), ("Normal", 4), ("Generous", 8) },
            v => _edgePeekTriggerSlider.Value = v,
            unit: "px"));
        edgePeekPage.Children.Add(CreateSettingCard(
            "Edge Hot-Zone Thickness",
            "Pixel width of the left and right edge detection strip (top and bottom corners are excluded automatically).",
            epTriggerStack));

        edgePeekPage.Children.Add(CreateGroupHeader("Behavior & Multi-Monitor"));

        edgePeekPage.Children.Add(CreateSettingCard(
            "Hide on Fullscreen Apps & Games",
            "Suppress Edge Peek on any monitor running a fullscreen game or video.",
            _edgePeekHideFullscreenToggle));

        edgePeekPage.Children.Add(CreateSettingCard(
            "Skip Shared Monitor Borders",
            "Only trigger on outer screen edges, ignoring interior seams where two monitors meet.",
            _edgePeekIgnoreSharedToggle));

        edgePeekPage.Children.Add(CreateSettingCard(
            "Test Edge Peek",
            "Preview your selected Preview Style and Peek Scale live on the right edge of your active monitor.",
            _previewEdgePeekBtn));

        _pages["EdgePeek"] = edgePeekPage;

        // === 5. MONITORS ===
        var monitorsPage = new StackPanel();
        monitorsPage.Children.Add(BuildMonitorTopologyCard());

        for (int i = 0; i < _monitors.Monitors.Count; i++)
        {
            var m = _monitors.Monitors[i];
            string primaryTag = m.IsPrimary ? "  •  Primary" : "";
            string orientation = m.Bounds.Height > m.Bounds.Width ? "Portrait" : "Landscape";
            string title = $"Monitor {i + 1}{primaryTag}";
            string desc = $"{m.Bounds.Width} × {m.Bounds.Height}  •  {orientation}  •  {(int)Math.Round(m.DpiScale * 100)}% DPI  •  {m.DeviceName}";

            var controlsRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var wsCol = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            var wsLbl = new TextBlock { Text = "Workspaces", FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
            _secondaryLabels.Add(wsLbl);
            wsCol.Children.Add(wsLbl);
            wsCol.Children.Add(_monitorToggles[m.DeviceName]);

            var spCol = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center };
            var spLbl = new TextBlock { Text = "Scratchpad", FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
            _secondaryLabels.Add(spLbl);
            spCol.Children.Add(spLbl);
            spCol.Children.Add(_monitorScratchpadToggles[m.DeviceName]);

            controlsRow.Children.Add(wsCol);
            controlsRow.Children.Add(spCol);

            monitorsPage.Children.Add(CreateSettingCard(title, desc, controlsRow));
        }
        _pages["Monitors"] = monitorsPage;

        // === 6. KEYBINDS ===
        var keybinds = new StackPanel();
        keybinds.Children.Add(CreateGroupHeader("Number Key Modifiers (paired with 1–9)"));
        keybinds.Children.Add(CreateSettingCard("Switch Workspace (+ 1..N)", "Jump directly to workspace 1–9 on the active monitor.", _switchModCombo));
        keybinds.Children.Add(CreateSettingCard("Move Window (+ 1..N)", "Send the focused window to workspace 1–9.", _moveModCombo));
        keybinds.Children.Add(CreateSettingCard("Swap Workspace (+ 1..N)", "Swap all windows between the current workspace and 1–9.", _swapModCombo));

        keybinds.Children.Add(CreateGroupHeader("Cycling & Monitor Actions (click box and press combo)"));
        keybinds.Children.Add(CreateSettingCard("Next Workspace", "Cycle forward to the next workspace.", _nextWsBox));
        keybinds.Children.Add(CreateSettingCard("Previous Workspace", "Cycle backward to the previous workspace.", _prevWsBox));
        keybinds.Children.Add(CreateSettingCard("Swap with Next Workspace", "Shift/swap the entire active workspace one slot forward.", _swapNextWsBox));
        keybinds.Children.Add(CreateSettingCard("Swap with Previous Workspace", "Shift/swap the entire active workspace one slot backward.", _swapPrevWsBox));
        keybinds.Children.Add(CreateSettingCard("Move Window to Next Monitor", "Move the focused window to the next display.", _nextMonBox));
        keybinds.Children.Add(CreateSettingCard("Move Window to Previous Monitor", "Move the focused window to the previous display.", _prevMonBox));

        keybinds.Children.Add(CreateGroupHeader("Overlays & System"));
        keybinds.Children.Add(CreateSettingCard("Workspace Overview", "Open the visual workspace mini-map.", _overviewBox));
        keybinds.Children.Add(CreateSettingCard("Pin / Unpin Active Window", "Keep the active window visible on all workspaces.", _togglePinBox));
        keybinds.Children.Add(CreateSettingCard("Toggle Independent / Global", "Switch between per-monitor and synced global workspaces.", _toggleModeBox));
        keybinds.Children.Add(CreateSettingCard("Restore All Windows", "Emergency failsafe to unhide all tracked windows.", _restoreAllBox));
        _pages["Keybinds"] = keybinds;

        // === 7. APP RULES ===
        var rules = new StackPanel();
        rules.Children.Add(BuildWorkspaceAppRulesCard());
        rules.Children.Add(BuildRunningAppsHelperCard());
        rules.Children.Add(CreateSettingCard("Always Pinned (All Workspaces)", "Apps that stay visible across every workspace simultaneously (comma-separated, e.g. PiP, Overlay).", _pinnedProcsBox));
        rules.Children.Add(CreateSettingCard("Ignored Processes", "Apps excluded from workspace management (comma-separated, e.g. Taskmgr, ShareX).", _ignoredProcsBox));
        _pages["Rules"] = rules;

        // === 8. UPDATES ===
        var updates = new StackPanel();

        var heroHeader = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        heroHeader.Children.Add(_updateHeadlineText);
        heroHeader.Children.Add(_installKindBadge);

        _checkUpdateBtn.Margin = new Thickness(0, 0, 8, 6);
        _installUpdateBtn.Margin = new Thickness(0, 0, 8, 6);
        _openReleaseBtn.Margin = new Thickness(0, 0, 0, 6);
        var heroButtons = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        heroButtons.Children.Add(_checkUpdateBtn);
        heroButtons.Children.Add(_installUpdateBtn);
        heroButtons.Children.Add(_openReleaseBtn);

        var heroContent = new StackPanel();
        heroContent.Children.Add(heroHeader);
        heroContent.Children.Add(_updateDetailText);
        heroContent.Children.Add(heroButtons);
        heroContent.Children.Add(_downloadProgressPanel);

        _primaryLabels.Add(_updateHeadlineText);
        _secondaryLabels.Add(_updateDetailText);
        _secondaryLabels.Add(_downloadProgressText);
        _primaryLabels.Add(_releaseNotesTitle);
        _secondaryLabels.Add(_releaseNotesText);

        var heroCard = new Border
        {
            CornerRadius = new CornerRadius(UiTokens.RadiusCard),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(18, 15, 18, 15),
            Margin = new Thickness(0, 0, 0, 10),
            Child = heroContent
        };
        _settingCards.Add(heroCard);
        _settingCards.Add(_releaseNotesCard);

        updates.Children.Add(heroCard);
        updates.Children.Add(_releaseNotesCard);
        updates.Children.Add(CreateSettingCard("Check for Updates on Startup", "Quietly check GitHub Releases a few seconds after Workspaces launches.", _checkUpdatesStartupToggle));
        updates.Children.Add(CreateSettingCard("Include Pre-release Builds", "Receive beta and release-candidate builds in addition to stable releases.", _includePrereleasesToggle));
        updates.Children.Add(CreateSettingCard("GitHub Repository", "Source repository for release checks (owner/repo).", _updateRepoBox));
        _pages["Updates"] = updates;
    }

    public void OpenTab(string tabKey, UpdateInfo? updateInfo = null)
    {
        if (updateInfo is not null)
            ApplyUpdateInfoToUi(updateInfo);

        if (_pages.ContainsKey(tabKey))
            SelectTab(tabKey, animate: true);

        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;

        Activate();
    }

    private async Task RunUpdateCheckAsync()
    {
        if (_isUpdateBusy) return;
        _isUpdateBusy = true;
        _checkUpdateBtn.IsEnabled = false;
        _installUpdateBtn.IsEnabled = false;
        _updateDetailText.Text = "Checking GitHub Releases...";
        _downloadProgressPanel.Visibility = Visibility.Collapsed;

        try
        {
            string repo = string.IsNullOrWhiteSpace(_updateRepoBox.Text)
                ? _configManager.Current.Updates.Repository
                : _updateRepoBox.Text.Trim();
            bool includePre = _includePrereleasesToggle.IsChecked ?? false;

            var result = await UpdateManager.CheckForUpdatesAsync(repo, includePre, _updateCts.Token);
            if (!result.Success || result.Info is null)
            {
                _updateHeadlineText.Text = $"Workspaces v{UpdateManager.CurrentVersionString}";
                _updateDetailText.Text = result.ErrorMessage ?? "Could not check for updates.";
                _installUpdateBtn.Visibility = Visibility.Collapsed;
                _openReleaseBtn.Visibility = Visibility.Collapsed;
                _releaseNotesCard.Visibility = Visibility.Collapsed;
                return;
            }

            ApplyUpdateInfoToUi(result.Info);
        }
        finally
        {
            _isUpdateBusy = false;
            _checkUpdateBtn.IsEnabled = true;
            _installUpdateBtn.IsEnabled = true;
        }
    }

    private void ApplyUpdateInfoToUi(UpdateInfo info)
    {
        _latestUpdateInfo = info;
        _installKindBadgeText.Text = info.InstallKind == InstallKind.Installed ? "INSTALLED" : "PORTABLE";

        if (info.IsUpdateAvailable)
        {
            string tag = info.IsPrerelease ? $"v{info.LatestVersion} (Pre-release)" : $"v{info.LatestVersion}";
            _updateHeadlineText.Text = $"Update available: {tag}";

            if (!string.IsNullOrWhiteSpace(info.DownloadUrl))
            {
                string modeNote = info.IsSetupAsset
                    ? "Runs silent Windows Setup installer"
                    : "Replaces Portable EXE in-place";
                string sizeStr = info.AssetSizeBytes > 0 ? $" · {UpdateManager.FormatBytes(info.AssetSizeBytes)}" : "";
                _updateDetailText.Text = $"Current: v{info.CurrentVersion}  →  Latest: v{info.LatestVersion} ({info.AssetName}{sizeStr}). {modeNote}.";
                _installUpdateBtn.Visibility = Visibility.Visible;
            }
            else
            {
                _updateDetailText.Text = $"v{info.LatestVersion} is available on GitHub, but no matching .exe asset was attached to the release.";
                _installUpdateBtn.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            _updateHeadlineText.Text = $"You're up to date (v{info.CurrentVersion})";
            string published = info.PublishedAt is { } dt ? $" · Released {dt.LocalDateTime:MMM d, yyyy}" : "";
            _updateDetailText.Text = $"Latest GitHub release is v{info.LatestVersion}{published}.";
            _installUpdateBtn.Visibility = Visibility.Collapsed;
        }

        _openReleaseBtn.Visibility = string.IsNullOrWhiteSpace(info.HtmlUrl) ? Visibility.Collapsed : Visibility.Visible;

        if (!string.IsNullOrWhiteSpace(info.ReleaseNotes))
        {
            _releaseNotesTitle.Text = $"{info.ReleaseName} — Release Notes";
            _releaseNotesText.Text = info.ReleaseNotes.Trim();
            _releaseNotesCard.Visibility = Visibility.Visible;
        }
        else
        {
            _releaseNotesCard.Visibility = Visibility.Collapsed;
        }
    }

    private async Task RunUpdateInstallAsync()
    {
        if (_isUpdateBusy || _latestUpdateInfo is null) return;
        _isUpdateBusy = true;
        _checkUpdateBtn.IsEnabled = false;
        _installUpdateBtn.IsEnabled = false;
        _downloadProgressPanel.Visibility = Visibility.Visible;
        _downloadProgressFill.Width = 0;
        _downloadProgressText.Text = $"Downloading {_latestUpdateInfo.AssetName}...";

        try
        {
            var progress = new Progress<UpdateDownloadProgress>(p =>
            {
                double trackW = _downloadProgressTrack.ActualWidth > 0 ? _downloadProgressTrack.ActualWidth : 460;
                _downloadProgressFill.Width = trackW * (p.Percentage / 100.0);
                string totalStr = p.TotalBytes > 0 ? $" / {UpdateManager.FormatBytes(p.TotalBytes)}" : "";
                _downloadProgressText.Text = $"Downloading {_latestUpdateInfo.AssetName}... {UpdateManager.FormatBytes(p.BytesDownloaded)}{totalStr} ({p.Percentage:0}%)";
            });

            var (success, error) = await UpdateManager.DownloadAndInstallAsync(
                _latestUpdateInfo,
                progress,
                () => _onPrepareExitForUpdate?.Invoke(),
                _updateCts.Token);

            if (success)
            {
                _downloadProgressText.Text = "Applying update and restarting Workspaces...";
                Application.Current.Shutdown();
                return;
            }

            _downloadProgressText.Text = error ?? "Update failed.";
        }
        finally
        {
            _isUpdateBusy = false;
            _checkUpdateBtn.IsEnabled = true;
            _installUpdateBtn.IsEnabled = true;
        }
    }

    private Border BuildMonitorTopologyCard()
    {
        var canvas = new Canvas { Width = 580, Height = 156, ClipToBounds = true };

        if (_monitors.Monitors.Count > 0)
        {
            double minX = _monitors.Monitors.Min(m => m.Bounds.Left);
            double minY = _monitors.Monitors.Min(m => m.Bounds.Top);
            double maxX = _monitors.Monitors.Max(m => m.Bounds.Right);
            double maxY = _monitors.Monitors.Max(m => m.Bounds.Bottom);

            double totalW = Math.Max(1, maxX - minX);
            double totalH = Math.Max(1, maxY - minY);

            double availW = 560;
            double availH = 128;
            double fitScale = Math.Min(availW / totalW, availH / totalH);

            double scaledW = totalW * fitScale;
            double scaledH = totalH * fitScale;
            double offsetX = (580 - scaledW) / 2.0;
            double offsetY = (156 - scaledH) / 2.0;

            for (int i = 0; i < _monitors.Monitors.Count; i++)
            {
                var m = _monitors.Monitors[i];
                string dev = m.DeviceName;
                double x = offsetX + (m.Bounds.Left - minX) * fitScale;
                double y = offsetY + (m.Bounds.Top - minY) * fitScale;
                double w = Math.Max(54, m.Bounds.Width * fitScale - 4);
                double h = Math.Max(44, m.Bounds.Height * fitScale - 4);

                var titleTxt = new TextBlock
                {
                    Text = m.IsPrimary ? $"M{i + 1} ★" : $"M{i + 1}",
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                var subTxt = new TextBlock
                {
                    Text = $"{m.Bounds.Width}×{m.Bounds.Height}",
                    FontSize = 9.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 0)
                };

                var box = new Border
                {
                    Width = w,
                    Height = h,
                    CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(1.5),
                    Cursor = Cursors.Hand,
                    ToolTip = "Click to toggle workspaces on this monitor",
                    Child = new StackPanel
                    {
                        VerticalAlignment = VerticalAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Children = { titleTxt, subTxt }
                    }
                };

                box.MouseLeftButtonUp += (_, _) =>
                {
                    if (_monitorToggles.TryGetValue(dev, out var toggle))
                        toggle.IsChecked = toggle.IsChecked != true;
                };

                Canvas.SetLeft(box, x);
                Canvas.SetTop(box, y);
                canvas.Children.Add(box);
                _monitorDiagramBoxes[dev] = (box, titleTxt, subTxt);
            }
        }

        _monitorsTopologyCanvasBorder = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 8, 0, 0),
            Padding = new Thickness(6),
            Child = new Viewbox { Stretch = Stretch.Uniform, MaxHeight = 148, Child = canvas }
        };

        var title = new TextBlock { Text = "Detected Display Layout", FontSize = 13.5, FontWeight = FontWeights.SemiBold };
        var desc = new TextBlock { Text = "Click any display below to enable or disable workspaces on it.", FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
        _primaryLabels.Add(title);
        _secondaryLabels.Add(desc);

        var card = new Border
        {
            CornerRadius = new CornerRadius(UiTokens.RadiusCard),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(18, 14, 18, 14),
            Margin = new Thickness(0, 0, 0, 10),
            Child = new StackPanel { Children = { title, desc, _monitorsTopologyCanvasBorder } }
        };
        _settingCards.Add(card);
        return card;
    }

    private void SyncWorkspaceRuleDropdown(int workspaceCount, int? preferredWorkspace = null)
    {
        int clampedCount = Math.Clamp(workspaceCount, 2, 9);
        int currentChoice = _ruleWorkspaceCombo.SelectedIndex >= 0 ? _ruleWorkspaceCombo.SelectedIndex + 1 : 1;
        int targetWs = Math.Clamp(preferredWorkspace ?? currentChoice, 1, clampedCount);

        _ruleWorkspaceCombo.Items.Clear();
        for (int i = 1; i <= clampedCount; i++)
            _ruleWorkspaceCombo.Items.Add($"Workspace {i}");

        _ruleWorkspaceCombo.SelectedIndex = targetWs - 1;
    }

    private void OnWorkspaceCountChanged(int newCount)
    {
        SyncWorkspaceRuleDropdown(newCount);

        int clampedCount = 0;
        foreach (var rule in _workspaceAppRules)
        {
            if (rule.Workspace > newCount)
            {
                rule.Workspace = newCount;
                clampedCount++;
            }
        }

        if (clampedCount > 0)
        {
            RebuildWorkspaceRulesList();
            ApplyThemeInPlace();
            AutoSaveRules(
                $"Re-pinned {clampedCount} app {(clampedCount == 1 ? "rule" : "rules")} to Workspace {newCount} (auto-saved).",
                syncWorkspaceCount: true);
        }
    }

    private void ScheduleRulesTextAutoSave()
    {
        if (_suppressRulesAutoSave || !IsLoaded)
            return;

        _rulesAutoSaveTimer.Stop();
        _rulesAutoSaveTimer.Start();
    }

    private void FlushRulesTextAutoSave()
    {
        if (_rulesAutoSaveTimer.IsEnabled)
        {
            _rulesAutoSaveTimer.Stop();
            if (!_suppressRulesAutoSave)
                AutoSaveRules("App rules auto-saved.");
        }
    }

    private void AutoSaveRules(string statusMessage, bool syncWorkspaceCount = false)
    {
        var updated = _configManager.Current.Clone();
        if (syncWorkspaceCount)
            updated.WorkspaceCount = _selectedWorkspaceCount;

        updated.Rules = new WindowRulesConfig
        {
            SwitchToWorkspaceOnOpen = _defaultRuleSwitchToWorkspace,
            PinnedProcesses = ParseList(_pinnedProcsBox.Text),
            IgnoredProcesses = ParseList(_ignoredProcsBox.Text),
            WorkspaceApps = _workspaceAppRules
                .Select(r => new AppWorkspaceRule
                {
                    ProcessName = r.ProcessName,
                    Workspace = Math.Clamp(r.Workspace, 1, updated.WorkspaceCount),
                    MonitorDeviceName = r.MonitorDeviceName,
                    SwitchToWorkspace = r.SwitchToWorkspace
                })
                .ToList()
        };

        var warnings = _onSaveAndApply(updated);

        // Preserve any unsaved Appearance preview currently active in this Settings window
        ThemeManager.ApplyToApplicationResources(_selectedTheme);

        if (warnings.Count == 0)
        {
            _statusText.Foreground = ThemePalette.Brush(_theme.Accent);
            _statusText.Text = statusMessage;
        }
        else
        {
            _statusText.Foreground = new SolidColorBrush(Color.FromRgb(235, 145, 50));
            _statusText.Text = $"{statusMessage} (warnings: {string.Join("; ", warnings)})";
        }
    }

    public void RefreshRulesFromConfig()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(RefreshRulesFromConfig);
            return;
        }

        var cfg = _configManager.Current;
        _suppressRulesAutoSave = true;
        try
        {
            _selectedWorkspaceCount = cfg.WorkspaceCount;
            SyncWorkspaceRuleDropdown(_selectedWorkspaceCount);

            _workspaceAppRules.Clear();
            foreach (var r in cfg.Rules.WorkspaceApps)
            {
                _workspaceAppRules.Add(new AppWorkspaceRule
                {
                    ProcessName = r.ProcessName,
                    Workspace = Math.Clamp(r.Workspace, 1, _selectedWorkspaceCount),
                    MonitorDeviceName = r.MonitorDeviceName ?? string.Empty,
                    SwitchToWorkspace = r.SwitchToWorkspace
                });
            }

            _defaultRuleSwitchToWorkspace = cfg.Rules.SwitchToWorkspaceOnOpen;
            if (_editingRuleOriginalProcess is null)
                _ruleSwitchToggle.IsChecked = _defaultRuleSwitchToWorkspace;
            _pinnedProcsBox.Text = string.Join(", ", cfg.Rules.PinnedProcesses);
            _ignoredProcsBox.Text = string.Join(", ", cfg.Rules.IgnoredProcesses);
            _startupToggle.IsChecked = StartupManager.IsEnabled();
            _scratchpadHideFullscreenToggle.IsChecked = cfg.Scratchpad.HideOnFullscreenApps;
            _scratchpadSuppressedProcs.Clear();
            _scratchpadSuppressedProcs.AddRange(cfg.Scratchpad.SuppressedProcesses);
            RebuildScratchpadSuppressedList();
        }
        finally
        {
            _suppressRulesAutoSave = false;
        }

        CancelEditWorkspaceRule(clearStatus: false);
        RebuildWorkspaceRulesList();
        ApplyThemeInPlace();
    }

    private Border BuildScratchpadSuppressedAppsCard()
    {
        var title = new TextBlock { Text = "Hide Scratchpad for Specific Programs", FontSize = 13.5, FontWeight = FontWeights.SemiBold };
        var desc = new TextBlock
        {
            Text = "Whenever any program in this list is actively visible on screen, the scratchpad stays hidden and cannot be summoned. Changes auto-save immediately.",
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 10)
        };
        _primaryLabels.Add(title);
        _secondaryLabels.Add(desc);

        var inputRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        _scratchpadSuppressProcBox.Margin = new Thickness(0, 0, 8, 6);
        _addScratchpadSuppressBtn.Margin = new Thickness(0, 0, 0, 6);
        inputRow.Children.Add(_scratchpadSuppressProcBox);
        inputRow.Children.Add(_addScratchpadSuppressBtn);

        RebuildScratchpadSuppressedList();

        var quickWrap = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var tracker = new WindowTracker();
        var runningNames = tracker.GetVisibleManageableWindows()
            .Select(w => WindowTracker.GetProcessName(w.Hwnd))
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n)
            .Take(10)
            .ToList();

        if (runningNames.Count > 0)
        {
            var quickLbl = new TextBlock
            {
                Text = "Quick-add running:",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 5)
            };
            _secondaryLabels.Add(quickLbl);
            quickWrap.Children.Add(quickLbl);

            foreach (var proc in runningNames)
            {
                string captured = proc;
                var txt = new TextBlock { Text = $"+ {captured}", FontSize = 11, FontWeight = FontWeights.Medium };
                _secondaryLabels.Add(txt);
                var chip = new Border
                {
                    CornerRadius = new CornerRadius(11),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(9, 3, 9, 3),
                    Margin = new Thickness(0, 0, 6, 5),
                    Cursor = Cursors.Hand,
                    ToolTip = $"Click to add '{captured}' to Scratchpad exclusions",
                    Child = txt
                };
                chip.MouseLeftButtonUp += (_, _) => AddScratchpadSuppressedProcess(captured);
                _scratchpadQuickAddChips.Add(chip);
                quickWrap.Children.Add(chip);
            }
        }

        var stack = new StackPanel
        {
            Children = { title, desc, inputRow, _scratchpadSuppressedListPanel }
        };
        if (quickWrap.Children.Count > 0)
            stack.Children.Add(quickWrap);

        var card = new Border
        {
            CornerRadius = new CornerRadius(UiTokens.RadiusCard),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 13, 16, 13),
            Margin = new Thickness(0, 0, 0, 10),
            Child = stack
        };
        _settingCards.Add(card);
        return card;
    }

    private void AddScratchpadSuppressedProcess(string rawInput)
    {
        string raw = (rawInput ?? string.Empty).Trim();
        if (raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            raw = raw[..^4].Trim();

        if (string.IsNullOrWhiteSpace(raw))
        {
            _statusText.Text = "Enter a process name (e.g. cs2, vlc, obs64) first.";
            return;
        }

        if (!_scratchpadSuppressedProcs.Contains(raw, StringComparer.OrdinalIgnoreCase))
            _scratchpadSuppressedProcs.Add(raw);

        _scratchpadSuppressProcBox.Text = string.Empty;
        RebuildScratchpadSuppressedList();
        ApplyThemeInPlace();
        AutoSaveScratchpadSuppression($"Added '{raw}' to Scratchpad exclusions (auto-saved).");
    }

    private void RebuildScratchpadSuppressedList()
    {
        _scratchpadSuppressedListPanel.Children.Clear();
        _scratchpadSuppressedRows.Clear();
        _scratchpadSuppressedTexts.Clear();
        _scratchpadSuppressedRemoveBtns.Clear();

        if (_scratchpadSuppressedProcs.Count == 0)
        {
            var emptyTxt = new TextBlock
            {
                Text = "No excluded programs added yet.",
                FontSize = 11.5,
                Margin = new Thickness(2, 2, 0, 0)
            };
            _scratchpadSuppressedTexts.Add(emptyTxt);
            _scratchpadSuppressedListPanel.Children.Add(emptyTxt);
            return;
        }

        foreach (var proc in _scratchpadSuppressedProcs.OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
        {
            string captured = proc;

            var rowGrid = new Grid();
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var nameTxt = new TextBlock
            {
                Text = captured,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _scratchpadSuppressedTexts.Add(nameTxt);

            var removeBtn = CreateRoundedButton("Remove");
            removeBtn.Padding = new Thickness(10, 4, 10, 4);
            removeBtn.FontSize = 11;
            removeBtn.Click += (_, _) =>
            {
                _scratchpadSuppressedProcs.RemoveAll(s => s.Equals(captured, StringComparison.OrdinalIgnoreCase));
                RebuildScratchpadSuppressedList();
                ApplyThemeInPlace();
                AutoSaveScratchpadSuppression($"Removed '{captured}' from Scratchpad exclusions (auto-saved).");
            };
            _scratchpadSuppressedRemoveBtns.Add(removeBtn);

            Grid.SetColumn(nameTxt, 0);
            Grid.SetColumn(removeBtn, 1);
            rowGrid.Children.Add(nameTxt);
            rowGrid.Children.Add(removeBtn);

            var rowBorder = new Border
            {
                CornerRadius = new CornerRadius(UiTokens.RadiusControl),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 6),
                Child = rowGrid
            };
            _scratchpadSuppressedRows.Add(rowBorder);
            _scratchpadSuppressedListPanel.Children.Add(rowBorder);
        }
    }

    private void AutoSaveScratchpadSuppression(string statusMessage)
    {
        var updated = _configManager.Current.Clone();
        updated.Scratchpad.HideOnFullscreenApps = _scratchpadHideFullscreenToggle.IsChecked ?? true;
        updated.Scratchpad.SuppressedProcesses = [.. _scratchpadSuppressedProcs];

        var warnings = _onSaveAndApply(updated);
        ThemeManager.ApplyToApplicationResources(_selectedTheme);

        if (warnings.Count == 0)
        {
            _statusText.Foreground = ThemePalette.Brush(_theme.Accent);
            _statusText.Text = statusMessage;
        }
        else
        {
            _statusText.Foreground = new SolidColorBrush(Color.FromRgb(235, 145, 50));
            _statusText.Text = $"{statusMessage} (warnings: {string.Join("; ", warnings)})";
        }
    }

    private Border BuildWorkspaceAppRulesCard()
    {
        var title = new TextBlock { Text = "Pin Apps to a Specific Workspace", FontSize = 13.5, FontWeight = FontWeights.SemiBold };
        var desc = new TextBlock
        {
            Text = "Bind apps to a workspace so launching or opening them (even from Start Menu) switches there automatically. Rule edits auto-save immediately.",
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 10)
        };
        _primaryLabels.Add(title);
        _secondaryLabels.Add(desc);

        var inputRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

        _ruleProcBox.Margin = new Thickness(0, 0, 8, 8);
        _ruleWorkspaceCombo.Margin = new Thickness(0, 0, 8, 8);
        _ruleMonitorCombo.Margin = new Thickness(0, 0, 8, 8);
        _addWorkspaceRuleBtn.Margin = new Thickness(0, 0, 6, 8);
        _cancelEditRuleBtn.Margin = new Thickness(0, 0, 0, 8);

        inputRow.Children.Add(_ruleProcBox);
        inputRow.Children.Add(_ruleWorkspaceCombo);
        inputRow.Children.Add(_ruleMonitorCombo);
        inputRow.Children.Add(_addWorkspaceRuleBtn);
        inputRow.Children.Add(_cancelEditRuleBtn);

        var switchRow = new Grid { Margin = new Thickness(0, 2, 0, 4) };
        switchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        switchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _ruleSwitchToggle.VerticalAlignment = VerticalAlignment.Center;
        _ruleSwitchLabel = new TextBlock
        {
            Text = "Switch to workspace when pinned app opens (off = send silently in background)",
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0)
        };
        _secondaryLabels.Add(_ruleSwitchLabel);
        Grid.SetColumn(_ruleSwitchToggle, 0);
        Grid.SetColumn(_ruleSwitchLabel, 1);
        switchRow.Children.Add(_ruleSwitchToggle);
        switchRow.Children.Add(_ruleSwitchLabel);

        RebuildWorkspaceRulesList();

        var card = new Border
        {
            CornerRadius = new CornerRadius(UiTokens.RadiusCard),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 13, 16, 13),
            Margin = new Thickness(0, 0, 0, 10),
            Child = new StackPanel
            {
                Children = { title, desc, inputRow, switchRow, _workspaceRulesListPanel }
            }
        };
        _settingCards.Add(card);
        return card;
    }

    private void OnRuleSwitchToggleChanged()
    {
        if (_suppressRulesAutoSave || !IsLoaded)
            return;

        if (_editingRuleOriginalProcess is null)
        {
            _defaultRuleSwitchToWorkspace = _ruleSwitchToggle.IsChecked ?? true;
            AutoSaveRules(_defaultRuleSwitchToWorkspace
                ? "Default for new pinned apps: Auto-switch (auto-saved)."
                : "Default for new pinned apps: Silent in background (auto-saved).");
        }
    }

    private void CommitPendingRuleEditIfAny()
    {
        if (_editingRuleOriginalProcess is null)
            return;

        string raw = _ruleProcBox.Text.Trim();
        if (raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            raw = raw[..^4].Trim();

        if (string.IsNullOrWhiteSpace(raw))
            return;

        int ws = Math.Clamp(_ruleWorkspaceCombo.SelectedIndex + 1, 1, _selectedWorkspaceCount);
        int monIdx = Math.Clamp(_ruleMonitorCombo.SelectedIndex, 0, Math.Max(0, _monitorRuleChoices.Count - 1));
        string monDevice = _monitorRuleChoices.Count > 0 ? _monitorRuleChoices[monIdx].DeviceName : string.Empty;
        bool switchOnOpen = _ruleSwitchToggle.IsChecked ?? _defaultRuleSwitchToWorkspace;

        _workspaceAppRules.RemoveAll(r => r.ProcessName.Equals(_editingRuleOriginalProcess, StringComparison.OrdinalIgnoreCase));
        _workspaceAppRules.RemoveAll(r => r.ProcessName.Equals(raw, StringComparison.OrdinalIgnoreCase));
        _workspaceAppRules.Add(new AppWorkspaceRule
        {
            ProcessName = raw,
            Workspace = ws,
            MonitorDeviceName = monDevice,
            SwitchToWorkspace = switchOnOpen
        });

        _editingRuleOriginalProcess = null;
        _ruleProcBox.Text = string.Empty;
        SyncWorkspaceRuleDropdown(_selectedWorkspaceCount, 1);
        if (_ruleMonitorCombo.Items.Count > 0)
            _ruleMonitorCombo.SelectedIndex = 0;

        _suppressRulesAutoSave = true;
        try { _ruleSwitchToggle.IsChecked = _defaultRuleSwitchToWorkspace; }
        finally { _suppressRulesAutoSave = false; }

        if (_ruleSwitchLabel is not null)
            _ruleSwitchLabel.Text = "Switch to workspace when pinned app opens (off = send silently in background)";

        SetRoundedButtonContent(_addWorkspaceRuleBtn, "Pin App", VectorIcons.Pin);
        _cancelEditRuleBtn.Visibility = Visibility.Collapsed;
        RebuildWorkspaceRulesList();
        ApplyThemeInPlace();
    }

    private void BeginEditWorkspaceRule(AppWorkspaceRule rule)
    {
        _editingRuleOriginalProcess = rule.ProcessName;
        _ruleProcBox.Text = rule.ProcessName;
        SyncWorkspaceRuleDropdown(_selectedWorkspaceCount, rule.Workspace);

        int monIdx = 0;
        if (!string.IsNullOrWhiteSpace(rule.MonitorDeviceName))
        {
            monIdx = _monitorRuleChoices.FindIndex(c => c.DeviceName.Equals(rule.MonitorDeviceName, StringComparison.OrdinalIgnoreCase));
            if (monIdx < 0)
            {
                _monitorRuleChoices.Add((rule.MonitorDeviceName, rule.MonitorDeviceName));
                _ruleMonitorCombo.Items.Add(rule.MonitorDeviceName);
                monIdx = _monitorRuleChoices.Count - 1;
            }
        }
        _ruleMonitorCombo.SelectedIndex = monIdx;

        _suppressRulesAutoSave = true;
        try { _ruleSwitchToggle.IsChecked = rule.SwitchToWorkspace; }
        finally { _suppressRulesAutoSave = false; }

        if (_ruleSwitchLabel is not null)
            _ruleSwitchLabel.Text = $"Switch to workspace when '{rule.ProcessName}' opens (off = send silently in background)";

        SetRoundedButtonContent(_addWorkspaceRuleBtn, "Update Rule", VectorIcons.Check);
        _cancelEditRuleBtn.Visibility = Visibility.Visible;

        RebuildWorkspaceRulesList();
        ApplyThemeInPlace();

        _ruleProcBox.Focus();
        _ruleProcBox.CaretIndex = _ruleProcBox.Text.Length;
        _statusText.Foreground = ThemePalette.Brush(_theme.TextSecondary);
        _statusText.Text = $"Editing '{rule.ProcessName}' — modify fields above and click Update Rule.";
    }

    private void CancelEditWorkspaceRule(bool clearStatus = true)
    {
        bool wasEditing = _editingRuleOriginalProcess is not null;
        _editingRuleOriginalProcess = null;
        _ruleProcBox.Text = string.Empty;
        SyncWorkspaceRuleDropdown(_selectedWorkspaceCount, 1);
        if (_ruleMonitorCombo.Items.Count > 0)
            _ruleMonitorCombo.SelectedIndex = 0;

        _suppressRulesAutoSave = true;
        try { _ruleSwitchToggle.IsChecked = _defaultRuleSwitchToWorkspace; }
        finally { _suppressRulesAutoSave = false; }

        if (_ruleSwitchLabel is not null)
            _ruleSwitchLabel.Text = "Switch to workspace when pinned app opens (off = send silently in background)";

        SetRoundedButtonContent(_addWorkspaceRuleBtn, "Pin App", VectorIcons.Pin);
        _cancelEditRuleBtn.Visibility = Visibility.Collapsed;

        if (wasEditing)
        {
            RebuildWorkspaceRulesList();
            ApplyThemeInPlace();
            if (clearStatus)
            {
                _statusText.Foreground = ThemePalette.Brush(_theme.TextSecondary);
                _statusText.Text = "Edit canceled.";
            }
        }
    }

    private void AddOrUpdateWorkspaceRuleFromInputs()
    {
        string raw = _ruleProcBox.Text.Trim();
        if (raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            raw = raw[..^4].Trim();

        if (string.IsNullOrWhiteSpace(raw))
        {
            _statusText.Text = "Enter a process name (or click a running app chip below) first.";
            return;
        }

        int ws = Math.Clamp(_ruleWorkspaceCombo.SelectedIndex + 1, 1, _selectedWorkspaceCount);
        int monIdx = Math.Clamp(_ruleMonitorCombo.SelectedIndex, 0, Math.Max(0, _monitorRuleChoices.Count - 1));
        string monDevice = _monitorRuleChoices.Count > 0 ? _monitorRuleChoices[monIdx].DeviceName : string.Empty;
        bool switchOnOpen = _ruleSwitchToggle.IsChecked ?? _defaultRuleSwitchToWorkspace;

        bool wasEdit = _editingRuleOriginalProcess is not null;
        if (wasEdit)
            _workspaceAppRules.RemoveAll(r => r.ProcessName.Equals(_editingRuleOriginalProcess, StringComparison.OrdinalIgnoreCase));
        else
            _defaultRuleSwitchToWorkspace = switchOnOpen;

        _workspaceAppRules.RemoveAll(r => r.ProcessName.Equals(raw, StringComparison.OrdinalIgnoreCase));
        _workspaceAppRules.Add(new AppWorkspaceRule
        {
            ProcessName = raw,
            Workspace = ws,
            MonitorDeviceName = monDevice,
            SwitchToWorkspace = switchOnOpen
        });

        _editingRuleOriginalProcess = null;
        _ruleProcBox.Text = string.Empty;
        SyncWorkspaceRuleDropdown(_selectedWorkspaceCount, 1);
        if (_ruleMonitorCombo.Items.Count > 0)
            _ruleMonitorCombo.SelectedIndex = 0;

        // Preserve user's toggle preference instead of snapping it back to ON
        _suppressRulesAutoSave = true;
        try { _ruleSwitchToggle.IsChecked = _defaultRuleSwitchToWorkspace; }
        finally { _suppressRulesAutoSave = false; }

        if (_ruleSwitchLabel is not null)
            _ruleSwitchLabel.Text = "Switch to workspace when pinned app opens (off = send silently in background)";

        SetRoundedButtonContent(_addWorkspaceRuleBtn, "Pin App", VectorIcons.Pin);
        _cancelEditRuleBtn.Visibility = Visibility.Collapsed;

        RebuildWorkspaceRulesList();
        ApplyThemeInPlace();

        string modeLabel = switchOnOpen ? "Auto-switch" : "Silent";
        string msg = wasEdit
            ? $"Updated '{raw}' → Workspace {ws} ({modeLabel}, auto-saved)."
            : $"Pinned '{raw}' → Workspace {ws} ({modeLabel}, auto-saved).";
        AutoSaveRules(msg, syncWorkspaceCount: true);
    }

    private void RebuildWorkspaceRulesList()
    {
        _workspaceRulesListPanel.Children.Clear();
        _workspaceRuleRows.Clear();
        _workspaceRulePrimaryTexts.Clear();
        _workspaceRuleSecondaryTexts.Clear();
        _workspaceRuleBadges.Clear();
        _workspaceRuleBadgeTexts.Clear();
        _workspaceRuleModePills.Clear();
        _workspaceRuleActionButtons.Clear();

        if (_workspaceAppRules.Count == 0)
        {
            var emptyTxt = new TextBlock
            {
                Text = "No apps pinned to specific workspaces yet.",
                FontSize = 11.5,
                Margin = new Thickness(2, 4, 0, 0)
            };
            _workspaceRuleSecondaryTexts.Add(emptyTxt);
            _workspaceRulesListPanel.Children.Add(emptyTxt);
            return;
        }

        foreach (var rule in _workspaceAppRules.OrderBy(r => r.Workspace).ThenBy(r => r.ProcessName))
        {
            var captured = rule;

            var rowGrid = new Grid();
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var leftPanel = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                Cursor = Cursors.Hand,
                ToolTip = "Double-click to edit rule"
            };
            leftPanel.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2)
                    BeginEditWorkspaceRule(captured);
            };

            var procText = new TextBlock
            {
                Text = rule.ProcessName,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            _workspaceRulePrimaryTexts.Add(procText);

            var wsBadgeText = new TextBlock
            {
                Text = $"Workspace {rule.Workspace}",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            var wsBadge = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 2.5, 7, 2.5),
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = wsBadgeText
            };
            _workspaceRuleBadges.Add(wsBadge);
            _workspaceRuleBadgeTexts.Add(wsBadgeText);

            string monLabel = FormatRuleMonitorLabel(rule.MonitorDeviceName);
            var metaText = new TextBlock
            {
                Text = $"  ·  {monLabel}",
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            _workspaceRuleSecondaryTexts.Add(metaText);

            bool isAutoSwitch = rule.SwitchToWorkspace;
            var modePillText = new TextBlock
            {
                Text = isAutoSwitch ? "Auto-switch" : "Silent",
                FontSize = 10.5,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center
            };
            var modePill = new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = isAutoSwitch
                    ? "Auto-switches to this workspace when opened · Click to switch to Silent"
                    : "Sends silently in background · Click to enable Auto-switch",
                Child = modePillText
            };
            modePill.MouseLeftButtonDown += (_, e) => e.Handled = true;
            modePill.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                captured.SwitchToWorkspace = !captured.SwitchToWorkspace;
                if (_editingRuleOriginalProcess is not null
                    && _editingRuleOriginalProcess.Equals(captured.ProcessName, StringComparison.OrdinalIgnoreCase))
                {
                    _suppressRulesAutoSave = true;
                    try { _ruleSwitchToggle.IsChecked = captured.SwitchToWorkspace; }
                    finally { _suppressRulesAutoSave = false; }
                }
                RebuildWorkspaceRulesList();
                ApplyThemeInPlace();
                AutoSaveRules($"'{captured.ProcessName}': {(captured.SwitchToWorkspace ? "Auto-switch" : "Silent")} (auto-saved).");
            };
            _workspaceRuleModePills.Add((modePill, modePillText, isAutoSwitch));

            leftPanel.Children.Add(procText);
            leftPanel.Children.Add(wsBadge);
            leftPanel.Children.Add(metaText);
            leftPanel.Children.Add(modePill);

            var actionButtons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var editBtn = CreateRoundedButton("Edit");
            editBtn.Padding = new Thickness(10, 4, 10, 4);
            editBtn.FontSize = 11;
            editBtn.Margin = new Thickness(0, 0, 6, 0);
            editBtn.Click += (_, _) => BeginEditWorkspaceRule(captured);
            _workspaceRuleActionButtons.Add(editBtn);

            var removeBtn = CreateRoundedButton("Remove");
            removeBtn.Padding = new Thickness(10, 4, 10, 4);
            removeBtn.FontSize = 11;
            removeBtn.Click += (_, _) =>
            {
                bool removedEditing = _editingRuleOriginalProcess is not null
                    && _editingRuleOriginalProcess.Equals(captured.ProcessName, StringComparison.OrdinalIgnoreCase);

                _workspaceAppRules.RemoveAll(r => r.ProcessName.Equals(captured.ProcessName, StringComparison.OrdinalIgnoreCase));
                if (removedEditing)
                    CancelEditWorkspaceRule(clearStatus: false);

                RebuildWorkspaceRulesList();
                ApplyThemeInPlace();
                AutoSaveRules($"Removed '{captured.ProcessName}' rule (auto-saved).");
            };
            _workspaceRuleActionButtons.Add(removeBtn);

            actionButtons.Children.Add(editBtn);
            actionButtons.Children.Add(removeBtn);

            Grid.SetColumn(leftPanel, 0);
            Grid.SetColumn(actionButtons, 1);
            rowGrid.Children.Add(leftPanel);
            rowGrid.Children.Add(actionButtons);

            var rowBorder = new Border
            {
                CornerRadius = new CornerRadius(UiTokens.RadiusControl),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 6),
                Child = rowGrid
            };
            _workspaceRuleRows.Add((rowBorder, rule.ProcessName));
            _workspaceRulesListPanel.Children.Add(rowBorder);
        }
    }

    private string FormatRuleMonitorLabel(string? deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
            return "Any Monitor";

        var match = _monitorRuleChoices.FirstOrDefault(c => c.DeviceName.Equals(deviceName, StringComparison.OrdinalIgnoreCase));
        return !string.IsNullOrEmpty(match.Label) ? match.Label : deviceName;
    }

    private Border BuildRunningAppsHelperCard()
    {
        var tracker = new WindowTracker();
        var runningNames = tracker.GetVisibleManageableWindows()
            .Select(w => WindowTracker.GetProcessName(w.Hwnd))
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n)
            .Take(12)
            .ToList();

        var wrap = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var proc in runningNames)
        {
            string name = proc;
            var txt = new TextBlock { Text = $"+ {name}", FontSize = 11.5, FontWeight = FontWeights.Medium };
            _secondaryLabels.Add(txt);
            var chip = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 6, 6),
                Cursor = Cursors.Hand,
                ToolTip = "Left-click: fill Workspace Pin input  •  Shift+click: Always Pinned (all workspaces)  •  Right-click: Ignored",
                Child = txt
            };
            chip.MouseLeftButtonUp += (_, _) =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
                {
                    _suppressRulesAutoSave = true;
                    AppendProcessToBox(_pinnedProcsBox, name);
                    _suppressRulesAutoSave = false;
                    _rulesAutoSaveTimer.Stop();
                    AutoSaveRules($"Added '{name}' to Always Pinned (auto-saved).");
                }
                else
                {
                    _ruleProcBox.Text = name;
                    _ruleProcBox.Focus();
                    _ruleProcBox.CaretIndex = _ruleProcBox.Text.Length;
                }
            };
            chip.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                _suppressRulesAutoSave = true;
                AppendProcessToBox(_ignoredProcsBox, name);
                _suppressRulesAutoSave = false;
                _rulesAutoSaveTimer.Stop();
                AutoSaveRules($"Added '{name}' to Ignored Processes (auto-saved).");
            };
            _runningAppChips.Add(chip);
            wrap.Children.Add(chip);
        }

        if (runningNames.Count == 0)
        {
            var none = new TextBlock { Text = "No manageable running apps detected right now.", FontSize = 11.5 };
            _secondaryLabels.Add(none);
            wrap.Children.Add(none);
        }

        var title = new TextBlock { Text = "Quick-Add Running Apps", FontSize = 13.5, FontWeight = FontWeights.SemiBold };
        var desc = new TextBlock { Text = "Left-click a chip to pin it to a workspace above · Shift+click for All Workspaces · Right-click to ignore.", FontSize = 11.5, Margin = new Thickness(0, 2, 0, 0) };
        _primaryLabels.Add(title);
        _secondaryLabels.Add(desc);

        var card = new Border
        {
            CornerRadius = new CornerRadius(UiTokens.RadiusCard),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(18, 14, 18, 12),
            Margin = new Thickness(0, 0, 0, 10),
            Child = new StackPanel { Children = { title, desc, wrap } }
        };
        _settingCards.Add(card);
        return card;
    }

    private void BuildCustomEditor()
    {
        var head = new TextBlock
        {
            Text = "Custom Theme",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold
        };
        var headDesc = new TextBlock
        {
            Text = "Pick your own colors — surfaces, borders, muted text and toggles derive automatically. Live preview everywhere.",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 8)
        };
        _primaryLabels.Add(head);
        _secondaryLabels.Add(headDesc);
        _customEditor.Children.Add(head);
        _customEditor.Children.Add(headDesc);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int i = 0; i < 4; i++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        AddCustomChipRow(grid, 0, "Background", _customBase, c =>
        {
            _customBase = c;
            PushCustomTheme();
        });
        AddCustomChipRow(grid, 1, "Canvas", _customCanvas, c =>
        {
            _customCanvas = c;
            PushCustomTheme();
        });
        AddCustomChipRow(grid, 2, "Text", _customText, c =>
        {
            _customText = c;
            PushCustomTheme();
        });
        AddCustomChipRow(grid, 3, "Accent", _customAccent, c =>
        {
            _customAccent = c;
            PushCustomTheme();
        });

        _customEditor.Children.Add(grid);

        var note = new TextBlock
        {
            Text = "Saved with Save & Apply (config.json → CustomTheme).",
            FontSize = 10.5,
            Margin = new Thickness(0, 8, 0, 0)
        };
        _secondaryLabels.Add(note);
        _customEditor.Children.Add(note);
    }

    private void AddCustomChipRow(Grid grid, int row, string label, Color initial, Action<Color> onPick)
    {
        var lbl = new TextBlock
        {
            Text = label,
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 4, 16, 4)
        };
        _secondaryLabels.Add(lbl);

        var hexLabel = new TextBlock
        {
            Text = ToHex(initial),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0)
        };

        var chip = new Border
        {
            Width = 34,
            Height = 24,
            CornerRadius = new CornerRadius(6),
            BorderBrush = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.TextPrimary, 60)),
            BorderThickness = new Thickness(1),
            Background = ThemePalette.Brush(initial),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center
        };
        _customChips[label] = (chip, hexLabel);
        chip.MouseLeftButtonUp += (_, _) => PickCustomColor(label, onPick);

        Grid.SetRow(lbl, row);
        Grid.SetColumn(lbl, 0);
        Grid.SetRow(chip, row);
        Grid.SetColumn(chip, 1);
        Grid.SetRow(hexLabel, row);
        Grid.SetColumn(hexLabel, 2);
        grid.Children.Add(lbl);
        grid.Children.Add(chip);
        grid.Children.Add(hexLabel);
    }

    private void PickCustomColor(string label, Action<Color> onPick)
    {
        Color current = Colors.White;
        if (_customChips[label].Chip.Background is SolidColorBrush sb)
            current = sb.Color;

        using var dlg = new WinForms.ColorDialog
        {
            FullOpen = true,
            Color = System.Drawing.Color.FromArgb(255, current.R, current.G, current.B)
        };
        if (dlg.ShowDialog(new WindowHandle(new WindowInteropHelper(this).Handle)) == WinForms.DialogResult.OK)
        {
            var c = Color.FromRgb(dlg.Color.R, dlg.Color.G, dlg.Color.B);
            onPick(c);
        }
    }

    private sealed class WindowHandle(IntPtr handle) : WinForms.IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }

    private void PushCustomTheme()
    {
        ThemeManager.SetCustomColors(ToHex(_customBase), ToHex(_customCanvas), ToHex(_customText), ToHex(_customAccent));
        _theme = ThemeManager.GetPalette(_selectedTheme);
        foreach (var (label, parts) in _customChips)
        {
            Color c = label switch
            {
                "Background" => _customBase,
                "Canvas" => _customCanvas,
                "Text" => _customText,
                _ => _customAccent
            };
            parts.Chip.Background = ThemePalette.Brush(c);
            parts.HexLabel.Text = ToHex(c);
        }
        ApplyWindowBackdrop();
        ApplyThemeInPlace();
    }

    private static Color ParseHexColor(string? hex, Color fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex) && ColorConverter.ConvertFromString(hex.Trim()) is Color c)
                return c;
        }
        catch { }
        return fallback;
    }

    private static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private Border BuildSurfacesCard()
    {
        var panelRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        panelRow.Children.Add(_panelOpacitySlider);
        panelRow.Children.Add(_panelOpacityBadge);

        var panelStack = new StackPanel { Orientation = Orientation.Vertical };
        panelStack.Children.Add(panelRow);
        panelStack.Children.Add(CreateSurfacePresetRow(
            new[] { ("Subtle", 45), ("Balanced", 70), ("Bold", 90), ("Solid", 100) },
            v => _panelOpacitySlider.Value = v));

        return CreateSettingCard(
            "OSD & Bar Opacity",
            "How see-through the switch indicator (OSD) and floating workspace bar are — lower shows more of your desktop. The bar previews live; OSD picks it up on next show.",
            panelStack);
    }

    private UIElement CreateSurfacePresetRow(
        (string Label, int Value)[] presets,
        Action<int> apply,
        string unit = "%",
        Func<int, string>? formatValue = null)
    {
        var row = new WrapPanel { MaxWidth = 300, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var (label, value) in presets)
        {
            int target = value;
            string formatted = formatValue is not null ? formatValue(value) : $"{value}{unit}";
            var txt = new TextBlock
            {
                Text = $"{label} · {formatted}",
                FontSize = 11,
                FontWeight = FontWeights.Medium
            };
            _secondaryLabels.Add(txt);
            var pill = new Border
            {
                CornerRadius = new CornerRadius(UiTokens.RadiusControl),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 3.5, 8, 3.5),
                Margin = new Thickness(0, 0, 6, 5),
                Cursor = Cursors.Hand,
                Child = txt
            };
            pill.MouseLeftButtonUp += (_, _) => apply(target);
            _surfacePresetPills.Add(pill);
            row.Children.Add(pill);
        }
        return row;
    }

    private static void AppendProcessToBox(TextBox box, string procName)
    {
        var items = ParseList(box.Text);
        if (!items.Contains(procName, StringComparer.OrdinalIgnoreCase))
            items.Add(procName);
        box.Text = string.Join(", ", items);
    }

    private void AddOsdPosNode(Grid grid, OsdPosition pos, string label, int row, int col)
    {
        var txt = new TextBlock
        {
            Text = label,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var pill = new Border
        {
            CornerRadius = new CornerRadius(UiTokens.RadiusControl),
            Margin = new Thickness(3),
            Cursor = Cursors.Hand,
            BorderThickness = new Thickness(1),
            Child = txt
        };
        pill.MouseLeftButtonUp += (_, _) =>
        {
            _selectedOsdPos = pos;
            UpdateAllSelectorsVisuals();
        };
        Grid.SetRow(pill, row);
        Grid.SetColumn(pill, col);
        grid.Children.Add(pill);
        _osdPosButtons[pos] = (pill, txt);
    }

    private void AddToastPosNode(Grid grid, ToastPosition pos, string label, int row, int col)
    {
        var txt = new TextBlock
        {
            Text = label,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var pill = new Border
        {
            CornerRadius = new CornerRadius(UiTokens.RadiusControl),
            Margin = new Thickness(3),
            Cursor = Cursors.Hand,
            BorderThickness = new Thickness(1),
            Child = txt
        };
        pill.MouseLeftButtonUp += (_, _) =>
        {
            _selectedToastPos = pos;
            UpdateAllSelectorsVisuals();
        };
        Grid.SetRow(pill, row);
        Grid.SetColumn(pill, col);
        grid.Children.Add(pill);
        _toastPosButtons[pos] = (pill, txt);
    }

    private ScratchpadConfig BuildCurrentScratchpadDraftConfig() => new()
    {
        Enabled = _scratchpadEnabledToggle.IsChecked ?? true,
        Mode = _selectedScratchpadMode,
        WindowOpacity = (int)Math.Round(_scratchpadWindowOpacitySlider.Value),
        DimActiveMonitor = _scratchpadDimActiveToggle.IsChecked ?? true,
        ActiveMonitorDimOpacity = (int)Math.Round(_scratchpadActiveDimSlider.Value),
        DimOtherMonitors = _scratchpadDimOthersToggle.IsChecked ?? false,
        OtherMonitorsDimOpacity = (int)Math.Round(_scratchpadOthersDimSlider.Value),
        BlockBackgroundInteraction = _scratchpadBlockBgToggle.IsChecked ?? false,
        HideOnFullscreenApps = _scratchpadHideFullscreenToggle.IsChecked ?? true,
        SuppressedProcesses = [.. _scratchpadSuppressedProcs],
        ShowToast = _scratchpadShowToastToggle.IsChecked ?? true,
        ToastPosition = _selectedToastPos,
        ToastSize = _selectedToastSize,
        ToastDurationMs = (int)Math.Round(_scratchpadToastDurationSlider.Value),
        ToastOpacity = (int)Math.Round(_scratchpadToastOpacitySlider.Value),
        DisabledMonitors = _monitorScratchpadToggles
            .Where(kv => kv.Value.IsChecked != true)
            .Select(kv => kv.Key)
            .Concat(_disconnectedDisabledScratchpadMonitors)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList()
    };

    private EdgePeekConfig BuildCurrentEdgePeekDraftConfig() => new()
    {
        Enabled = _edgePeekEnabledToggle.IsChecked ?? true,
        PreviewMode = _selectedEdgePeekMode,
        HoverDelayMs = (int)Math.Round(_edgePeekDelaySlider.Value),
        PeekWidthPercent = (int)Math.Round(_edgePeekWidthSlider.Value),
        EdgeTriggerPx = (int)Math.Round(_edgePeekTriggerSlider.Value),
        HideOnFullscreenApps = _edgePeekHideFullscreenToggle.IsChecked ?? true,
        IgnoreSharedMonitorEdges = _edgePeekIgnoreSharedToggle.IsChecked ?? false
    };


    private Border CreateSegmentedControl<T>(
        (T Value, string Label)[] options,
        Dictionary<T, (Border Pill, TextBlock Label)> store,
        Action<T> onSelect,
        Thickness? pillPadding = null) where T : notnull
    {
        var panel = new WrapPanel { Orientation = Orientation.Horizontal };
        var pad = pillPadding ?? new Thickness(12, 5.5, 12, 5.5);

        foreach (var (val, label) in options)
        {
            T captured = val;
            var txt = new TextBlock
            {
                Text = label,
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var pill = new Border
            {
                CornerRadius = new CornerRadius(UiTokens.RadiusControl),
                Padding = pad,
                Margin = new Thickness(1.5),
                Cursor = Cursors.Hand,
                Child = txt
            };
            pill.MouseLeftButtonUp += (_, _) => onSelect(captured);
            store[captured] = (pill, txt);
            panel.Children.Add(pill);
        }

        var shell = new Border
        {
            CornerRadius = new CornerRadius(UiTokens.RadiusControl + 2),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(2.5),
            Child = panel
        };
        _segmentedShells.Add(shell);
        return shell;
    }

    private TextBlock CreateGroupHeader(string text)
    {
        var tb = new TextBlock
        {
            Text = text.ToUpperInvariant(),
            FontSize = 10.5,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(4, 10, 0, 7)
        };
        _groupHeaders.Add(tb);
        return tb;
    }

    private void SelectTab(string key, bool animate)
    {
        if (!_pages.TryGetValue(key, out var page))
            return;

        _activeTabKey = key;
        var info = Tabs.First(t => t.Key == key);
        _pageTitle.Text = info.Title;
        _pageSubtitle.Text = info.Subtitle;
        _pagePresenter.Content = page;

        UpdateNavHighlights();

        if (animate)
        {
            var slide = new TranslateTransform(0, 8);
            _pagePresenter.RenderTransform = slide;
            var dur = TimeSpan.FromMilliseconds(160);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            _pagePresenter.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1.0, dur) { EasingFunction = ease });
            slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, dur) { EasingFunction = ease });
        }
    }

    private void UpdateNavHighlights()
    {
        var accentBrush = ThemePalette.Brush(_theme.Accent);
        var primaryBrush = ThemePalette.Brush(_theme.TextPrimary);
        var secondaryBrush = ThemePalette.Brush(_theme.TextSecondary);
        var activeBg = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 36));

        foreach (var (key, parts) in _navButtons)
        {
            bool active = key == _activeTabKey;
            parts.Indicator.Background = accentBrush;
            parts.Indicator.Visibility = active ? Visibility.Visible : Visibility.Hidden;
            parts.Container.Background = active ? activeBg : Brushes.Transparent;
            parts.Icon.Stroke = active ? accentBrush : secondaryBrush;
            parts.Label.Foreground = active ? primaryBrush : secondaryBrush;
            parts.Label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    private void UpdateAllSelectorsVisuals()
    {
        ApplySegmented(_modePills, _selectedMode);
        ApplySegmented(_targetPills, _selectedTarget);
        ApplySegmented(_countPills, _selectedWorkspaceCount);
        ApplySegmented(_backdropPills, _selectedBackdrop);
        ApplySegmented(_osdOrientPills, _selectedOsdOrient);
        ApplySegmented(_barPosPills, _selectedBarPos);
        ApplySegmented(_scratchpadModePills, _selectedScratchpadMode);
        ApplySegmented(_toastSizePills, _selectedToastSize);
        ApplySegmented(_edgePeekModePills, _selectedEdgePeekMode);

        // Titlebar mode badge
        _modeBadgeText.Text = _selectedMode == WorkspaceMode.Global ? "GLOBAL" : "INDEPENDENT";
        _modeBadgeText.Foreground = ThemePalette.Brush(_theme.Accent);
        _modeBadge.Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 34));

        // Animation cards
        var accentBrush = ThemePalette.Brush(_theme.Accent);
        var primaryBrush = ThemePalette.Brush(_theme.TextPrimary);
        var secondaryBrush = ThemePalette.Brush(_theme.TextSecondary);
        var borderBrush = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.SurfaceBorder, 90));
        var activeFill = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 30));
        var idleFill = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.ControlBg, 190));

        foreach (var (style, parts) in _animCardMap)
        {
            bool active = style == _selectedAnimStyle;
            parts.Card.Background = active ? activeFill : idleFill;
            parts.Card.BorderBrush = active ? accentBrush : borderBrush;
            parts.Card.BorderThickness = new Thickness(active ? 1.8 : 1);
            parts.Icon.Stroke = active ? accentBrush : secondaryBrush;
            parts.Title.Foreground = active ? accentBrush : primaryBrush;
            parts.Desc.Foreground = secondaryBrush;
        }

        // OSD Position picker
        foreach (var (pos, parts) in _osdPosButtons)
        {
            bool active = pos == _selectedOsdPos;
            parts.Pill.Background = active ? accentBrush : ThemePalette.Brush(_theme.PillInactive);
            parts.Pill.BorderBrush = active ? accentBrush : borderBrush;
            parts.Label.Foreground = active ? ThemePalette.Brush(_theme.AccentText) : secondaryBrush;
        }

        foreach (var (pos, parts) in _toastPosButtons)
        {
            bool active = pos == _selectedToastPos;
            parts.Pill.Background = active ? accentBrush : ThemePalette.Brush(_theme.PillInactive);
            parts.Pill.BorderBrush = active ? accentBrush : borderBrush;
            parts.Label.Foreground = active ? ThemePalette.Brush(_theme.AccentText) : secondaryBrush;
        }

        UpdateMonitorDiagramVisuals();
    }

    private void UpdateMonitorDiagramVisuals()
    {
        var accentBrush = ThemePalette.Brush(_theme.Accent);
        var primaryBrush = ThemePalette.Brush(_theme.TextPrimary);
        var mutedBrush = ThemePalette.Brush(_theme.TextMuted);
        var activeBg = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 36));
        var disabledBg = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.ControlBg, 130));
        var disabledBorder = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.SurfaceBorder, 70));

        foreach (var (dev, parts) in _monitorDiagramBoxes)
        {
            bool enabled = !_monitorToggles.TryGetValue(dev, out var tgl) || tgl.IsChecked == true;
            parts.Box.Background = enabled ? activeBg : disabledBg;
            parts.Box.BorderBrush = enabled ? accentBrush : disabledBorder;
            parts.Title.Foreground = enabled ? primaryBrush : mutedBrush;
            parts.Sub.Foreground = enabled ? ThemePalette.Brush(_theme.TextSecondary) : mutedBrush;
            parts.Box.Opacity = enabled ? 1.0 : 0.6;
        }
    }

    private void ApplySegmented<T>(Dictionary<T, (Border Pill, TextBlock Label)> map, T selected) where T : notnull
    {
        var accentBrush = ThemePalette.Brush(_theme.Accent);
        var accentText = ThemePalette.Brush(_theme.AccentText);
        var secondary = ThemePalette.Brush(_theme.TextSecondary);

        foreach (var (val, parts) in map)
        {
            bool active = EqualityComparer<T>.Default.Equals(val, selected);
            parts.Pill.Background = active ? accentBrush : Brushes.Transparent;
            parts.Label.Foreground = active ? accentText : secondary;
            parts.Label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    private void ApplyThemeInPlace()
    {
        var primaryBrush = ThemePalette.Brush(_theme.TextPrimary);
        var secondaryBrush = ThemePalette.Brush(_theme.TextSecondary);
        var accentBrush = ThemePalette.Brush(_theme.Accent);
        var accentTextBrush = ThemePalette.Brush(_theme.AccentText);
        var surfaceBorder = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.SurfaceBorder, 95));
        var ctrlBg = ThemePalette.Brush(_theme.ControlBg);
        var ctrlBorder = ThemePalette.Brush(_theme.ControlBorder);
        var secBtnBg = ThemePalette.Brush(_theme.SecondaryButtonBg);

        // Single-pass background is managed by WindowBackdropHelper.Apply (no double-tinting).
        if (!_backdropActive)
            Background = ThemePalette.Brush(_theme.WindowBg);
        _titleBar.Background = Brushes.Transparent;
        _sidebarBorder.Background = Brushes.Transparent;
        _footerBar.Background = Brushes.Transparent;

        Foreground = primaryBrush;
        _titleBar.BorderBrush = Brushes.Transparent;
        _titleBarLabel.Foreground = primaryBrush;
        _sidebarBorder.BorderBrush = Brushes.Transparent;
        _footerBar.BorderBrush = Brushes.Transparent;
        _pageTitle.Foreground = primaryBrush;
        _pageSubtitle.Foreground = secondaryBrush;
        _statusText.Foreground = secondaryBrush;

        foreach (var icon in _captionIcons)
            icon.Stroke = secondaryBrush;

        var cardFill = ThemePalette.Brush(_backdropActive ? ThemePalette.WithAlpha(_theme.CardBg, _theme.IsLight ? (byte)175 : (byte)118) : _theme.CardBg);
        var cardEdge = Surfaces.EdgeBrush(_theme, strong: false);
        foreach (var card in _settingCards)
        {
            card.Background = cardFill;
            card.BorderBrush = cardEdge;
        }

        foreach (var shell in _segmentedShells)
        {
            shell.Background = ctrlBg;
            shell.BorderBrush = ctrlBorder;
        }

        if (_osdMonitorFrame is not null)
        {
            _osdMonitorFrame.Background = ThemePalette.Brush(_theme.CanvasBg);
            _osdMonitorFrame.BorderBrush = ctrlBorder;
        }
        if (_toastMonitorFrame is not null)
        {
            _toastMonitorFrame.Background = ThemePalette.Brush(_theme.CanvasBg);
            _toastMonitorFrame.BorderBrush = ctrlBorder;
        }

        if (_monitorsTopologyCanvasBorder is not null)
        {
            _monitorsTopologyCanvasBorder.Background = ThemePalette.Brush(_theme.CanvasBg);
            _monitorsTopologyCanvasBorder.BorderBrush = surfaceBorder;
        }

        _animDurationBadge.Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 34));
        _animDurationBadgeText.Foreground = accentBrush;
        _panelOpacityBadge.Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 34));
        _panelOpacityBadgeText.Foreground = accentBrush;
        _windowOpacityBadge.Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 34));
        _windowOpacityBadgeText.Foreground = accentBrush;
        _scratchpadWindowOpacityBadge.Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 34));
        _scratchpadWindowOpacityBadgeText.Foreground = accentBrush;
        _scratchpadActiveDimBadge.Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 34));
        _scratchpadActiveDimBadgeText.Foreground = accentBrush;
        _scratchpadOthersDimBadge.Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 34));
        _scratchpadOthersDimBadgeText.Foreground = accentBrush;
        _scratchpadToastDurationBadge.Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 34));
        _scratchpadToastDurationBadgeText.Foreground = accentBrush;
        _scratchpadToastOpacityBadge.Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 34));
        _scratchpadToastOpacityBadgeText.Foreground = accentBrush;
        _edgePeekDelayBadge.Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 34));
        _edgePeekDelayBadgeText.Foreground = accentBrush;
        _edgePeekWidthBadge.Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 34));
        _edgePeekWidthBadgeText.Foreground = accentBrush;
        _edgePeekTriggerBadge.Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 34));
        _edgePeekTriggerBadgeText.Foreground = accentBrush;

        foreach (var pill in _durationPresetPills.Concat(_runningAppChips).Concat(_surfacePresetPills))
        {
            pill.Background = ctrlBg;
            pill.BorderBrush = ctrlBorder;
        }

        if (_customEditor is not null)
            _customEditor.Visibility = _selectedTheme == AppTheme.Custom ? Visibility.Visible : Visibility.Collapsed;

        foreach (var h in _groupHeaders)
            h.Foreground = accentBrush;
        foreach (var lbl in _primaryLabels)
            lbl.Foreground = primaryBrush;
        foreach (var lbl in _secondaryLabels)
            lbl.Foreground = secondaryBrush;

        foreach (var toggle in _toggleSwitches)
        {
            toggle.Background = accentBrush;
            toggle.BorderBrush = ctrlBorder;
            toggle.Foreground = accentTextBrush;
        }

        foreach (var (t, parts) in _themeSwatches)
        {
            bool selected = t == _selectedTheme;
            var pal = ThemeManager.GetPalette(t);
            parts.Card.BorderBrush = ThemePalette.Brush(selected ? _theme.Accent : pal.SurfaceBorder);
            parts.Card.BorderThickness = new Thickness(selected ? 2.5 : 1);
            parts.CheckBadge.Visibility = selected ? Visibility.Visible : Visibility.Hidden;
        }

        foreach (var btn in _secondaryButtons)
        {
            btn.Foreground = primaryBrush;
            btn.Background = secBtnBg;
            btn.BorderBrush = surfaceBorder;
        }

        _installKindBadge.Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 34));
        _installKindBadgeText.Foreground = accentBrush;
        _downloadProgressTrack.Background = ctrlBg;
        _downloadProgressFill.Background = accentBrush;
        _installUpdateBtn.Foreground = accentTextBrush;
        _installUpdateBtn.Background = accentBrush;
        _installUpdateBtn.BorderBrush = accentBrush;

        _addWorkspaceRuleBtn.Foreground = accentTextBrush;
        _addWorkspaceRuleBtn.Background = accentBrush;
        _addWorkspaceRuleBtn.BorderBrush = accentBrush;
        _addScratchpadSuppressBtn.Foreground = accentTextBrush;
        _addScratchpadSuppressBtn.Background = accentBrush;
        _addScratchpadSuppressBtn.BorderBrush = accentBrush;
        foreach (var row in _scratchpadSuppressedRows)
        {
            row.Background = ctrlBg;
            row.BorderBrush = ctrlBorder;
        }
        foreach (var t in _scratchpadSuppressedTexts)
            t.Foreground = _scratchpadSuppressedProcs.Count == 0 ? secondaryBrush : primaryBrush;
        foreach (var btn in _scratchpadSuppressedRemoveBtns)
        {
            btn.Foreground = primaryBrush;
            btn.Background = secBtnBg;
            btn.BorderBrush = surfaceBorder;
        }
        foreach (var chip in _scratchpadQuickAddChips)
        {
            chip.Background = ctrlBg;
            chip.BorderBrush = ctrlBorder;
        }

        var editingRowBg = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 24));
        foreach (var (row, procName) in _workspaceRuleRows)
        {
            bool isEditing = _editingRuleOriginalProcess is not null
                && _editingRuleOriginalProcess.Equals(procName, StringComparison.OrdinalIgnoreCase);
            row.Background = isEditing ? editingRowBg : ctrlBg;
            row.BorderBrush = isEditing ? accentBrush : ctrlBorder;
            row.BorderThickness = new Thickness(isEditing ? 1.5 : 1);
        }
        foreach (var t in _workspaceRulePrimaryTexts)
            t.Foreground = primaryBrush;
        foreach (var t in _workspaceRuleSecondaryTexts)
            t.Foreground = secondaryBrush;
        var ruleBadgeBg = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 36));
        foreach (var b in _workspaceRuleBadges)
            b.Background = ruleBadgeBg;
        foreach (var t in _workspaceRuleBadgeTexts)
            t.Foreground = accentBrush;
        var modeActiveBg = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 26));
        var modeActiveBorder = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 95));
        foreach (var (pill, label, isAuto) in _workspaceRuleModePills)
        {
            pill.Background = isAuto ? modeActiveBg : secBtnBg;
            pill.BorderBrush = isAuto ? modeActiveBorder : ctrlBorder;
            label.Foreground = isAuto ? accentBrush : secondaryBrush;
        }
        foreach (var btn in _workspaceRuleActionButtons)
        {
            btn.Foreground = primaryBrush;
            btn.Background = secBtnBg;
            btn.BorderBrush = surfaceBorder;
        }

        _saveButton.Foreground = accentTextBrush;
        _saveButton.Background = accentBrush;
        _saveButton.BorderBrush = accentBrush;
        _saveButton.Effect = new System.Windows.Media.Effects.DropShadowEffect
        {
            BlurRadius = 14,
            ShadowDepth = 0,
            Opacity = 0.35,
            Color = _theme.Accent
        };

        UpdateNavHighlights();
        UpdateAllSelectorsVisuals();
    }

    private void UpdateResponsiveLayout()
    {
        double w = ActualWidth > 0 ? ActualWidth : Width;
        bool compact = w < 740;
        bool medium = w < 860;

        _sidebarBorder.Width = compact ? 168 : 210;
        _sidebarBorder.Padding = compact ? new Thickness(8, 10, 8, 10) : new Thickness(10, 14, 10, 12);
        _contentHostBorder.Padding = compact
            ? new Thickness(14, 14, 14, 10)
            : (medium ? new Thickness(20, 16, 20, 10) : new Thickness(28, 20, 28, 12));
        _footerBar.Padding = compact ? new Thickness(14, 9, 14, 10) : new Thickness(20, 11, 20, 12);

        double contentW = Math.Min(680, Math.Max(260,
            w - _sidebarBorder.Width - _contentHostBorder.Padding.Left - _contentHostBorder.Padding.Right - 28));

        if (_themeSwatchGrid is not null)
        {
            int cols = contentW >= 510 ? 4 : (contentW >= 360 ? 3 : 2);
            if (_themeSwatchGrid.Columns != cols)
                _themeSwatchGrid.Columns = cols;
        }

        if (_animCardsGrid is not null)
        {
            int cols = contentW >= 460 ? 3 : (contentW >= 290 ? 2 : 1);
            if (_animCardsGrid.Columns != cols)
                _animCardsGrid.Columns = cols;
        }
    }

    private Border CreateSettingCard(string title, string description, UIElement control)
    {
        var panel = new ResponsiveSettingPanel(minTextWidth: 200, horizontalGap: 18, verticalGap: 10);

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

        var titleTxt = new TextBlock
        {
            Text = title,
            FontSize = 13.5,
            FontWeight = FontWeights.Medium,
            TextWrapping = TextWrapping.Wrap
        };
        var descTxt = new TextBlock
        {
            Text = description,
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0)
        };

        _primaryLabels.Add(titleTxt);
        _secondaryLabels.Add(descTxt);
        textStack.Children.Add(titleTxt);
        textStack.Children.Add(descTxt);

        panel.Children.Add(textStack);
        panel.Children.Add(control);

        var card = new Border
        {
            CornerRadius = new CornerRadius(UiTokens.RadiusCard),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(18, 14, 18, 14),
            Margin = new Thickness(0, 0, 0, 10),
            Child = panel
        };
        _settingCards.Add(card);
        return card;
    }

    /// <summary>
    /// Responsive 2-child panel: arranges [Text, Control] side-by-side when enough horizontal
    /// room exists, and stacks Control neatly below Text whenever resized narrower so nothing
    /// clips off-screen or crushes text into unreadable narrow columns.
    /// </summary>
    private sealed class ResponsiveSettingPanel(
        double minTextWidth = 200,
        double horizontalGap = 18,
        double verticalGap = 10) : Panel
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            if (InternalChildren.Count == 0)
                return default;

            if (InternalChildren.Count == 1)
            {
                InternalChildren[0].Measure(availableSize);
                return InternalChildren[0].DesiredSize;
            }

            var text = InternalChildren[0];
            var ctrl = InternalChildren[1];

            bool infiniteW = double.IsInfinity(availableSize.Width) || double.IsNaN(availableSize.Width);
            double availW = infiniteW ? 640.0 : Math.Max(0.0, availableSize.Width);

            ctrl.Measure(new Size(availW, double.PositiveInfinity));
            double ctrlW = double.IsNaN(ctrl.DesiredSize.Width) ? 0.0 : Math.Max(0.0, ctrl.DesiredSize.Width);
            double ctrlH = double.IsNaN(ctrl.DesiredSize.Height) ? 0.0 : Math.Max(0.0, ctrl.DesiredSize.Height);
            bool stack = !infiniteW && (availW - ctrlW - horizontalGap) < minTextWidth;

            if (!stack)
            {
                double textAvailW = Math.Max(0.0, availW - ctrlW - horizontalGap);
                text.Measure(new Size(textAvailW, double.PositiveInfinity));
                double textW = double.IsNaN(text.DesiredSize.Width) ? 0.0 : Math.Max(0.0, text.DesiredSize.Width);
                double textH = double.IsNaN(text.DesiredSize.Height) ? 0.0 : Math.Max(0.0, text.DesiredSize.Height);
                double w = infiniteW ? textW + horizontalGap + ctrlW : availW;
                double h = Math.Max(textH, ctrlH);
                return new Size(Math.Max(0.0, w), Math.Max(0.0, h));
            }

            text.Measure(new Size(availW, double.PositiveInfinity));
            double sTextH = double.IsNaN(text.DesiredSize.Height) ? 0.0 : Math.Max(0.0, text.DesiredSize.Height);
            double stackedH = sTextH + verticalGap + ctrlH;
            return new Size(Math.Max(0.0, availW), Math.Max(0.0, stackedH));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            if (InternalChildren.Count == 0)
                return finalSize;

            if (InternalChildren.Count == 1)
            {
                InternalChildren[0].Arrange(new Rect(finalSize));
                return finalSize;
            }

            var text = InternalChildren[0];
            var ctrl = InternalChildren[1];

            double w = double.IsNaN(finalSize.Width) ? 0.0 : Math.Max(0.0, finalSize.Width);
            double totalH = double.IsNaN(finalSize.Height) ? 0.0 : Math.Max(0.0, finalSize.Height);
            double rawCtrlW = double.IsNaN(ctrl.DesiredSize.Width) ? 0.0 : Math.Max(0.0, ctrl.DesiredSize.Width);
            double ctrlW = Math.Clamp(rawCtrlW, 0.0, w);
            double textH = double.IsNaN(text.DesiredSize.Height) ? 0.0 : Math.Max(0.0, text.DesiredSize.Height);
            double ctrlH = double.IsNaN(ctrl.DesiredSize.Height) ? 0.0 : Math.Max(0.0, ctrl.DesiredSize.Height);
            bool stack = (w - ctrlW - horizontalGap) < minTextWidth;

            if (!stack)
            {
                double textW = Math.Max(0.0, w - ctrlW - horizontalGap);
                double textY = Math.Max(0.0, (totalH - textH) / 2.0);
                double ctrlY = Math.Max(0.0, (totalH - ctrlH) / 2.0);

                text.Arrange(new Rect(0, textY, textW, textH));
                ctrl.Arrange(new Rect(Math.Max(0.0, w - ctrlW), ctrlY, ctrlW, ctrlH));
            }
            else
            {
                text.Arrange(new Rect(0, 0, w, textH));
                ctrl.Arrange(new Rect(0, textH + verticalGap, ctrlW, ctrlH));
            }

            return finalSize;
        }
    }

    private ToggleButton CreateToggleSwitch(bool isChecked)
    {
        var template = new ControlTemplate(typeof(ToggleButton));

        var trackFactory = new FrameworkElementFactory(typeof(Border), "Track");
        trackFactory.SetValue(WidthProperty, 44.0);
        trackFactory.SetValue(HeightProperty, 24.0);
        trackFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
        trackFactory.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        trackFactory.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(60, 160, 170, 190)));
        trackFactory.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush")
        {
            RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
        });

        var thumbFactory = new FrameworkElementFactory(typeof(Border), "Thumb");
        thumbFactory.SetValue(WidthProperty, 16.0);
        thumbFactory.SetValue(HeightProperty, 16.0);
        thumbFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        thumbFactory.SetValue(Border.BackgroundProperty, Brushes.White);
        thumbFactory.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
        thumbFactory.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        thumbFactory.SetValue(MarginProperty, new Thickness(3, 0, 3, 0));

        trackFactory.AppendChild(thumbFactory);
        template.VisualTree = trackFactory;

        var checkedTrigger = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        checkedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new System.Windows.Data.Binding("Background")
        {
            RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
        }, "Track"));
        checkedTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, new System.Windows.Data.Binding("Background")
        {
            RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
        }, "Track"));
        checkedTrigger.Setters.Add(new Setter(HorizontalAlignmentProperty, HorizontalAlignment.Right, "Thumb"));
        // Checked thumb must contrast with the accent track (Monochrome's near-white
        // accent + hardcoded white thumb = invisible switch).
        checkedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new System.Windows.Data.Binding("Foreground")
        {
            RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
        }, "Thumb"));
        template.Triggers.Add(checkedTrigger);

        var toggle = new ToggleButton
        {
            IsChecked = isChecked,
            Cursor = Cursors.Hand,
            Template = template
        };

        _toggleSwitches.Add(toggle);
        return toggle;
    }

    private void SaveAndApply()
    {
        CommitPendingRuleEditIfAny();
        _defaultRuleSwitchToWorkspace = _ruleSwitchToggle.IsChecked ?? _defaultRuleSwitchToWorkspace;

        var disabledMonitors = _monitorToggles
            .Where(kv => kv.Value.IsChecked != true)
            .Select(kv => kv.Key)
            .Concat(_disconnectedDisabledMonitors)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var disabledScratchpadMonitors = _monitorScratchpadToggles
            .Where(kv => kv.Value.IsChecked != true)
            .Select(kv => kv.Key)
            .Concat(_disconnectedDisabledScratchpadMonitors)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var updated = new AppConfig
        {
            Mode = _selectedMode,
            TargetMode = _selectedTarget,
            WorkspaceCount = _selectedWorkspaceCount,
            WrapAround = _wrapAroundToggle.IsChecked ?? true,
            Theme = _selectedTheme,
            Backdrop = _selectedBackdrop,
            WindowOpacity = (int)Math.Round(_windowOpacitySlider.Value),
            CustomTheme = new CustomThemeConfig
            {
                Base = ToHex(_customBase),
                Canvas = ToHex(_customCanvas),
                Text = ToHex(_customText),
                Accent = ToHex(_customAccent)
            },
            PanelOpacity = (int)Math.Round(_panelOpacitySlider.Value),
            ShowOsd = _showOsdToggle.IsChecked ?? true,
            OsdPosition = _selectedOsdPos,
            OsdOrientation = _selectedOsdOrient,
            ShowPersistentBar = _showBarToggle.IsChecked ?? false,
            AutoHidePersistentBar = _autoHideBarToggle.IsChecked ?? false,
            ShowBarHoverPreview = _barHoverPreviewToggle.IsChecked ?? true,
            PersistentBarPosition = _selectedBarPos,
            AnimationStyle = _selectedAnimStyle,
            AnimationDurationMs = (int)Math.Round(_animDurationSlider.Value),
            StartWithWindows = _startupToggle.IsChecked ?? false,
            SaveAndRestoreSession = _saveSessionToggle.IsChecked ?? true,
            DisabledMonitors = disabledMonitors,
            Keybinds = new KeybindConfig
            {
                SwitchModifier = _switchModCombo.SelectedItem?.ToString() ?? "Alt",
                MoveModifier = _moveModCombo.SelectedItem?.ToString() ?? "Alt+Shift",
                SwapModifier = _swapModCombo.SelectedItem?.ToString() ?? "Ctrl+Alt",
                NextWorkspace = _nextWsBox.Text.Trim(),
                PrevWorkspace = _prevWsBox.Text.Trim(),
                SwapNextWorkspace = _swapNextWsBox.Text.Trim(),
                SwapPrevWorkspace = _swapPrevWsBox.Text.Trim(),
                MoveToNextMonitor = _nextMonBox.Text.Trim(),
                MoveToPrevMonitor = _prevMonBox.Text.Trim(),
                TogglePin = _togglePinBox.Text.Trim(),
                Overview = _overviewBox.Text.Trim(),
                ToggleMode = _toggleModeBox.Text.Trim(),
                RestoreAll = _restoreAllBox.Text.Trim(),
                ToggleScratchpad = _toggleScratchpadBox.Text.Trim(),
                MoveToScratchpad = _moveScratchpadBox.Text.Trim()
            },
            Rules = new WindowRulesConfig
            {
                SwitchToWorkspaceOnOpen = _defaultRuleSwitchToWorkspace,
                PinnedProcesses = ParseList(_pinnedProcsBox.Text),
                IgnoredProcesses = ParseList(_ignoredProcsBox.Text),
                WorkspaceApps = _workspaceAppRules
                    .Select(r => new AppWorkspaceRule
                    {
                        ProcessName = r.ProcessName,
                        Workspace = Math.Clamp(r.Workspace, 1, _selectedWorkspaceCount),
                        MonitorDeviceName = r.MonitorDeviceName,
                        SwitchToWorkspace = r.SwitchToWorkspace
                    })
                    .ToList()
            },
            Scratchpad = new ScratchpadConfig
            {
                Enabled = _scratchpadEnabledToggle.IsChecked ?? true,
                Mode = _selectedScratchpadMode,
                WindowOpacity = (int)Math.Round(_scratchpadWindowOpacitySlider.Value),
                DimActiveMonitor = _scratchpadDimActiveToggle.IsChecked ?? true,
                ActiveMonitorDimOpacity = (int)Math.Round(_scratchpadActiveDimSlider.Value),
                DimOtherMonitors = _scratchpadDimOthersToggle.IsChecked ?? false,
                OtherMonitorsDimOpacity = (int)Math.Round(_scratchpadOthersDimSlider.Value),
                BlockBackgroundInteraction = _scratchpadBlockBgToggle.IsChecked ?? false,
                HideOnFullscreenApps = _scratchpadHideFullscreenToggle.IsChecked ?? true,
                SuppressedProcesses = [.. _scratchpadSuppressedProcs],
                ShowToast = _scratchpadShowToastToggle.IsChecked ?? true,
                ToastPosition = _selectedToastPos,
                ToastSize = _selectedToastSize,
                ToastDurationMs = (int)Math.Round(_scratchpadToastDurationSlider.Value),
                ToastOpacity = (int)Math.Round(_scratchpadToastOpacitySlider.Value),
                DisabledMonitors = disabledScratchpadMonitors
            },
            EdgePeek = new EdgePeekConfig
            {
                Enabled = _edgePeekEnabledToggle.IsChecked ?? true,
                PreviewMode = _selectedEdgePeekMode,
                HoverDelayMs = (int)Math.Round(_edgePeekDelaySlider.Value),
                PeekWidthPercent = (int)Math.Round(_edgePeekWidthSlider.Value),
                EdgeTriggerPx = (int)Math.Round(_edgePeekTriggerSlider.Value),
                HideOnFullscreenApps = _edgePeekHideFullscreenToggle.IsChecked ?? true,
                IgnoreSharedMonitorEdges = _edgePeekIgnoreSharedToggle.IsChecked ?? false
            },
            Updates = new UpdateConfig
            {
                CheckOnStartup = _checkUpdatesStartupToggle.IsChecked ?? true,
                IncludePrereleases = _includePrereleasesToggle.IsChecked ?? false,
                Repository = _updateRepoBox.Text.Trim()
            }
        };

        var warnings = _onSaveAndApply(updated);

        _theme = ThemeManager.GetPalette(_selectedTheme);
        ThemeManager.ApplyToApplicationResources(_selectedTheme);
        ApplyWindowBackdrop();
        ApplyThemeInPlace();

        if (warnings.Count == 0)
        {
            _statusText.Foreground = ThemePalette.Brush(_theme.Accent);
            _statusText.Text = "Saved and applied!";
        }
        else
        {
            _statusText.Foreground = new SolidColorBrush(Color.FromRgb(235, 145, 50));
            _statusText.Text = "Saved with warnings: " + string.Join("; ", warnings);
        }
    }

    private void ResetDefaults()
    {
        var def = new AppConfig();
        _selectedMode = def.Mode;
        _selectedTarget = def.TargetMode;
        _selectedWorkspaceCount = def.WorkspaceCount;
        _wrapAroundToggle.IsChecked = def.WrapAround;
        _selectedTheme = def.Theme;
        _selectedBackdrop = def.Backdrop;
        _windowOpacitySlider.Value = def.WindowOpacity;
        _customBase = ParseHexColor(def.CustomTheme.Base, Color.FromRgb(16, 20, 28));
        _customCanvas = ParseHexColor(def.CustomTheme.Canvas, Color.FromRgb(11, 15, 22));
        _customText = ParseHexColor(def.CustomTheme.Text, Color.FromRgb(242, 245, 251));
        _customAccent = ParseHexColor(def.CustomTheme.Accent, Color.FromRgb(79, 140, 255));
        ThemeManager.SetCustomColors(def.CustomTheme.Base, def.CustomTheme.Canvas, def.CustomTheme.Text, def.CustomTheme.Accent);
        _panelOpacitySlider.Value = def.PanelOpacity;
        _showOsdToggle.IsChecked = def.ShowOsd;
        _selectedOsdPos = def.OsdPosition;
        _selectedOsdOrient = def.OsdOrientation;
        _showBarToggle.IsChecked = def.ShowPersistentBar;
        _autoHideBarToggle.IsChecked = def.AutoHidePersistentBar;
        _barHoverPreviewToggle.IsChecked = def.ShowBarHoverPreview;
        _selectedBarPos = def.PersistentBarPosition;
        _selectedAnimStyle = def.AnimationStyle;
        _animDurationSlider.Value = def.AnimationDurationMs;
        _startupToggle.IsChecked = def.StartWithWindows;
        _saveSessionToggle.IsChecked = def.SaveAndRestoreSession;
        _disconnectedDisabledMonitors.Clear();
        _disconnectedDisabledScratchpadMonitors.Clear();
        foreach (var toggle in _monitorToggles.Values)
            toggle.IsChecked = true;
        foreach (var toggle in _monitorScratchpadToggles.Values)
            toggle.IsChecked = true;
        _scratchpadEnabledToggle.IsChecked = def.Scratchpad.Enabled;
        _selectedScratchpadMode = def.Scratchpad.Mode;
        _scratchpadWindowOpacitySlider.Value = def.Scratchpad.WindowOpacity;
        _scratchpadDimActiveToggle.IsChecked = def.Scratchpad.DimActiveMonitor;
        _scratchpadActiveDimSlider.Value = def.Scratchpad.ActiveMonitorDimOpacity;
        _scratchpadDimOthersToggle.IsChecked = def.Scratchpad.DimOtherMonitors;
        _scratchpadOthersDimSlider.Value = def.Scratchpad.OtherMonitorsDimOpacity;
        _scratchpadBlockBgToggle.IsChecked = def.Scratchpad.BlockBackgroundInteraction;
        _suppressRulesAutoSave = true;
        try { _scratchpadHideFullscreenToggle.IsChecked = def.Scratchpad.HideOnFullscreenApps; }
        finally { _suppressRulesAutoSave = false; }
        _scratchpadShowToastToggle.IsChecked = def.Scratchpad.ShowToast;
        _selectedToastPos = def.Scratchpad.ToastPosition;
        _selectedToastSize = def.Scratchpad.ToastSize;
        _scratchpadToastDurationSlider.Value = def.Scratchpad.ToastDurationMs;
        _scratchpadToastOpacitySlider.Value = def.Scratchpad.ToastOpacity;
        _edgePeekEnabledToggle.IsChecked = def.EdgePeek.Enabled;
        _selectedEdgePeekMode = def.EdgePeek.PreviewMode;
        _edgePeekDelaySlider.Value = def.EdgePeek.HoverDelayMs;
        _edgePeekWidthSlider.Value = def.EdgePeek.PeekWidthPercent;
        _edgePeekTriggerSlider.Value = def.EdgePeek.EdgeTriggerPx;
        _edgePeekHideFullscreenToggle.IsChecked = def.EdgePeek.HideOnFullscreenApps;
        _edgePeekIgnoreSharedToggle.IsChecked = def.EdgePeek.IgnoreSharedMonitorEdges;
        _scratchpadSuppressedProcs.Clear();
        _scratchpadSuppressProcBox.Text = string.Empty;
        RebuildScratchpadSuppressedList();
        _toggleScratchpadBox.Text = def.Keybinds.ToggleScratchpad;
        _moveScratchpadBox.Text = def.Keybinds.MoveToScratchpad;
        SelectComboValue(_switchModCombo, def.Keybinds.SwitchModifier);
        SelectComboValue(_moveModCombo, def.Keybinds.MoveModifier);
        SelectComboValue(_swapModCombo, def.Keybinds.SwapModifier);
        _nextWsBox.Text = def.Keybinds.NextWorkspace;
        _prevWsBox.Text = def.Keybinds.PrevWorkspace;
        _swapNextWsBox.Text = def.Keybinds.SwapNextWorkspace;
        _swapPrevWsBox.Text = def.Keybinds.SwapPrevWorkspace;
        _nextMonBox.Text = def.Keybinds.MoveToNextMonitor;
        _prevMonBox.Text = def.Keybinds.MoveToPrevMonitor;
        _togglePinBox.Text = def.Keybinds.TogglePin;
        _overviewBox.Text = def.Keybinds.Overview;
        _toggleModeBox.Text = def.Keybinds.ToggleMode;
        _restoreAllBox.Text = def.Keybinds.RestoreAll;
        _rulesAutoSaveTimer.Stop();
        _suppressRulesAutoSave = true;
        try
        {
            _defaultRuleSwitchToWorkspace = def.Rules.SwitchToWorkspaceOnOpen;
            _pinnedProcsBox.Text = string.Empty;
            _ignoredProcsBox.Text = string.Empty;
            _workspaceAppRules.Clear();
            CancelEditWorkspaceRule(clearStatus: false);
            SyncWorkspaceRuleDropdown(def.WorkspaceCount, 1);
            RebuildWorkspaceRulesList();
        }
        finally
        {
            _suppressRulesAutoSave = false;
        }
        _checkUpdatesStartupToggle.IsChecked = def.Updates.CheckOnStartup;
        _includePrereleasesToggle.IsChecked = def.Updates.IncludePrereleases;
        _updateRepoBox.Text = def.Updates.Repository;

        _theme = ThemeManager.GetPalette(_selectedTheme);
        ThemeManager.ApplyToApplicationResources(_selectedTheme);
        ApplyWindowBackdrop();
        ApplyThemeInPlace();
        _statusText.Text = "Defaults restored. Click Save & Apply to confirm.";
    }

    private static string FormatEnumName(string raw)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < raw.Length; i++)
        {
            if (i > 0 && char.IsUpper(raw[i]) && !char.IsUpper(raw[i - 1]))
                sb.Append(' ');
            sb.Append(raw[i]);
        }
        return sb.ToString();
    }

    private static List<string> ParseList(string raw) =>
        raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
           .Distinct(StringComparer.OrdinalIgnoreCase)
           .ToList();

    private static ComboBox CreateModifierCombo(string selected)
    {
        var combo = new ComboBox { Width = 175 };
        foreach (var item in ModifierPresets)
            combo.Items.Add(item);

        SelectComboValue(combo, selected);
        return combo;
    }

    private static void SelectComboValue(ComboBox combo, string value)
    {
        if (!string.IsNullOrWhiteSpace(value) && !combo.Items.Contains(value))
            combo.Items.Add(value);
        combo.SelectedItem = value;
    }

    private static TextBox CreateTextBox(string initialValue, string tooltip) => new()
    {
        Text = initialValue,
        Width = 230,
        Height = 32,
        ToolTip = tooltip
    };

    private static TextBox CreateHotkeyBox(string initialValue)
    {
        string previousValue = initialValue;
        var box = new TextBox
        {
            Text = initialValue,
            Width = 175,
            Height = 32,
            IsReadOnly = true,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            FontWeight = FontWeights.SemiBold,
            Cursor = Cursors.Hand,
            ToolTip = "Click and press a key combination (Esc to cancel)"
        };

        box.GotKeyboardFocus += (_, _) =>
        {
            previousValue = box.Text;
            box.Text = "Press keys...";
        };

        box.LostKeyboardFocus += (_, _) =>
        {
            if (box.Text == "Press keys...")
                box.Text = previousValue;
        };

        box.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;

            if (key == Key.Escape)
            {
                box.Text = previousValue;
                Keyboard.ClearFocus();
                return;
            }

            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
                or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
                return;

            var mods = Keyboard.Modifiers;
            if (mods == ModifierKeys.None)
                return;

            previousValue = HotkeyParser.FormatKeyCombo(mods, key);
            box.Text = previousValue;
            Keyboard.ClearFocus();
        };

        return box;
    }

    private static Button CreateRoundedButton(string text, string? iconPath = null)
    {
        var template = new ControlTemplate(typeof(Button));
        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(UiTokens.RadiusControl));
        borderFactory.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        borderFactory.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        borderFactory.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        borderFactory.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });

        var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        contentFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        contentFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(contentFactory);
        template.VisualTree = borderFactory;

        object contentObj = text;
        if (!string.IsNullOrEmpty(iconPath))
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var icon = new WpfPath
            {
                Data = Geometry.Parse(iconPath),
                StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = 13,
                Height = 13,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            icon.SetBinding(WpfShape.StrokeProperty, new System.Windows.Data.Binding("Foreground")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1)
            });
            sp.Children.Add(icon);
            sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            contentObj = sp;
        }

        var btn = new Button
        {
            Content = contentObj,
            Padding = new Thickness(14, 7.5, 14, 7.5),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Cursor = Cursors.Hand,
            BorderThickness = new Thickness(1),
            Template = template
        };

        btn.MouseEnter += (_, _) => btn.Opacity = 0.88;
        btn.MouseLeave += (_, _) => btn.Opacity = 1.0;
        return btn;
    }

    private static void SetRoundedButtonContent(Button btn, string text, string? iconPath = null)
    {
        if (string.IsNullOrEmpty(iconPath))
        {
            btn.Content = text;
            return;
        }

        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var icon = new WpfPath
        {
            Data = Geometry.Parse(iconPath),
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Width = 13,
            Height = 13,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        icon.SetBinding(WpfShape.StrokeProperty, new System.Windows.Data.Binding("Foreground")
        {
            RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1)
        });
        sp.Children.Add(icon);
        sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        btn.Content = sp;
    }

}
