using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Workspaces.Core;

namespace Workspaces.UI;

public sealed class WorkspaceBarWindow : Window
{
    private readonly StackPanel _pillsPanel;
    private readonly Action<IntPtr, int> _onSelectWorkspace;
    private readonly Action<IntPtr> _onOpenOverview;
    private readonly Action _onOpenSettings;

    private MonitorState _monitor;
    private int _activeWorkspace;
    private int _totalWorkspaces;
    private BarPosition _position;

    public WorkspaceBarWindow(
        MonitorState monitor,
        int activeWorkspace,
        int totalWorkspaces,
        BarPosition position,
        Action<IntPtr, int> onSelectWorkspace,
        Action<IntPtr> onOpenOverview,
        Action onOpenSettings)
    {
        _monitor = monitor;
        _activeWorkspace = activeWorkspace;
        _totalWorkspaces = totalWorkspaces;
        _position = position;
        _onSelectWorkspace = onSelectWorkspace;
        _onOpenOverview = onOpenOverview;
        _onOpenSettings = onOpenSettings;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;

        _pillsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        var border = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(215, 18, 21, 28)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(85, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(6, 4, 6, 4),
            Child = _pillsPanel
        };

        border.MouseRightButtonUp += (_, _) => _onOpenSettings();
        Content = border;

        SourceInitialized += (_, _) => SetNoActivateStyle();
        RebuildPills();
    }

    public void UpdateState(MonitorState monitor, int activeWorkspace, int totalWorkspaces, BarPosition position)
    {
        _monitor = monitor;
        _activeWorkspace = activeWorkspace;
        _totalWorkspaces = totalWorkspaces;
        _position = position;

        RebuildPills();
        Reposition();
    }

    public void Reposition()
    {
        UpdateLayout();
        double scale = _monitor.DpiScale > 0 ? _monitor.DpiScale : 1.0;
        double monLeft = _monitor.WorkArea.Left / scale;
        double monTop = _monitor.WorkArea.Top / scale;
        double monWidth = _monitor.WorkArea.Width / scale;
        double monBottom = _monitor.WorkArea.Bottom / scale;

        Left = monLeft + (monWidth - ActualWidth) / 2.0;
        Top = _position == BarPosition.Top
            ? monTop + 10
            : monBottom - ActualHeight - 10;
    }

    private void RebuildPills()
    {
        _pillsPanel.Children.Clear();

        for (int i = 1; i <= _totalWorkspaces; i++)
        {
            int ws = i;
            bool isActive = ws == _activeWorkspace;

            var pill = new Border
            {
                Width = isActive ? 30 : 24,
                Height = 22,
                Margin = new Thickness(2.5, 0, 2.5, 0),
                CornerRadius = new CornerRadius(6),
                Cursor = Cursors.Hand,
                Background = isActive
                    ? new SolidColorBrush(Color.FromRgb(79, 140, 255))
                    : new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                Child = new TextBlock
                {
                    Text = ws.ToString(),
                    Foreground = Brushes.White,
                    FontSize = 11.5,
                    FontWeight = isActive ? FontWeights.Bold : FontWeights.Normal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };

            pill.MouseLeftButtonUp += (_, _) => _onSelectWorkspace(_monitor.Handle, ws);
            _pillsPanel.Children.Add(pill);
        }

        // Divider + compact Overview button
        _pillsPanel.Children.Add(new Border
        {
            Width = 1,
            Height = 14,
            Margin = new Thickness(5, 0, 5, 0),
            Background = new SolidColorBrush(Color.FromArgb(65, 255, 255, 255))
        });

        var overviewBtn = new Border
        {
            Width = 24,
            Height = 22,
            CornerRadius = new CornerRadius(6),
            Cursor = Cursors.Hand,
            ToolTip = "Workspace Overview (Right-click bar for Settings)",
            Background = new SolidColorBrush(Color.FromArgb(35, 255, 255, 255)),
            Child = new TextBlock
            {
                Text = "⊞",
                Foreground = new SolidColorBrush(Color.FromRgb(210, 220, 235)),
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        overviewBtn.MouseLeftButtonUp += (_, _) => _onOpenOverview(_monitor.Handle);
        _pillsPanel.Children.Add(overviewBtn);
    }

    private void SetNoActivateStyle()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        long exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)exStyle);
    }
}
