using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Workspaces.Core;

namespace Workspaces.UI;

public sealed class SettingsWindow : Window
{
    private sealed record NavTabInfo(string Key, string Icon, string Title, string Subtitle);

    private static readonly NavTabInfo[] Tabs =
    [
        new("General", "⚙", "General", "Workspace mode, count, startup, and session restore"),
        new("Appearance", "🎨", "Appearance", "Color themes and Windows 11 blur backdrop"),
        new("Animations", "✨", "Animations", "Workspace switch transitions and speed"),
        new("OsdBar", "▣", "OSD & Bar", "Switch indicator placement and persistent monitor bar"),
        new("Monitors", "🖥", "Monitors", "Enable or disable workspaces per display"),
        new("Keybinds", "⌨", "Keybinds", "Customize global hotkeys for switching, moving, and swapping"),
        new("Rules", "📌", "App Rules", "Always-pinned and ignored process lists")
    ];

    private static readonly string[] ModifierPresets =
    [
        "Alt",
        "Ctrl+Alt",
        "Alt+Shift",
        "Ctrl+Shift",
        "Ctrl+Alt+Shift"
    ];

    private readonly ConfigManager _configManager;
    private readonly MonitorManager _monitors;
    private readonly Func<AppConfig, List<string>> _onSaveAndApply;

    private AppTheme _selectedTheme;
    private WindowBackdrop _selectedBackdrop;
    private ThemePalette _theme;
    private bool _backdropActive;
    private string _activeTabKey = "General";

    // Shell elements for in-place re-theming
    private readonly Border _sidebarBorder;
    private readonly Border _contentHostBorder;
    private readonly Border _footerBar;
    private readonly TextBlock _brandTitle;
    private readonly TextBlock _brandVersion;
    private readonly TextBlock _pageTitle;
    private readonly TextBlock _pageSubtitle;
    private readonly ContentPresenter _pagePresenter;
    private readonly TextBlock _statusText;
    private readonly Button _saveButton;
    private readonly List<Button> _secondaryButtons = [];

    private readonly Dictionary<string, (Border Container, Border Indicator, TextBlock Icon, TextBlock Label)> _navButtons = [];
    private readonly Dictionary<string, UIElement> _pages = [];

    // Setting card elements for in-place theming
    private readonly List<Border> _settingCards = [];
    private readonly List<TextBlock> _primaryLabels = [];
    private readonly List<TextBlock> _secondaryLabels = [];
    private readonly List<ToggleButton> _toggleSwitches = [];
    private readonly Dictionary<AppTheme, Border> _themeSwatches = [];

    // Controls
    private readonly ComboBox _modeCombo;
    private readonly ComboBox _targetCombo;
    private readonly ComboBox _countCombo;
    private readonly ToggleButton _wrapAroundToggle;
    private readonly ToggleButton _startupToggle;
    private readonly ToggleButton _saveSessionToggle;

    private readonly ComboBox _backdropCombo;

    private readonly ComboBox _animStyleCombo;
    private readonly ComboBox _animDurationCombo;

    private readonly ToggleButton _showOsdToggle;
    private readonly ComboBox _osdPosCombo;
    private readonly ComboBox _osdOrientCombo;
    private readonly ToggleButton _showBarToggle;
    private readonly ToggleButton _autoHideBarToggle;
    private readonly ComboBox _barPosCombo;

    private readonly Dictionary<string, ToggleButton> _monitorToggles = [];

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

