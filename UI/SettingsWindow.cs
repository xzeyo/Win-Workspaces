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
    private readonly Func<AppConfig, List<string>> _onSaveAndApply;

    private readonly ComboBox _modeCombo;
    private readonly ComboBox _targetCombo;
    private readonly ComboBox _countCombo;
    private readonly CheckBox _showOsdCheck;
    private readonly ComboBox _switchModCombo;
    private readonly ComboBox _moveModCombo;
    private readonly TextBox _overviewBox;
    private readonly TextBox _toggleModeBox;
    private readonly TextBox _restoreAllBox;
    private readonly TextBlock _statusText;

    private static readonly string[] ModifierPresets =
    [
        "Alt",
        "Ctrl+Alt",
        "Alt+Shift",
        "Ctrl+Shift",
        "Ctrl+Alt+Shift"
    ];

    public SettingsWindow(ConfigManager configManager, Func<AppConfig, List<string>> onSaveAndApply)
    {
        _configManager = configManager;
        _onSaveAndApply = onSaveAndApply;

        Title = "Workspaces Settings";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(18, 21, 28));
        Foreground = Brushes.White;

        var cfg = configManager.Current;

        _modeCombo = CreateCombo(["Independent", "Global"], cfg.Mode.ToString());
        _targetCombo = CreateCombo(["Cursor", "FocusedWindow"], cfg.TargetMode.ToString());
        _countCombo = CreateCombo(["2", "3", "4", "5", "6", "7", "8", "9"], cfg.WorkspaceCount.ToString());

        _showOsdCheck = new CheckBox
        {
            Content = "Show workspace indicator (OSD) on switch",
            IsChecked = cfg.ShowOsd,
            Foreground = Brushes.White,
            Margin = new Thickness(0, 6, 0, 12)
        };

        _switchModCombo = CreateCombo(ModifierPresets, cfg.Keybinds.SwitchModifier, editable: true);
        _moveModCombo = CreateCombo(ModifierPresets, cfg.Keybinds.MoveModifier, editable: true);

        _overviewBox = CreateHotkeyBox(cfg.Keybinds.Overview);
        _toggleModeBox = CreateHotkeyBox(cfg.Keybinds.ToggleMode);
        _restoreAllBox = CreateHotkeyBox(cfg.Keybinds.RestoreAll);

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
        var root = new StackPanel { Margin = new Thickness(20) };

        root.Children.Add(new TextBlock
        {
            Text = "Workspaces Settings",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            Margin = new Thickness(0, 0, 0, 14)
        });

        root.Children.Add(CreateSectionHeader("General"));
        root.Children.Add(CreateRow("Workspace Mode", _modeCombo));
        root.Children.Add(CreateRow("Active Monitor Target", _targetCombo));
        root.Children.Add(CreateRow("Workspaces per Monitor", _countCombo));
        root.Children.Add(_showOsdCheck);

        root.Children.Add(CreateSectionHeader("Keybinds (Click box and press combo)"));
        root.Children.Add(CreateRow("Switch Workspace (+ 1..N)", _switchModCombo));
        root.Children.Add(CreateRow("Move Window (+ 1..N)", _moveModCombo));
        root.Children.Add(CreateRow("Workspace Overview", _overviewBox));
        root.Children.Add(CreateRow("Toggle Independent / Global", _toggleModeBox));
        root.Children.Add(CreateRow("Restore All Windows", _restoreAllBox));

        root.Children.Add(_statusText);

        var buttonsRow = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };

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

        root.Children.Add(buttonsRow);
        return root;
    }

    private void SaveAndApply()
    {
        var updated = new AppConfig
        {
            Mode = Enum.TryParse<WorkspaceMode>(_modeCombo.SelectedItem?.ToString(), out var m) ? m : WorkspaceMode.Independent,
            TargetMode = Enum.TryParse<MonitorTargetMode>(_targetCombo.SelectedItem?.ToString(), out var t) ? t : MonitorTargetMode.Cursor,
            WorkspaceCount = int.TryParse(_countCombo.SelectedItem?.ToString(), out var c) ? c : 4,
            ShowOsd = _showOsdCheck.IsChecked ?? true,
            Keybinds = new KeybindConfig
            {
                SwitchModifier = _switchModCombo.Text.Trim(),
                MoveModifier = _moveModCombo.Text.Trim(),
                Overview = _overviewBox.Text.Trim(),
                ToggleMode = _toggleModeBox.Text.Trim(),
                RestoreAll = _restoreAllBox.Text.Trim()
            }
        };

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
        _showOsdCheck.IsChecked = def.ShowOsd;
        _switchModCombo.Text = def.Keybinds.SwitchModifier;
        _moveModCombo.Text = def.Keybinds.MoveModifier;
        _overviewBox.Text = def.Keybinds.Overview;
        _toggleModeBox.Text = def.Keybinds.ToggleMode;
        _restoreAllBox.Text = def.Keybinds.RestoreAll;
        _statusText.Foreground = new SolidColorBrush(Color.FromRgb(170, 180, 198));
        _statusText.Text = "Defaults restored. Click Save & Apply to confirm.";
    }

    private static TextBlock CreateSectionHeader(string text) => new()
    {
        Text = text.ToUpperInvariant(),
        FontSize = 11,
        FontWeight = FontWeights.SemiBold,
        Foreground = new SolidColorBrush(Color.FromRgb(135, 155, 185)),
        Margin = new Thickness(0, 6, 0, 8)
    };

    private static Grid CreateRow(string label, UIElement control)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(185) });

        var lbl = new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb(225, 230, 240)),
            FontSize = 13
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
            Height = 28,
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

    private static TextBox CreateHotkeyBox(string initialValue)
    {
        var box = new TextBox
        {
            Text = initialValue,
            Height = 28,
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
