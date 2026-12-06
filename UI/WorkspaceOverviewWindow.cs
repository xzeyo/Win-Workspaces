using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Workspaces.Core;

namespace Workspaces.UI;

public sealed class WorkspaceOverviewWindow : Window
{
    private readonly Action<int> _onSelectWorkspace;
    private readonly Func<int, WorkspaceOverviewData?>? _onSwapWithActive;
    private readonly ThemePalette _theme;
    private readonly double _availW;
    private readonly double _availH;

    public WorkspaceOverviewWindow(WorkspaceOverviewData data, ThemePalette theme, Action<int> onSelectWorkspace, Func<int, WorkspaceOverviewData?>? onSwapWithActive = null)
    {
        _onSelectWorkspace = onSelectWorkspace;
        _onSwapWithActive = onSwapWithActive;
        _theme = theme;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;

        double scale = data.Monitor.DpiScale > 0 ? data.Monitor.DpiScale : 1.0;
        double availW = data.Monitor.WorkArea.Width / scale;
        double availH = data.Monitor.WorkArea.Height / scale;
        _availW = availW;
        _availH = availH;

        MaxWidth = availW * 0.92;
        MaxHeight = availH * 0.88;

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                Close();
        };

        Deactivated += (_, _) =>
        {
            if (IsVisible)
                Close();
        };

        Content = BuildLayout(data, availW, availH);