    public SettingsWindow(ConfigManager configManager, MonitorManager monitors, Func<AppConfig, List<string>> onSaveAndApply)
    {
        _configManager = configManager;
        _monitors = monitors;
        _onSaveAndApply = onSaveAndApply;

        _monitors.Refresh();
        var cfg = configManager.Current;
        _selectedTheme = cfg.Theme;
        _selectedBackdrop = cfg.Backdrop;
        _theme = ThemeManager.GetPalette(_selectedTheme);

        Title = "Workspaces — Settings";
        Width = 860;
        Height = 620;
        MinWidth = 720;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI Variable, Segoe UI");

        TrySetWindowIcon();

        // Initialize all controls
        _modeCombo = CreateCombo(["Independent", "Global"], cfg.Mode.ToString());
        _targetCombo = CreateCombo(["Cursor", "FocusedWindow"], cfg.TargetMode.ToString());
        _countCombo = CreateCombo(["2", "3", "4", "5", "6", "7", "8", "9"], cfg.WorkspaceCount.ToString());
        _wrapAroundToggle = CreateToggleSwitch(cfg.WrapAround);
        _startupToggle = CreateToggleSwitch(StartupManager.IsEnabled() || cfg.StartWithWindows);
        _saveSessionToggle = CreateToggleSwitch(cfg.SaveAndRestoreSession);

        _backdropCombo = CreateCombo(Enum.GetNames<WindowBackdrop>(), cfg.Backdrop.ToString());

        _animStyleCombo = CreateCombo(Enum.GetNames<SwitchAnimationStyle>(), cfg.AnimationStyle.ToString());
        _animDurationCombo = CreateCombo(["80", "120", "160", "180", "240", "320", "450"], cfg.AnimationDurationMs.ToString(), editable: true);

        _showOsdToggle = CreateToggleSwitch(cfg.ShowOsd);
        _osdPosCombo = CreateCombo(Enum.GetNames<OsdPosition>(), cfg.OsdPosition.ToString());
        _osdOrientCombo = CreateCombo(Enum.GetNames<OsdOrientation>(), cfg.OsdOrientation.ToString());
        _showBarToggle = CreateToggleSwitch(cfg.ShowPersistentBar);
        _autoHideBarToggle = CreateToggleSwitch(cfg.AutoHidePersistentBar);
        _barPosCombo = CreateCombo(["Bottom", "Top"], cfg.PersistentBarPosition.ToString());

        var disabledSet = new HashSet<string>(cfg.DisabledMonitors, StringComparer.OrdinalIgnoreCase);
        foreach (var m in _monitors.Monitors)
            _monitorToggles[m.DeviceName] = CreateToggleSwitch(!disabledSet.Contains(m.DeviceName));

        _switchModCombo = CreateCombo(ModifierPresets, cfg.Keybinds.SwitchModifier, editable: true);
        _moveModCombo = CreateCombo(ModifierPresets, cfg.Keybinds.MoveModifier, editable: true);
        _swapModCombo = CreateCombo(ModifierPresets, cfg.Keybinds.SwapModifier, editable: true);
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

        // Shell containers
        _brandTitle = new TextBlock { Text = "Workspaces", FontSize = 16, FontWeight = FontWeights.SemiBold };
        _brandVersion = new TextBlock { Text = "v1.3", FontSize = 11, Margin = new Thickness(0, 1, 0, 0) };

        _pageTitle = new TextBlock { FontSize = 24, FontWeight = FontWeights.SemiBold };
        _pageSubtitle = new TextBlock { FontSize = 12.5, Margin = new Thickness(0, 3, 0, 16) };
        _pagePresenter = new ContentPresenter();

        _statusText = new TextBlock
        {
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        _saveButton = CreateRoundedButton("Save & Apply");
        _saveButton.Click += (_, _) => SaveAndApply();

        _sidebarBorder = new Border { Width = 216, BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(12, 16, 12, 14) };
        _contentHostBorder = new Border { Padding = new Thickness(28, 22, 28, 16) };
        _footerBar = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(22, 11, 22, 12) };

        BuildPages();
        Content = BuildShell();
        SelectTab("General", animate: false);
        ApplyThemeInPlace();

        SourceInitialized += (_, _) =>
        {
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

    private void ApplyWindowBackdrop()
    {
        _backdropActive = false;
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            int dark = _selectedTheme == AppTheme.Light ? 0 : 1;
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

            int corner = NativeMethods.DWMWCP_ROUND;
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

            int backdropType = _selectedBackdrop switch
            {
                WindowBackdrop.Acrylic => NativeMethods.DWMSBT_TRANSIENTWINDOW,
                WindowBackdrop.Mica => NativeMethods.DWMSBT_MAINWINDOW,
                WindowBackdrop.MicaAlt => NativeMethods.DWMSBT_TABBEDWINDOW,
                _ => NativeMethods.DWMSBT_NONE
            };

            if (backdropType != NativeMethods.DWMSBT_NONE)
            {
                var margins = new NativeMethods.MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
                NativeMethods.DwmExtendFrameIntoClientArea(hwnd, ref margins);

                int hr = NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE, ref backdropType, sizeof(int));
                if (hr == 0)
                {
                    if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
                        target.BackgroundColor = Colors.Transparent;
                    _backdropActive = true;
                }
            }
            else
            {
                NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE, ref backdropType, sizeof(int));
                var margins = new NativeMethods.MARGINS { cxLeftWidth = 0, cxRightWidth = 0, cyTopHeight = 0, cyBottomHeight = 0 };
                NativeMethods.DwmExtendFrameIntoClientArea(hwnd, ref margins);
            }
        }
        catch
        {
            _backdropActive = false;
        }
    }

    private UIElement BuildShell()
    {
        // Sidebar header
        var brandRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(8, 2, 8, 18),
            VerticalAlignment = VerticalAlignment.Center
        };

        try
        {
            brandRow.Children.Add(new Image
            {
                Source = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/app.ico")),
                Width = 28,
                Height = 28,
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        catch { }

        var brandText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        brandText.Children.Add(_brandTitle);
        brandText.Children.Add(_brandVersion);
        brandRow.Children.Add(brandText);

        var navStack = new StackPanel();
        navStack.Children.Add(brandRow);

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

            var iconTxt = new TextBlock
            {
                Text = tab.Icon,
                FontSize = 14,
                Width = 22,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };

            var labelTxt = new TextBlock
            {
                Text = tab.Title,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center
            };

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(indicator);
            row.Children.Add(iconTxt);
            row.Children.Add(labelTxt);

            var navItem = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(6, 9, 10, 9),
                Margin = new Thickness(0, 0, 0, 3),
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                Child = row
            };

            navItem.MouseEnter += (_, _) =>
            {
                if (_activeTabKey != key)
                    navItem.Background = ThemePalette.Brush(WithAlpha(_theme.TextPrimary, 16));
            };
            navItem.MouseLeave += (_, _) =>
            {
                if (_activeTabKey != key)
                    navItem.Background = Brushes.Transparent;
            };
            navItem.MouseLeftButtonUp += (_, _) => SelectTab(key, animate: true);

            _navButtons[key] = (navItem, indicator, iconTxt, labelTxt);
            navStack.Children.Add(navItem);
        }

        _sidebarBorder.Child = navStack;

        // Right page container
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
            Content = _pagePresenter
        };
        rightStack.Children.Add(scroller);
        _contentHostBorder.Child = rightStack;

        // Footer
        var footerGrid = new Grid();
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(_statusText, 0);
        footerGrid.Children.Add(_statusText);

        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        var openConfigBtn = CreateRoundedButton("Open config.json");
        openConfigBtn.Margin = new Thickness(10, 0, 8, 0);
        openConfigBtn.Click += (_, _) =>
        {
            Process.Start(new ProcessStartInfo { FileName = _configManager.ConfigPath, UseShellExecute = true });
        };
        _secondaryButtons.Add(openConfigBtn);

        var resetBtn = CreateRoundedButton("Reset Defaults");
        resetBtn.Margin = new Thickness(0, 0, 8, 0);
        resetBtn.Click += (_, _) => ResetDefaults();
        _secondaryButtons.Add(resetBtn);

        btns.Children.Add(openConfigBtn);
        btns.Children.Add(resetBtn);
        btns.Children.Add(_saveButton);
        Grid.SetColumn(btns, 1);
        footerGrid.Children.Add(btns);
        _footerBar.Child = footerGrid;

        // Main layout grid
        var mainGrid = new Grid();
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        Grid.SetRow(_sidebarBorder, 0);
        Grid.SetColumn(_sidebarBorder, 0);
        Grid.SetRow(_contentHostBorder, 0);
        Grid.SetColumn(_contentHostBorder, 1);
        Grid.SetRow(_footerBar, 1);
        Grid.SetColumn(_footerBar, 0);
        Grid.SetColumnSpan(_footerBar, 2);

        mainGrid.Children.Add(_sidebarBorder);
        mainGrid.Children.Add(_contentHostBorder);
        mainGrid.Children.Add(_footerBar);
        return mainGrid;
    }

    private void BuildPages()
    {
        // 1. General
        var general = new StackPanel();
        general.Children.Add(CreateSettingCard("Workspace Mode", "Independent tracks each monitor separately; Global syncs all monitors.", _modeCombo));
        general.Children.Add(CreateSettingCard("Active Monitor Target", "Choose whether hotkeys target the monitor under your cursor or the focused window.", _targetCombo));
        general.Children.Add(CreateSettingCard("Workspaces per Monitor", "Number of virtual workspaces available on each enabled display (2–9).", _countCombo));
        general.Children.Add(CreateSettingCard("Wrap Around Navigation", "Loop from the last workspace back to 1 when cycling Next / Previous.", _wrapAroundToggle));
        general.Children.Add(CreateSettingCard("Start with Windows", "Launch Workspaces automatically when you sign in.", _startupToggle));
        general.Children.Add(CreateSettingCard("Save & Restore Session", "Remember app-to-workspace assignments in session.json and restore on startup.", _saveSessionToggle));
        _pages["General"] = general;

        // 2. Appearance
        var appearance = new StackPanel();
        appearance.Children.Add(CreateSettingCard("Window Backdrop Blur", "Windows 11 translucent Acrylic blur, Mica tint, or Solid background.", _backdropCombo));

        var swatchGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 6, 0, 4) };
        foreach (var themeEnum in Enum.GetValues<AppTheme>())
        {
            var t = themeEnum;
            var pal = ThemeManager.GetPalette(t);

            var previewBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            previewBar.Children.Add(new Border { Width = 20, Height = 12, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 4, 0), Background = ThemePalette.Brush(pal.Accent) });
            previewBar.Children.Add(new Border { Width = 14, Height = 12, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 4, 0), Background = ThemePalette.Brush(pal.CardBg), BorderBrush = ThemePalette.Brush(pal.SurfaceBorder), BorderThickness = new Thickness(1) });
            previewBar.Children.Add(new Border { Width = 14, Height = 12, CornerRadius = new CornerRadius(3), Background = ThemePalette.Brush(pal.PinnedBorder) });

            var swatchStack = new StackPanel();
            swatchStack.Children.Add(previewBar);
            swatchStack.Children.Add(new TextBlock
            {
                Text = FormatEnumName(t.ToString()),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemePalette.Brush(pal.TextPrimary),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var swatchCard = new Border
            {
                Margin = new Thickness(4),
                Padding = new Thickness(10, 9, 10, 9),
                CornerRadius = new CornerRadius(8),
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
                ApplyWindowBackdrop();
                ApplyThemeInPlace();
                _statusText.Text = $"Previewing {FormatEnumName(t.ToString())}. Click Save & Apply to keep.";
            };

            _themeSwatches[t] = swatchCard;
            swatchGrid.Children.Add(swatchCard);
        }

        var themeBlock = new StackPanel();
        var themeTitle = new TextBlock { Text = "Color Theme", FontSize = 13.5, FontWeight = FontWeights.SemiBold };
        var themeDesc = new TextBlock { Text = "Click any theme to preview immediately across Settings.", FontSize = 11.5, Margin = new Thickness(0, 2, 0, 8) };
        _primaryLabels.Add(themeTitle);
        _secondaryLabels.Add(themeDesc);
        themeBlock.Children.Add(themeTitle);
        themeBlock.Children.Add(themeDesc);
        themeBlock.Children.Add(swatchGrid);

        var themeContainer = new Border
        {
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 13, 16, 13),
            Margin = new Thickness(0, 0, 0, 10),
            Child = themeBlock
        };
        _settingCards.Add(themeContainer);
        appearance.Children.Add(themeContainer);
        _pages["Appearance"] = appearance;

        // 3. Animations
        var animations = new StackPanel();
        animations.Children.Add(CreateSettingCard("Switch Animation Style", "Slide (horizontal), SlideVertical (up/down), SlideAuto (matches orientation), Zoom, SlideZoom, Fade, or None.", _animStyleCombo));
        animations.Children.Add(CreateSettingCard("Animation Duration (ms)", "Transition length between 60 ms and 600 ms (160–200 ms recommended).", _animDurationCombo));
        _pages["Animations"] = animations;

        // 4. OSD & Bar
        var osdBar = new StackPanel();
        osdBar.Children.Add(CreateSettingCard("Show Switch Indicator (OSD)", "Display a temporary click-through pill showing the active workspace on switch.", _showOsdToggle));
        osdBar.Children.Add(CreateSettingCard("OSD Position", "Where the switch indicator appears on the monitor.", _osdPosCombo));
        osdBar.Children.Add(CreateSettingCard("OSD Orientation", "Auto switches to vertical pills on Left/Right edges and horizontal on Top/Bottom.", _osdOrientCombo));
        osdBar.Children.Add(CreateSettingCard("Persistent Workspace Bar", "Show a compact, clickable workspace bar on every enabled monitor.", _showBarToggle));
        osdBar.Children.Add(CreateSettingCard("Auto-Hide Persistent Bar", "Hide the bar automatically and slide it into view when your cursor hovers the edge.", _autoHideBarToggle));
        osdBar.Children.Add(CreateSettingCard("Persistent Bar Position", "Dock the persistent bar at the Top or Bottom edge of each monitor.", _barPosCombo));
        _pages["OsdBar"] = osdBar;

        // 5. Monitors
        var monitorsPage = new StackPanel();
        for (int i = 0; i < _monitors.Monitors.Count; i++)
        {
            var m = _monitors.Monitors[i];
            string primaryTag = m.IsPrimary ? "  •  Primary" : "";
            string orientation = m.Bounds.Height > m.Bounds.Width ? "Portrait" : "Landscape";
            string title = $"Monitor {i + 1}{primaryTag}";
            string desc = $"{m.Bounds.Width} × {m.Bounds.Height}  •  {orientation}  •  {(int)Math.Round(m.DpiScale * 100)}% scale  •  {m.DeviceName}";
            monitorsPage.Children.Add(CreateSettingCard(title, desc, _monitorToggles[m.DeviceName]));
        }
        _pages["Monitors"] = monitorsPage;

        // 6. Keybinds
        var keybinds = new StackPanel();
        keybinds.Children.Add(CreateSettingCard("Switch Workspace (+ 1..N)", "Modifier combo paired with number keys 1–9.", _switchModCombo));
        keybinds.Children.Add(CreateSettingCard("Move Window (+ 1..N)", "Move the focused window to workspace 1–9.", _moveModCombo));
        keybinds.Children.Add(CreateSettingCard("Swap Workspace (+ 1..N)", "Swap all windows between the current workspace and 1–9.", _swapModCombo));
        keybinds.Children.Add(CreateSettingCard("Next Workspace", "Cycle forward to the next workspace.", _nextWsBox));
        keybinds.Children.Add(CreateSettingCard("Previous Workspace", "Cycle backward to the previous workspace.", _prevWsBox));
        keybinds.Children.Add(CreateSettingCard("Swap with Next Workspace", "Shift/swap the entire active workspace one slot forward.", _swapNextWsBox));
        keybinds.Children.Add(CreateSettingCard("Swap with Previous Workspace", "Shift/swap the entire active workspace one slot backward.", _swapPrevWsBox));
        keybinds.Children.Add(CreateSettingCard("Move Window to Next Monitor", "Send the focused window to the next display.", _nextMonBox));
        keybinds.Children.Add(CreateSettingCard("Move Window to Previous Monitor", "Send the focused window to the previous display.", _prevMonBox));
        keybinds.Children.Add(CreateSettingCard("Pin / Unpin Active Window", "Keep the focused window visible across all workspaces.", _togglePinBox));
        keybinds.Children.Add(CreateSettingCard("Workspace Overview", "Open the visual workspace layout overview.", _overviewBox));
        keybinds.Children.Add(CreateSettingCard("Toggle Independent / Global", "Switch between per-monitor and global workspaces.", _toggleModeBox));
        keybinds.Children.Add(CreateSettingCard("Restore All Windows", "Emergency failsafe to unhide all managed windows.", _restoreAllBox));
        _pages["Keybinds"] = keybinds;

        // 7. App Rules
        var rules = new StackPanel();
        rules.Children.Add(CreateSettingCard("Always Pinned Processes", "Apps that stay visible on every workspace (comma-separated, e.g. Spotify, Discord).", _pinnedProcsBox));
        rules.Children.Add(CreateSettingCard("Ignored Processes", "Apps completely ignored by Workspaces (comma-separated, e.g. Taskmgr, ShareX).", _ignoredProcsBox));
        _pages["Rules"] = rules;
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
            _pagePresenter.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1.0, TimeSpan.FromMilliseconds(140)));
        }
    }

    private void UpdateNavHighlights()
    {
        var accentBrush = ThemePalette.Brush(_theme.Accent);
        var primaryBrush = ThemePalette.Brush(_theme.TextPrimary);
        var secondaryBrush = ThemePalette.Brush(_theme.TextSecondary);
        var activeBg = ThemePalette.Brush(WithAlpha(_theme.Accent, 34));

        foreach (var (key, parts) in _navButtons)
        {
            bool active = key == _activeTabKey;
            parts.Indicator.Background = accentBrush;
            parts.Indicator.Visibility = active ? Visibility.Visible : Visibility.Hidden;
            parts.Container.Background = active ? activeBg : Brushes.Transparent;
            parts.Icon.Foreground = active ? accentBrush : secondaryBrush;
            parts.Label.Foreground = active ? primaryBrush : secondaryBrush;
            parts.Label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    private void ApplyThemeInPlace()
    {
        var primaryBrush = ThemePalette.Brush(_theme.TextPrimary);
        var secondaryBrush = ThemePalette.Brush(_theme.TextSecondary);
        var accentBrush = ThemePalette.Brush(_theme.Accent);
        var accentTextBrush = ThemePalette.Brush(_theme.AccentText);
        var surfaceBorder = ThemePalette.Brush(WithAlpha(_theme.SurfaceBorder, 105));
        var ctrlBg = ThemePalette.Brush(_theme.ControlBg);
        var ctrlBorder = ThemePalette.Brush(_theme.ControlBorder);
        var secBtnBg = ThemePalette.Brush(_theme.SecondaryButtonBg);

        // When native Windows 11 Acrylic/Mica blur is active, use translucent tints so the desktop blur shines through
        if (_backdropActive)
        {
            byte baseAlpha = _selectedBackdrop == WindowBackdrop.Acrylic ? (byte)155 : (byte)185;
            Background = ThemePalette.Brush(WithAlpha(_theme.WindowBg, baseAlpha));
            _sidebarBorder.Background = ThemePalette.Brush(WithAlpha(_theme.SurfaceBg, 115));
            _footerBar.Background = ThemePalette.Brush(WithAlpha(_theme.SurfaceBg, 130));
        }
        else
        {
            Background = ThemePalette.Brush(_theme.WindowBg);
            _sidebarBorder.Background = ThemePalette.Brush(_theme.SurfaceBg);
            _footerBar.Background = ThemePalette.Brush(_theme.SurfaceBg);
        }

        Foreground = primaryBrush;
        _sidebarBorder.BorderBrush = surfaceBorder;
        _footerBar.BorderBrush = surfaceBorder;
        _brandTitle.Foreground = primaryBrush;
        _brandVersion.Foreground = secondaryBrush;
        _pageTitle.Foreground = primaryBrush;
        _pageSubtitle.Foreground = secondaryBrush;
        _statusText.Foreground = secondaryBrush;

        var cardFill = ThemePalette.Brush(_backdropActive ? WithAlpha(_theme.CardBg, 175) : _theme.CardBg);
        foreach (var card in _settingCards)
        {
            card.Background = cardFill;
            card.BorderBrush = surfaceBorder;
        }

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

        foreach (var (t, card) in _themeSwatches)
        {
            bool selected = t == _selectedTheme;
            var pal = ThemeManager.GetPalette(t);
            card.BorderBrush = ThemePalette.Brush(selected ? _theme.Accent : pal.SurfaceBorder);
            card.BorderThickness = new Thickness(selected ? 2.5 : 1);
        }

        foreach (var box in new[]
        {
            _nextWsBox, _prevWsBox, _swapNextWsBox, _swapPrevWsBox,
            _nextMonBox, _prevMonBox, _togglePinBox, _overviewBox,
            _toggleModeBox, _restoreAllBox, _pinnedProcsBox, _ignoredProcsBox
        })
        {
            box.Background = ctrlBg;
            box.Foreground = primaryBrush;
            box.CaretBrush = primaryBrush;
            box.BorderBrush = ctrlBorder;
        }

        foreach (var btn in _secondaryButtons)
        {
            btn.Foreground = primaryBrush;
            btn.Background = secBtnBg;
            btn.BorderBrush = surfaceBorder;
        }

        _saveButton.Foreground = accentTextBrush;
        _saveButton.Background = accentBrush;
        _saveButton.BorderBrush = accentBrush;

        UpdateNavHighlights();
    }

    private Border CreateSettingCard(string title, string description, UIElement control)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var textStack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 18, 0)
        };

        var titleTxt = new TextBlock
        {
            Text = title,
            FontSize = 13.5,
            FontWeight = FontWeights.Medium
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

        if (control is FrameworkElement fe)
            fe.VerticalAlignment = VerticalAlignment.Center;

        Grid.SetColumn(textStack, 0);
        Grid.SetColumn(control, 1);
        grid.Children.Add(textStack);
        grid.Children.Add(control);

        var card = new Border
        {
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 12, 16, 12),
            Margin = new Thickness(0, 0, 0, 8),
            Child = grid
        };
        _settingCards.Add(card);
        return card;
    }

    private ToggleButton CreateToggleSwitch(bool isChecked)
    {
        var template = new ControlTemplate(typeof(ToggleButton));

        var trackFactory = new FrameworkElementFactory(typeof(Border), "Track");
        trackFactory.SetValue(WidthProperty, 44.0);
        trackFactory.SetValue(HeightProperty, 22.0);
        trackFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
        trackFactory.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        trackFactory.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(45, 160, 170, 190)));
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
        thumbFactory.SetValue(MarginProperty, new Thickness(2.5, 0, 2.5, 0));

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
        var disabledMonitors = _monitorToggles
            .Where(kv => kv.Value.IsChecked != true)
            .Select(kv => kv.Key)
            .ToList();

        _selectedBackdrop = Enum.TryParse<WindowBackdrop>(_backdropCombo.SelectedItem?.ToString(), out var bd)
            ? bd
            : WindowBackdrop.Acrylic;

        var updated = new AppConfig
        {
            Mode = Enum.TryParse<WorkspaceMode>(_modeCombo.SelectedItem?.ToString(), out var m) ? m : WorkspaceMode.Independent,
            TargetMode = Enum.TryParse<MonitorTargetMode>(_targetCombo.SelectedItem?.ToString(), out var t) ? t : MonitorTargetMode.Cursor,
            WorkspaceCount = int.TryParse(_countCombo.SelectedItem?.ToString(), out var c) ? c : 4,
            WrapAround = _wrapAroundToggle.IsChecked ?? true,
            Theme = _selectedTheme,
            Backdrop = _selectedBackdrop,
            ShowOsd = _showOsdToggle.IsChecked ?? true,
            OsdPosition = Enum.TryParse<OsdPosition>(_osdPosCombo.SelectedItem?.ToString(), out var op) ? op : OsdPosition.Bottom,
            OsdOrientation = Enum.TryParse<OsdOrientation>(_osdOrientCombo.SelectedItem?.ToString(), out var oo) ? oo : OsdOrientation.Auto,
            ShowPersistentBar = _showBarToggle.IsChecked ?? false,
            AutoHidePersistentBar = _autoHideBarToggle.IsChecked ?? false,
            PersistentBarPosition = Enum.TryParse<BarPosition>(_barPosCombo.SelectedItem?.ToString(), out var bp) ? bp : BarPosition.Bottom,
            AnimationStyle = Enum.TryParse<SwitchAnimationStyle>(_animStyleCombo.SelectedItem?.ToString(), out var anim) ? anim : SwitchAnimationStyle.Slide,
            AnimationDurationMs = int.TryParse(_animDurationCombo.Text.Trim(), out var dur) ? dur : 180,
            StartWithWindows = _startupToggle.IsChecked ?? false,
            SaveAndRestoreSession = _saveSessionToggle.IsChecked ?? true,
            DisabledMonitors = disabledMonitors,
            Keybinds = new KeybindConfig
            {
                SwitchModifier = _switchModCombo.Text.Trim(),
                MoveModifier = _moveModCombo.Text.Trim(),
                SwapModifier = _swapModCombo.Text.Trim(),
                NextWorkspace = _nextWsBox.Text.Trim(),
                PrevWorkspace = _prevWsBox.Text.Trim(),
                SwapNextWorkspace = _swapNextWsBox.Text.Trim(),
                SwapPrevWorkspace = _swapPrevWsBox.Text.Trim(),
                MoveToNextMonitor = _nextMonBox.Text.Trim(),
                MoveToPrevMonitor = _prevMonBox.Text.Trim(),
                TogglePin = _togglePinBox.Text.Trim(),
                Overview = _overviewBox.Text.Trim(),
                ToggleMode = _toggleModeBox.Text.Trim(),
                RestoreAll = _restoreAllBox.Text.Trim()
            },
            Rules = new WindowRulesConfig
            {
                PinnedProcesses = ParseList(_pinnedProcsBox.Text),
                IgnoredProcesses = ParseList(_ignoredProcsBox.Text)
            }
        };

        StartupManager.SetEnabled(updated.StartWithWindows);

        var warnings = _onSaveAndApply(updated);

        _theme = ThemeManager.GetPalette(_selectedTheme);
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
        _modeCombo.SelectedItem = def.Mode.ToString();
        _targetCombo.SelectedItem = def.TargetMode.ToString();
        _countCombo.SelectedItem = def.WorkspaceCount.ToString();
        _wrapAroundToggle.IsChecked = def.WrapAround;
        _selectedTheme = def.Theme;
        _selectedBackdrop = def.Backdrop;
        _backdropCombo.SelectedItem = def.Backdrop.ToString();
        _showOsdToggle.IsChecked = def.ShowOsd;
        _osdPosCombo.SelectedItem = def.OsdPosition.ToString();
        _osdOrientCombo.SelectedItem = def.OsdOrientation.ToString();
        _showBarToggle.IsChecked = def.ShowPersistentBar;
        _autoHideBarToggle.IsChecked = def.AutoHidePersistentBar;
        _barPosCombo.SelectedItem = def.PersistentBarPosition.ToString();
        _animStyleCombo.SelectedItem = def.AnimationStyle.ToString();
        _animDurationCombo.Text = def.AnimationDurationMs.ToString();
        _startupToggle.IsChecked = def.StartWithWindows;
        _saveSessionToggle.IsChecked = def.SaveAndRestoreSession;
        foreach (var toggle in _monitorToggles.Values)
            toggle.IsChecked = true;
        _switchModCombo.Text = def.Keybinds.SwitchModifier;
        _moveModCombo.Text = def.Keybinds.MoveModifier;
        _swapModCombo.Text = def.Keybinds.SwapModifier;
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
        _pinnedProcsBox.Text = string.Empty;
        _ignoredProcsBox.Text = string.Empty;

        _theme = ThemeManager.GetPalette(_selectedTheme);
        ApplyWindowBackdrop();
        ApplyThemeInPlace();
        _statusText.Text = "Defaults restored. Click Save & Apply to confirm.";
    }

    private static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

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

    private static ComboBox CreateCombo(IEnumerable<string> items, string selected, bool editable = false)
    {
        var combo = new ComboBox
        {
            IsEditable = editable,
            Width = 175,
            Height = 30,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        foreach (var item in items)
            combo.Items.Add(item);

        if (editable)
            combo.Text = selected;
        else
            combo.SelectedItem = selected;

        return combo;
    }

    private static TextBox CreateTextBox(string initialValue, string tooltip) => new()
    {
        Text = initialValue,
        Width = 220,
        Height = 30,
        VerticalContentAlignment = VerticalAlignment.Center,
        Padding = new Thickness(9, 0, 9, 0),
        ToolTip = tooltip
    };

    private static TextBox CreateHotkeyBox(string initialValue)
    {
        var box = new TextBox
        {
            Text = initialValue,
            Width = 175,
            Height = 30,
            IsReadOnly = true,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            FontWeight = FontWeights.Medium,
            Padding = new Thickness(8, 0, 8, 0),
            Cursor = Cursors.Hand,
            ToolTip = "Click and press a key combination"
        };

        box.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;

            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
                or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
                return;

            var mods = Keyboard.Modifiers;
            if (mods == ModifierKeys.None)
                return;

            box.Text = HotkeyParser.FormatKeyCombo(mods, key);
        };

        return box;
    }

    private static Button CreateRoundedButton(string text)
    {
        var template = new ControlTemplate(typeof(Button));
        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        borderFactory.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        borderFactory.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        borderFactory.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        borderFactory.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });

        var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        contentFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        contentFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(contentFactory);
        template.VisualTree = borderFactory;

        var btn = new Button
        {
            Content = text,
            Padding = new Thickness(14, 7, 14, 7),
            FontSize = 12.5,
            FontWeight = FontWeights.Medium,
            Cursor = Cursors.Hand,
            BorderThickness = new Thickness(1),
            Template = template
        };

        btn.MouseEnter += (_, _) => btn.Opacity = 0.88;
        btn.MouseLeave += (_, _) => btn.Opacity = 1.0;
        return btn;
    }
}
