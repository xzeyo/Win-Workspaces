using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Workspaces.Core;

namespace Workspaces.UI;

public sealed class SettingsWindow : Window
{
    private readonly ConfigManager _configManager;
    private readonly MonitorManager _monitors;
    private readonly Func<AppConfig, List<string>> _onSaveAndApply;
    private ThemePalette _theme;

    private readonly TextBlock _titleBlock;
    private readonly List<TextBlock> _sectionHeaders = [];
    private readonly List<TextBlock> _rowLabels = [];
    private readonly List<Button> _secondaryButtons = [];
    private readonly Button _saveButton;

    private readonly ComboBox _modeCombo;
    private readonly ComboBox _targetCombo;
    private readonly ComboBox _countCombo;
    private readonly CheckBox _wrapAroundCheck;
    private readonly CheckBox _startupCheck;
    private readonly CheckBox _saveSessionCheck;

    private readonly ComboBox _themeCombo;
    private readonly ComboBox _animStyleCombo;
    private readonly ComboBox _animDurationCombo;
    private readonly CheckBox _showOsdCheck;
    private readonly ComboBox _osdPosCombo;
    private readonly ComboBox _osdOrientCombo;
    private readonly CheckBox _showBarCheck;
    private readonly ComboBox _barPosCombo;

    private readonly Dictionary<string, CheckBox> _monitorChecks = [];

    private readonly ComboBox _switchModCombo;
    private readonly ComboBox _moveModCombo;
    private readonly TextBox _nextWsBox;
    private readonly TextBox _prevWsBox;
    private readonly TextBox _nextMonBox;
    private readonly TextBox _prevMonBox;
    private readonly TextBox _togglePinBox;
    private readonly TextBox _overviewBox;
    private readonly TextBox _toggleModeBox;
    private readonly TextBox _restoreAllBox;

    private readonly TextBox _pinnedProcsBox;
    private readonly TextBox _ignoredProcsBox;
    private readonly TextBlock _statusText;

    private static readonly string[] ModifierPresets =
    [
        "Alt",
        "Ctrl+Alt",
        "Alt+Shift",
        "Ctrl+Shift",
        "Ctrl+Alt+Shift"
    ];

    public SettingsWindow(ConfigManager configManager, MonitorManager monitors, Func<AppConfig, List<string>> onSaveAndApply)
    {
        _configManager = configManager;
        _monitors = monitors;
        _onSaveAndApply = onSaveAndApply;

        _monitors.Refresh();
        var cfg = configManager.Current;
        _theme = ThemeManager.GetPalette(cfg.Theme);

        Title = "Workspaces Settings";
        Width = 510;
        MaxHeight = 760;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _titleBlock = new TextBlock
        {
            Text = "Workspaces Settings",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 12)
        };

        _modeCombo = CreateCombo(["Independent", "Global"], cfg.Mode.ToString());
        _targetCombo = CreateCombo(["Cursor", "FocusedWindow"], cfg.TargetMode.ToString());
        _countCombo = CreateCombo(["2", "3", "4", "5", "6", "7", "8", "9"], cfg.WorkspaceCount.ToString());

        _wrapAroundCheck = CreateCheck("Wrap around when cycling Next / Previous workspace", cfg.WrapAround);
        _startupCheck = CreateCheck("Start automatically with Windows", StartupManager.IsEnabled() || cfg.StartWithWindows);
        _saveSessionCheck = CreateCheck("Save & restore workspace apps on startup", cfg.SaveAndRestoreSession);

        _themeCombo = CreateCombo(Enum.GetNames<AppTheme>(), cfg.Theme.ToString());
        _animStyleCombo = CreateCombo(["None", "Fade", "Slide"], cfg.AnimationStyle.ToString());
        _animDurationCombo = CreateCombo(["100", "140", "180", "240", "320"], cfg.AnimationDurationMs.ToString(), editable: true);
        _showOsdCheck = CreateCheck("Show fade-out workspace indicator (OSD) on switch", cfg.ShowOsd);
        _osdPosCombo = CreateCombo(Enum.GetNames<OsdPosition>(), cfg.OsdPosition.ToString());
        _osdOrientCombo = CreateCombo(Enum.GetNames<OsdOrientation>(), cfg.OsdOrientation.ToString());
        _showBarCheck = CreateCheck("Show persistent clickable workspace bar per monitor", cfg.ShowPersistentBar);
        _barPosCombo = CreateCombo(["Bottom", "Top"], cfg.PersistentBarPosition.ToString());