        Loaded += (_, _) =>
        {
            double monLeft = data.Monitor.WorkArea.Left / scale;
            double monTop = data.Monitor.WorkArea.Top / scale;

            Left = monLeft + (availW - ActualWidth) / 2.0;
            Top = monTop + (availH - ActualHeight) / 2.0;
            Activate();
        };
    }

    private UIElement BuildLayout(WorkspaceOverviewData data, double availW, double availH)
    {
        double monW = Math.Max(1, data.Monitor.Bounds.Width);
        double monH = Math.Max(1, data.Monitor.Bounds.Height);
        bool isPortrait = monH > monW;

        int cols = isPortrait
            ? (data.WorkspaceCount <= 2 ? 1 : 2)
            : Math.Min(data.WorkspaceCount, data.WorkspaceCount <= 4 ? 4 : 3);
        int rows = (int)Math.Ceiling(data.WorkspaceCount / (double)cols);

        double maxGridW = (availW * 0.88) - 44;
        double maxGridH = (availH * 0.82) - 80;

        double cardOverheadW = 36;
        double cardOverheadH = 62;

        double maxPreviewW = Math.Max(110, (maxGridW / cols) - cardOverheadW);
        double maxPreviewH = Math.Max(90, (maxGridH / rows) - cardOverheadH);

        double aspect = monW / monH;
        double previewW = Math.Min(maxPreviewW, isPortrait ? 200 : 250);
        double previewH = previewW / aspect;

        if (previewH > maxPreviewH)
        {
            previewH = maxPreviewH;
            previewW = previewH * aspect;
        }

        previewW = Math.Clamp(previewW, 95, maxPreviewW);
        previewH = Math.Clamp(previewH, 85, maxPreviewH);

        var root = new StackPanel { Orientation = Orientation.Vertical };

        var header = new TextBlock
        {
            Text = $"Workspaces  •  {(data.Mode == WorkspaceMode.Global ? "Global" : "Independent")}  (Click: switch  •  Right-click: swap with active  •  Esc: close)",
            Foreground = ThemePalette.Brush(_theme.TextSecondary),
            FontSize = isPortrait ? 12 : 13,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 12)
        };
        root.Children.Add(header);

        var grid = new UniformGrid
        {
            Columns = cols,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        for (int ws = 1; ws <= data.WorkspaceCount; ws++)
        {
            int wsIndex = ws;
            bool isActive = ws == data.ActiveWorkspace;
            var windows = data.WindowsByWorkspace.GetValueOrDefault(ws) ?? [];

            var canvas = new Canvas
            {
                Width = previewW,
                Height = previewH,
                Background = ThemePalette.Brush(_theme.CanvasBg),
                ClipToBounds = true
            };

            foreach (var win in windows)
            {
                double relX = (win.Bounds.Left - data.Monitor.Bounds.Left) / monW;
                double relY = (win.Bounds.Top - data.Monitor.Bounds.Top) / monH;
                double relW = win.Bounds.Width / monW;
                double relH = win.Bounds.Height / monH;

                double x = Math.Clamp(relX * previewW, 2, Math.Max(2, previewW - 22));
                double y = Math.Clamp(relY * previewH, 2, Math.Max(2, previewH - 18));
                double w = Math.Clamp(relW * previewW, 20, Math.Max(20, previewW - x - 2));
                double h = Math.Clamp(relH * previewH, 18, Math.Max(18, previewH - y - 2));

                var winContent = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };

                if (win.Icon is not null)
                {
                    double iconSize = Math.Min(22, Math.Max(12, Math.Min(w, h) * 0.45));
                    winContent.Children.Add(new Image
                    {
                        Source = win.Icon,
                        Width = iconSize,
                        Height = iconSize,
                        HorizontalAlignment = HorizontalAlignment.Center
                    });
                }

                if (h >= 34 && w >= 42 && !string.IsNullOrWhiteSpace(win.Title))
                {
                    winContent.Children.Add(new TextBlock
                    {
                        Text = win.IsPinned ? $"[PIN] {win.Title}" : win.Title,
                        Foreground = ThemePalette.Brush(win.IsPinned ? _theme.PinnedText : _theme.TextPrimary),
                        FontSize = 9,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = Math.Max(16, w - 8),
                        Margin = new Thickness(0, 2, 0, 0),
                        HorizontalAlignment = HorizontalAlignment.Center
                    });
                }

                var winBox = new Border
                {
                    Width = w,
                    Height = h,
                    CornerRadius = new CornerRadius(4),
                    Background = ThemePalette.Brush(win.IsPinned ? _theme.PinnedBg : _theme.WindowBoxBg),
                    BorderBrush = ThemePalette.Brush(win.IsPinned ? _theme.PinnedBorder : _theme.WindowBoxBorder),
                    BorderThickness = new Thickness(1),
                    ToolTip = win.IsPinned ? $"{win.Title} (Pinned)" : win.Title,
                    Child = winContent
                };

                Canvas.SetLeft(winBox, x);
                Canvas.SetTop(winBox, y);
                canvas.Children.Add(winBox);
            }

            if (windows.Count == 0)
            {
                var emptyLabel = new TextBlock
                {
                    Text = "Empty",
                    Foreground = ThemePalette.Brush(_theme.TextMuted),
                    FontSize = 11
                };
                Canvas.SetLeft(emptyLabel, Math.Max(4, (previewW - 36) / 2));
                Canvas.SetTop(emptyLabel, Math.Max(4, (previewH - 16) / 2));
                canvas.Children.Add(emptyLabel);
            }

            var cardBody = new StackPanel { Orientation = Orientation.Vertical };
            cardBody.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderBrush = ThemePalette.Brush(_theme.SurfaceBorder),
                BorderThickness = new Thickness(1),
                Child = canvas
            });

            cardBody.Children.Add(new TextBlock
            {
                Text = $"Workspace {ws}  ({windows.Count})",
                Foreground = ThemePalette.Brush(isActive ? _theme.Accent : _theme.TextPrimary),
                FontSize = 12,
                FontWeight = isActive ? FontWeights.Bold : FontWeights.Medium,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 7, 0, 0)
            });

            var card = new Border
            {
                Margin = new Thickness(6),
                Padding = new Thickness(9),
                CornerRadius = new CornerRadius(10),
                Cursor = Cursors.Hand,
                Background = ThemePalette.Brush(isActive ? _theme.ActiveCardBg : _theme.CardBg),
                BorderBrush = ThemePalette.Brush(isActive ? _theme.Accent : _theme.SurfaceBorder),
                BorderThickness = new Thickness(isActive ? 2 : 1),
                Child = cardBody
            };

            card.MouseEnter += (_, _) =>
            {
                if (!isActive)
                    card.BorderBrush = ThemePalette.Brush(_theme.Accent);
            };
            card.MouseLeave += (_, _) =>
            {
                if (!isActive)
                    card.BorderBrush = ThemePalette.Brush(_theme.SurfaceBorder);
            };
            card.MouseLeftButtonUp += (_, _) =>
            {
                Close();
                _onSelectWorkspace(wsIndex);
            };

            card.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (isActive || _onSwapWithActive is null)
                    return;

                var updated = _onSwapWithActive(wsIndex);
                if (updated is not null)
                    Content = BuildLayout(updated, _availW, _availH);
            };

            grid.Children.Add(card);
        }

        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = grid
        };
        root.Children.Add(scroller);

        return new Border
        {
            Background = ThemePalette.Brush(_theme.SurfaceBg),
            BorderBrush = ThemePalette.Brush(_theme.SurfaceBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(18),
            Margin = new Thickness(14),
            Effect = new DropShadowEffect
            {
                BlurRadius = 26,
                ShadowDepth = 6,
                Opacity = 0.5,
                Color = Colors.Black
            },
            Child = root
        };
    }
}
