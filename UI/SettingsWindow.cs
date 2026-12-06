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

    private readonly ComboBox _modeCombo;
    private readonly ComboBox _targetCombo;
    private readonly ComboBox _countCombo;
    private readonly CheckBox _wrapAroundCheck;
    private readonly CheckBox _startupCheck;

    private readonly ComboBox _animStyleCombo;
    private readonly ComboBox _animDurationCombo;
    private readonly CheckBox _showOsdCheck;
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

        Title = "Workspaces Settings";
        Width = 500;
        MaxHeight = 740;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(18, 21, 28));
        Foreground = Brushes.White;

        _monitors.Refresh();
        var cfg = configManager.Current;

        _modeCombo = CreateCombo(["Independent", "Global"], cfg.Mode.ToString());
        _targetCombo = CreateCombo(["Cursor", "FocusedWindow"], cfg.TargetMode.ToString());
        _countCombo = CreateCombo(["2", "3", "4", "5", "6", "7", "8", "9"], cfg.WorkspaceCount.ToString());

        _wrapAroundCheck = CreateCheck("Wrap around when cycling Next / Previous workspace", cfg.WrapAround);
        _startupCheck = CreateCheck("Start automatically with Windows", StartupManager.IsEnabled() || cfg.StartWithWindows);

        _animStyleCombo = CreateCombo(["None", "Fade", "Slide"], cfg.AnimationStyle.ToString());
        _animDurationCombo = CreateCombo(["100", "140", "180", "240", "320"], cfg.AnimationDurationMs.ToString(), editable: true);
        _showOsdCheck = CreateCheck("Show fade-out workspace indicator (OSD) on switch", cfg.ShowOsd);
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
            Foreground = new SolidColorBrush(Color.FromRgb(130, 195, 255)),
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        };

        Content = BuildLayout();
    }

    private UIElement BuildLayout()
    {
        var form = new StackPanel { Margin = new Thickness(20, 16, 20, 12) };

        form.Children.Add(new TextBlock
        {
            Text = "Workspaces Settings",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            Margin = new Thickness(0, 0, 0, 12)
        });

        form.Children.Add(CreateSectionHeader("General"));
        form.Children.Add(CreateRow("Workspace Mode", _modeCombo));
        form.Children.Add(CreateRow("Active Monitor Target", _targetCombo));
        form.Children.Add(CreateRow("Workspaces per Monitor", _countCombo));
        form.Children.Add(_wrapAroundCheck);
        form.Children.Add(_startupCheck);

        form.Children.Add(CreateSectionHeader("Visuals & Animations"));
        form.Children.Add(CreateRow("Switch Animation", _animStyleCombo));
        form.Children.Add(CreateRow("Animation Duration (ms)", _animDurationCombo));
        form.Children.Add(_showOsdCheck);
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
            MaxHeight = 610,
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

        var saveBtn = CreateButton("Save & Apply", isPrimary: true);
        saveBtn.Click += (_, _) => SaveAndApply();

        rightButtons.Children.Add(resetBtn);
        rightButtons.Children.Add(saveBtn);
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

        var updated = new AppConfig
        {
            Mode = Enum.TryParse<WorkspaceMode>(_modeCombo.SelectedItem?.ToString(), out var m) ? m : WorkspaceMode.Independent,
            TargetMode = Enum.TryParse<MonitorTargetMode>(_targetCombo.SelectedItem?.ToString(), out var t) ? t : MonitorTargetMode.Cursor,
            WorkspaceCount = int.TryParse(_countCombo.SelectedItem?.ToString(), out var c) ? c : 4,
            WrapAround = _wrapAroundCheck.IsChecked ?? true,
            ShowOsd = _showOsdCheck.IsChecked ?? true,
            ShowPersistentBar = _showBarCheck.IsChecked ?? false,
            PersistentBarPosition = Enum.TryParse<BarPosition>(_barPosCombo.SelectedItem?.ToString(), out var bp) ? bp : BarPosition.Bottom,
            AnimationStyle = Enum.TryParse<SwitchAnimationStyle>(_animStyleCombo.SelectedItem?.ToString(), out var anim) ? anim : SwitchAnimationStyle.Slide,
            AnimationDurationMs = int.TryParse(_animDurationCombo.Text.Trim(), out var dur) ? dur : 180,
            StartWithWindows = _startupCheck.IsChecked ?? false,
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
        if (warnings.Count == 0)
        {
            _statusText.Foreground = new SolidColorBrush(Color.FromRgb(110, 220, 145));
            _statusText.Text = "Saved and applied!";
        }
        else
        {
            _statusText.Foreground = new SolidColorBrush(Color.FromRgb(255, 190, 95));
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
        _showOsdCheck.IsChecked = def.ShowOsd;
        _showBarCheck.IsChecked = def.ShowPersistentBar;
        _barPosCombo.SelectedItem = def.PersistentBarPosition.ToString();
        _animStyleCombo.SelectedItem = def.AnimationStyle.ToString();
        _animDurationCombo.Text = def.AnimationDurationMs.ToString();
        _startupCheck.IsChecked = def.StartWithWindows;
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
        _statusText.Foreground = new SolidColorBrush(Color.FromRgb(170, 180, 198));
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
        Foreground = Brushes.White,
        Margin = new Thickness(0, 4, 0, 6)
    };

    private static TextBlock CreateSectionHeader(string text) => new()
    {
        Text = text.ToUpperInvariant(),
        FontSize = 11,
        FontWeight = FontWeights.SemiBold,
        Foreground = new SolidColorBrush(Color.FromRgb(135, 155, 185)),
        Margin = new Thickness(0, 10, 0, 8)
    };

    private static Grid CreateRow(string label, UIElement control)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(195) });

        var lbl = new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb(225, 230, 240)),
            FontSize = 12.5
        };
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
        Background = new SolidColorBrush(Color.FromRgb(30, 35, 46)),
        Foreground = Brushes.White,
        CaretBrush = Brushes.White,
        BorderBrush = new SolidColorBrush(Color.FromRgb(75, 90, 118)),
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
            Background = new SolidColorBrush(Color.FromRgb(30, 35, 46)),
            Foreground = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(75, 90, 118)),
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
        Foreground = Brushes.White,
        Background = isPrimary
            ? new SolidColorBrush(Color.FromRgb(66, 130, 245))
            : new SolidColorBrush(Color.FromRgb(42, 48, 60)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)),
        BorderThickness = new Thickness(1)
    };
}