        var disabledSet = new HashSet<string>(cfg.DisabledMonitors, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < _monitors.Monitors.Count; i++)
        {
            var m = _monitors.Monitors[i];
            string primaryTag = m.IsPrimary ? " [Primary]" : "";
            string orientation = m.Bounds.Height > m.Bounds.Width ? "Portrait" : "Landscape";
            string label = $"Monitor {i + 1}{primaryTag} ({m.Bounds.Width}x{m.Bounds.Height}, {orientation})";
            _monitorChecks[m.DeviceName] = CreateCheck(label, !disabledSet.Contains(m.DeviceName));
        }

        _switchModCombo = CreateCombo(ModifierPresets, cfg.Keybinds.SwitchModifier, editable: true);
        _moveModCombo = CreateCombo(ModifierPresets, cfg.Keybinds.MoveModifier, editable: true);

        _nextWsBox = CreateHotkeyBox(cfg.Keybinds.NextWorkspace);
        _prevWsBox = CreateHotkeyBox(cfg.Keybinds.PrevWorkspace);
        _nextMonBox = CreateHotkeyBox(cfg.Keybinds.MoveToNextMonitor);
        _prevMonBox = CreateHotkeyBox(cfg.Keybinds.MoveToPrevMonitor);
        _togglePinBox = CreateHotkeyBox(cfg.Keybinds.TogglePin);
        _overviewBox = CreateHotkeyBox(cfg.Keybinds.Overview);
        _toggleModeBox = CreateHotkeyBox(cfg.Keybinds.ToggleMode);
        _restoreAllBox = CreateHotkeyBox(cfg.Keybinds.RestoreAll);

        _pinnedProcsBox = CreateTextBox(string.Join(", ", cfg.Rules.PinnedProcesses), "e.g. Spotify, Discord");
        _ignoredProcsBox = CreateTextBox(string.Join(", ", cfg.Rules.IgnoredProcesses), "e.g. Taskmgr, ShareX");

        _statusText = new TextBlock
        {
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        };

        _saveButton = CreateButton("Save & Apply", isPrimary: true);
        _saveButton.Click += (_, _) => SaveAndApply();

