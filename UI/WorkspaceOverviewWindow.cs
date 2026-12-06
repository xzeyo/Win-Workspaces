using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Workspaces.Core;

namespace Workspaces.UI;

public sealed class WorkspaceOverviewWindow : Window
{
    private readonly Action<int> _onSelectWorkspace;

    public WorkspaceOverviewWindow(WorkspaceOverviewData data, Action<int> onSelectWorkspace)
    {
        _onSelectWorkspace = onSelectWorkspace;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;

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

        Content = BuildLayout(data);

        Loaded += (_, _) =>
        {
            double scale = data.Monitor.DpiScale > 0 ? data.Monitor.DpiScale : 1.0;
            double monLeft = data.Monitor.WorkArea.Left / scale;
            double monTop = data.Monitor.WorkArea.Top / scale;
            double monWidth = data.Monitor.WorkArea.Width / scale;
            double monHeight = data.Monitor.WorkArea.Height / scale;

            Left = monLeft + (monWidth - ActualWidth) / 2.0;
            Top = monTop + (monHeight - ActualHeight) / 2.0;
            Activate();
        };
    }

    private UIElement BuildLayout(WorkspaceOverviewData data)
    {
        var root = new StackPanel { Orientation = Orientation.Vertical };

        var header = new TextBlock
        {
            Text = $"Workspaces Overview  •  {(data.Mode == WorkspaceMode.Global ? "Global" : "Independent")}  (Click to switch, Esc to close)",
            Foreground = new SolidColorBrush(Color.FromRgb(210, 218, 232)),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 14)
        };
        root.Children.Add(header);

        var cardsRow = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        double monW = Math.Max(1, data.Monitor.Bounds.Width);
        double monH = Math.Max(1, data.Monitor.Bounds.Height);
        double previewW = 240;
        double previewH = Math.Clamp(previewW * (monH / monW), 110, 180);

        for (int ws = 1; ws <= data.WorkspaceCount; ws++)
        {
            int wsIndex = ws;
            bool isActive = ws == data.ActiveWorkspace;
            var windows = data.WindowsByWorkspace.GetValueOrDefault(ws) ?? [];

            var canvas = new Canvas
            {
                Width = previewW,
                Height = previewH,
                Background = new SolidColorBrush(Color.FromRgb(28, 32, 42)),
                ClipToBounds = true
            };

            foreach (var win in windows)
            {
                double relX = (win.Bounds.Left - data.Monitor.Bounds.Left) / monW;
                double relY = (win.Bounds.Top - data.Monitor.Bounds.Top) / monH;
                double relW = win.Bounds.Width / monW;
                double relH = win.Bounds.Height / monH;

                double x = Math.Clamp(relX * previewW, 2, previewW - 24);
                double y = Math.Clamp(relY * previewH, 2, previewH - 20);
                double w = Math.Clamp(relW * previewW, 24, previewW - x - 2);
                double h = Math.Clamp(relH * previewH, 20, previewH - y - 2);

                var winContent = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };

                if (win.Icon is not null)
                {
                    winContent.Children.Add(new Image
                    {
                        Source = win.Icon,
                        Width = Math.Min(22, Math.Max(14, Math.Min(w, h) * 0.45)),
                        Height = Math.Min(22, Math.Max(14, Math.Min(w, h) * 0.45)),
                        HorizontalAlignment = HorizontalAlignment.Center
                    });
                }

                if (h >= 34 && !string.IsNullOrWhiteSpace(win.Title))
                {
                    winContent.Children.Add(new TextBlock
                    {
                        Text = win.Title,
                        Foreground = new SolidColorBrush(Color.FromRgb(220, 226, 238)),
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
                    Background = new SolidColorBrush(Color.FromArgb(200, 52, 62, 82)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(160, 120, 165, 255)),
                    BorderThickness = new Thickness(1),
                    ToolTip = win.Title,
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
                    Foreground = new SolidColorBrush(Color.FromRgb(105, 114, 130)),
                    FontSize = 11
                };
                Canvas.SetLeft(emptyLabel, (previewW - 36) / 2);
                Canvas.SetTop(emptyLabel, (previewH - 16) / 2);
                canvas.Children.Add(emptyLabel);
            }

            var cardBody = new StackPanel { Orientation = Orientation.Vertical };
            cardBody.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Child = canvas
            });

            cardBody.Children.Add(new TextBlock
            {
                Text = $"Workspace {ws}  ({windows.Count})",
                Foreground = isActive ? new SolidColorBrush(Color.FromRgb(115, 168, 255)) : Brushes.White,
                FontSize = 12,
                FontWeight = isActive ? FontWeights.Bold : FontWeights.Medium,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 8, 0, 0)
            });

            var card = new Border
            {
                Margin = new Thickness(8),
                Padding = new Thickness(10),
                CornerRadius = new CornerRadius(10),
                Cursor = Cursors.Hand,
                Background = isActive
                    ? new SolidColorBrush(Color.FromArgb(230, 34, 46, 70))
                    : new SolidColorBrush(Color.FromArgb(215, 22, 25, 32)),
                BorderBrush = isActive
                    ? new SolidColorBrush(Color.FromRgb(79, 140, 255))
                    : new SolidColorBrush(Color.FromArgb(65, 255, 255, 255)),
                BorderThickness = new Thickness(isActive ? 2 : 1),
                Child = cardBody
            };

            card.MouseLeftButtonUp += (_, _) =>
            {
                Close();
                _onSelectWorkspace(wsIndex);
            };

            cardsRow.Children.Add(card);
        }

        root.Children.Add(cardsRow);

        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(235, 15, 18, 24)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(18),
            Child = root
        };
    }
}