        Content = BuildLayout();
        ApplyThemeInPlace();
    }

    private void ApplyThemeInPlace()
    {
        var primaryBrush = ThemePalette.Brush(_theme.TextPrimary);
        var accentBrush = ThemePalette.Brush(_theme.Accent);
        var accentTextBrush = ThemePalette.Brush(_theme.AccentText);
        var surfaceBorder = ThemePalette.Brush(_theme.SurfaceBorder);
        var ctrlBg = ThemePalette.Brush(_theme.ControlBg);
        var ctrlBorder = ThemePalette.Brush(_theme.ControlBorder);
        var secBtnBg = ThemePalette.Brush(_theme.SecondaryButtonBg);

        Background = ThemePalette.Brush(_theme.WindowBg);
        Foreground = primaryBrush;
        _titleBlock.Foreground = primaryBrush;

        foreach (var h in _sectionHeaders)
            h.Foreground = accentBrush;

        foreach (var lbl in _rowLabels)
            lbl.Foreground = primaryBrush;

        foreach (var chk in new[] { _wrapAroundCheck, _startupCheck, _saveSessionCheck, _showOsdCheck, _showBarCheck }.Concat(_monitorChecks.Values))
            chk.Foreground = primaryBrush;

        foreach (var box in new[] { _nextWsBox, _prevWsBox, _nextMonBox, _prevMonBox, _togglePinBox, _overviewBox, _toggleModeBox, _restoreAllBox, _pinnedProcsBox, _ignoredProcsBox })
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
        _saveButton.BorderBrush = surfaceBorder;
    }

    private UIElement BuildLayout()
    {
        var form = new StackPanel { Margin = new Thickness(20, 16, 20, 12) };

        form.Children.Add(_titleBlock);

        form.Children.Add(CreateSectionHeader("General"));
        form.Children.Add(CreateRow("Workspace Mode", _modeCombo));
        form.Children.Add(CreateRow("Active Monitor Target", _targetCombo));
        form.Children.Add(CreateRow("Workspaces per Monitor", _countCombo));
        form.Children.Add(_wrapAroundCheck);
        form.Children.Add(_startupCheck);
        form.Children.Add(_saveSessionCheck);

        form.Children.Add(CreateSectionHeader("Themes, OSD & Animations"));
        form.Children.Add(CreateRow("Color Theme", _themeCombo));
        form.Children.Add(CreateRow("Switch Animation", _animStyleCombo));
        form.Children.Add(CreateRow("Animation Duration (ms)", _animDurationCombo));
        form.Children.Add(_showOsdCheck);
        form.Children.Add(CreateRow("OSD Position", _osdPosCombo));
        form.Children.Add(CreateRow("OSD Orientation", _osdOrientCombo));
        form.Children.Add(_showBarCheck);
        form.Children.Add(CreateRow("Persistent Bar Position", _barPosCombo));

        form.Children.Add(CreateSectionHeader("Enabled Monitors (Uncheck to disable workspaces)"));
        foreach (var check in _monitorChecks.Values)
            form.Children.Add(check);

        form.Children.Add(CreateSectionHeader("Keybinds (Click box and press combo)"));
        form.Children.Add(CreateRow("Switch Workspace (+ 1..N)", _switchModCombo));
        form.Children.Add(CreateRow("Move Window (+ 1..N)", _moveModCombo));
        form.Children.Add(CreateRow("Next Workspace", _nextWsBox));
        form.Children.Add(CreateRow("Previous Workspace", _prevWsBox));
        form.Children.Add(CreateRow("Move Window to Next Monitor", _nextMonBox));
        form.Children.Add(CreateRow("Move Window to Prev Monitor", _prevMonBox));
        form.Children.Add(CreateRow("Pin / Unpin Active Window", _togglePinBox));
        form.Children.Add(CreateRow("Workspace Overview", _overviewBox));
        form.Children.Add(CreateRow("Toggle Independent / Global", _toggleModeBox));
        form.Children.Add(CreateRow("Restore All Windows", _restoreAllBox));

        form.Children.Add(CreateSectionHeader("Process Rules (Comma-separated names)"));
        form.Children.Add(CreateRow("Always Pinned Apps", _pinnedProcsBox));
        form.Children.Add(CreateRow("Ignored Apps", _ignoredProcsBox));

        form.Children.Add(_statusText);

        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = 620,
            Content = form
        };

        var buttonsRow = new DockPanel { Margin = new Thickness(20, 10, 20, 16) };

        var openConfigBtn = CreateButton("Open config.json", isPrimary: false);
        openConfigBtn.Click += (_, _) =>
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _configManager.ConfigPath,
                UseShellExecute = true
            });
        };
        _secondaryButtons.Add(openConfigBtn);
        DockPanel.SetDock(openConfigBtn, Dock.Left);
        buttonsRow.Children.Add(openConfigBtn);

        var rightButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        var resetBtn = CreateButton("Reset Defaults", isPrimary: false);
        resetBtn.Margin = new Thickness(0, 0, 8, 0);
        resetBtn.Click += (_, _) => ResetDefaults();
        _secondaryButtons.Add(resetBtn);

        rightButtons.Children.Add(resetBtn);
        rightButtons.Children.Add(_saveButton);
        buttonsRow.Children.Add(rightButtons);

        var wrapper = new DockPanel();
        DockPanel.SetDock(buttonsRow, Dock.Bottom);
        wrapper.Children.Add(buttonsRow);
        wrapper.Children.Add(scroller);
        return wrapper;
    }

    private void SaveAndApply()
    {
        var disabledMonitors = _monitorChecks
            .Where(kv => kv.Value.IsChecked != true)
            .Select(kv => kv.Key)
            .ToList();

        var selectedTheme = Enum.TryParse<AppTheme>(_themeCombo.SelectedItem?.ToString(), out var th)
            ? th
            : AppTheme.Midnight;

        var updated = new AppConfig
        {
            Mode = Enum.TryParse<WorkspaceMode>(_modeCombo.SelectedItem?.ToString(), out var m) ? m : WorkspaceMode.Independent,
            TargetMode = Enum.TryParse<MonitorTargetMode>(_targetCombo.SelectedItem?.ToString(), out var t) ? t : MonitorTargetMode.Cursor,
            WorkspaceCount = int.TryParse(_countCombo.SelectedItem?.ToString(), out var c) ? c : 4,
            WrapAround = _wrapAroundCheck.IsChecked ?? true,
            Theme = selectedTheme,
            ShowOsd = _showOsdCheck.IsChecked ?? true,
            OsdPosition = Enum.TryParse<OsdPosition>(_osdPosCombo.SelectedItem?.ToString(), out var op) ? op : OsdPosition.Bottom,
            OsdOrientation = Enum.TryParse<OsdOrientation>(_osdOrientCombo.SelectedItem?.ToString(), out var oo) ? oo : OsdOrientation.Auto,
            ShowPersistentBar = _showBarCheck.IsChecked ?? false,
            PersistentBarPosition = Enum.TryParse<BarPosition>(_barPosCombo.SelectedItem?.ToString(), out var bp) ? bp : BarPosition.Bottom,
            AnimationStyle = Enum.TryParse<SwitchAnimationStyle>(_animStyleCombo.SelectedItem?.ToString(), out var anim) ? anim : SwitchAnimationStyle.Slide,
            AnimationDurationMs = int.TryParse(_animDurationCombo.Text.Trim(), out var dur) ? dur : 180,
            StartWithWindows = _startupCheck.IsChecked ?? false,
            SaveAndRestoreSession = _saveSessionCheck.IsChecked ?? true,
            DisabledMonitors = disabledMonitors,
            Keybinds = new KeybindConfig
            {
                SwitchModifier = _switchModCombo.Text.Trim(),
                MoveModifier = _moveModCombo.Text.Trim(),
                NextWorkspace = _nextWsBox.Text.Trim(),
                PrevWorkspace = _prevWsBox.Text.Trim(),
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

        _theme = ThemeManager.GetPalette(selectedTheme);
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
        _wrapAroundCheck.IsChecked = def.WrapAround;
        _themeCombo.SelectedItem = def.Theme.ToString();
        _showOsdCheck.IsChecked = def.ShowOsd;
        _osdPosCombo.SelectedItem = def.OsdPosition.ToString();
        _osdOrientCombo.SelectedItem = def.OsdOrientation.ToString();
        _showBarCheck.IsChecked = def.ShowPersistentBar;
        _barPosCombo.SelectedItem = def.PersistentBarPosition.ToString();
        _animStyleCombo.SelectedItem = def.AnimationStyle.ToString();
        _animDurationCombo.Text = def.AnimationDurationMs.ToString();
        _startupCheck.IsChecked = def.StartWithWindows;
        _saveSessionCheck.IsChecked = def.SaveAndRestoreSession;
        foreach (var check in _monitorChecks.Values)
            check.IsChecked = true;
        _switchModCombo.Text = def.Keybinds.SwitchModifier;
        _moveModCombo.Text = def.Keybinds.MoveModifier;
        _nextWsBox.Text = def.Keybinds.NextWorkspace;
        _prevWsBox.Text = def.Keybinds.PrevWorkspace;
        _nextMonBox.Text = def.Keybinds.MoveToNextMonitor;
        _prevMonBox.Text = def.Keybinds.MoveToPrevMonitor;
        _togglePinBox.Text = def.Keybinds.TogglePin;
        _overviewBox.Text = def.Keybinds.Overview;
        _toggleModeBox.Text = def.Keybinds.ToggleMode;
        _restoreAllBox.Text = def.Keybinds.RestoreAll;
        _pinnedProcsBox.Text = string.Empty;
        _ignoredProcsBox.Text = string.Empty;
        _statusText.Foreground = ThemePalette.Brush(_theme.TextSecondary);
        _statusText.Text = "Defaults restored. Click Save & Apply to confirm.";
    }

    private static List<string> ParseList(string raw) =>
        raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
           .Distinct(StringComparer.OrdinalIgnoreCase)
           .ToList();

    private static CheckBox CreateCheck(string text, bool isChecked) => new()
    {
        Content = text,
        IsChecked = isChecked,
        Margin = new Thickness(0, 4, 0, 6)
    };

    private TextBlock CreateSectionHeader(string text)
    {
        var tb = new TextBlock
        {
            Text = text.ToUpperInvariant(),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 10, 0, 8)
        };
        _sectionHeaders.Add(tb);
        return tb;
    }

    private Grid CreateRow(string label, UIElement control)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });

        var lbl = new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12.5
        };
        _rowLabels.Add(lbl);
        Grid.SetColumn(lbl, 0);
        Grid.SetColumn(control, 1);

        grid.Children.Add(lbl);
        grid.Children.Add(control);
        return grid;
    }

    private static ComboBox CreateCombo(IEnumerable<string> items, string selected, bool editable = false)
    {
        var combo = new ComboBox
        {
            IsEditable = editable,
            Height = 27,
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
        Height = 27,
        VerticalContentAlignment = VerticalAlignment.Center,
        Padding = new Thickness(8, 0, 8, 0),
        ToolTip = tooltip
    };

    private static TextBox CreateHotkeyBox(string initialValue)
    {
        var box = new TextBox
        {
            Text = initialValue,
            Height = 27,
            IsReadOnly = true,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(8, 0, 8, 0),
            Cursor = Cursors.Hand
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

    private static Button CreateButton(string text, bool isPrimary) => new()
    {
        Content = text,
        Padding = new Thickness(12, 6, 12, 6),
        Cursor = Cursors.Hand,
        BorderThickness = new Thickness(1)
    };
}
