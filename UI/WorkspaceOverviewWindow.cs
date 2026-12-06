using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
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
    private readonly Grid _scrim;
    private FrameworkElement? _card;
    private int _workspaceCount;

    public WorkspaceOverviewWindow(
        WorkspaceOverviewData data,
        ThemePalette theme,
        Action<int> onSelectWorkspace,
        Func<int, WorkspaceOverviewData?>? onSwapWithActive = null)
    {
        _onSelectWorkspace = onSelectWorkspace;
        _onSwapWithActive = onSwapWithActive;
        _theme = theme;
        _workspaceCount = data.WorkspaceCount;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = new FontFamily("Segoe UI Variable, Segoe UI");

        double scale = data.Monitor.DpiScale > 0 ? data.Monitor.DpiScale : 1.0;
        double availW = data.Monitor.WorkArea.Width / scale;
        double availH = data.Monitor.WorkArea.Height / scale;
        _availW = availW;
        _availH = availH;

        // The window covers the monitor work area: a blurred, dimmed copy of the desktop
        // is the scrim and the overview panel floats above it.
        Left = data.Monitor.WorkArea.Left / scale;
        Top = data.Monitor.WorkArea.Top / scale;
        Width = availW;
        Height = availH;

        _scrim = new Grid
        {
            Background = Surfaces.ScrimBrush(theme)
        };
        _scrim.MouseLeftButtonDown += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, _scrim))
                Close();
        };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
                return;
            }

            int num = e.Key switch
            {
                >= Key.D1 and <= Key.D9 => (e.Key - Key.D1) + 1,
                >= Key.NumPad1 and <= Key.NumPad9 => (e.Key - Key.NumPad1) + 1,
                _ => 0
            };

            if (num >= 1 && num <= _workspaceCount)
            {
                Close();
                _onSelectWorkspace(num);
            }
        };

        Deactivated += (_, _) =>
        {
            if (IsVisible)
                Close();
        };

        Content = _scrim;
        SetCard(BuildLayout(data, availW, availH));

        Loaded += (_, _) =>
        {
            Activate();

            var dur = TimeSpan.FromMilliseconds(180);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            // Scrim fades in, panel eases up from slightly smaller.
            _scrim.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease });

            if (_card is not null)
            {
                var st = new ScaleTransform(0.96, 0.96);
                _card.RenderTransformOrigin = new Point(0.5, 0.5);
                _card.RenderTransform = st;
                st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1.0, dur) { EasingFunction = ease });
                st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1.0, dur) { EasingFunction = ease });
            }
        };
    }

    private void SetCard(UIElement card)
    {
        _card = card as FrameworkElement;
        _scrim.Children.Clear();
        _scrim.Children.Add(card);
    }

    private UIElement BuildLayout(WorkspaceOverviewData data, double availW, double availH)
    {
        _workspaceCount = data.WorkspaceCount;
        double monW = Math.Max(1, data.Monitor.Bounds.Width);
        double monH = Math.Max(1, data.Monitor.Bounds.Height);
        bool isPortrait = monH > monW;

        int cols = isPortrait
            ? (data.WorkspaceCount <= 2 ? 1 : 2)
            : Math.Min(data.WorkspaceCount, data.WorkspaceCount <= 4 ? 4 : 3);
        int rows = (int)Math.Ceiling(data.WorkspaceCount / (double)cols);

        double maxGridW = (availW * 0.88) - 48;
        double maxGridH = (availH * 0.82) - 96;

        double cardOverheadW = 38;
        double cardOverheadH = 68;

        double maxPreviewW = Math.Max(115, (maxGridW / cols) - cardOverheadW);
        double maxPreviewH = Math.Max(92, (maxGridH / rows) - cardOverheadH);

        double aspect = monW / monH;
        double previewW = Math.Min(maxPreviewW, isPortrait ? 205 : 260);
        double previewH = previewW / aspect;

        if (previewH > maxPreviewH)
        {
            previewH = maxPreviewH;
            previewW = previewH * aspect;
        }

        previewW = Math.Clamp(previewW, 98, maxPreviewW);
        previewH = Math.Clamp(previewH, 86, maxPreviewH);

        var root = new DockPanel();

        // Header bar
        var headerBar = new DockPanel { Margin = new Thickness(6, 0, 6, 14) };

        var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(VectorIcons.Create(VectorIcons.GridOverview, ThemePalette.Brush(_theme.Accent), size: 16, strokeThickness: 1.8));
        titleStack.Children.Add(new TextBlock
        {
            Text = "Workspaces Overview",
            Foreground = ThemePalette.Brush(_theme.TextPrimary),
            FontSize = isPortrait ? 14 : 15.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(9, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        titleStack.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2.5, 8, 2.5),
            Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.Accent, 38)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = data.Mode == WorkspaceMode.Global ? "GLOBAL" : "INDEPENDENT",
                Foreground = ThemePalette.Brush(_theme.Accent),
                FontSize = 10,
                FontWeight = FontWeights.Bold
            }
        });
        DockPanel.SetDock(titleStack, Dock.Left);
        headerBar.Children.Add(titleStack);

        if (!isPortrait)
        {
            var hintText = new TextBlock
            {
                Text = "Click / 1–9: Switch   •   Right-click: Swap with active   •   Esc: Close",
                Foreground = ThemePalette.Brush(_theme.TextMuted),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            headerBar.Children.Add(hintText);
        }

        DockPanel.SetDock(headerBar, Dock.Top);
        root.Children.Add(headerBar);

        if (isPortrait)
        {
            var portraitHint = new TextBlock
            {
                Text = "Click / 1–9: Switch  •  Right-click: Swap  •  Esc: Close",
                Foreground = ThemePalette.Brush(_theme.TextMuted),
                FontSize = 10.5,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, -6, 0, 10)
            };
            DockPanel.SetDock(portraitHint, Dock.Top);
            root.Children.Add(portraitHint);
        }

        var canvasGradient = new LinearGradientBrush(
            _theme.CanvasBg,
            ThemePalette.Blend(_theme.CanvasBg, _theme.Accent, 0.08),
            new Point(0, 0),
            new Point(1, 1));
        canvasGradient.Freeze();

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
                Background = canvasGradient,
                ClipToBounds = true
            };

            foreach (var win in windows)
            {
                double relX = (win.Bounds.Left - data.Monitor.Bounds.Left) / monW;
                double relY = (win.Bounds.Top - data.Monitor.Bounds.Top) / monH;
                double relW = win.Bounds.Width / monW;
                double relH = win.Bounds.Height / monH;

                double x = Math.Clamp(relX * previewW, 3, Math.Max(3, previewW - 24));
                double y = Math.Clamp(relY * previewH, 3, Math.Max(3, previewH - 20));
                double w = Math.Clamp(relW * previewW, 22, Math.Max(22, previewW - x - 3));
                double h = Math.Clamp(relH * previewH, 20, Math.Max(20, previewH - y - 3));

                var winInner = new DockPanel();

                // Tiny mini-window titlebar accent strip
                if (h >= 28)
                {
                    var topStrip = new Border
                    {
                        Height = 4,
                        CornerRadius = new CornerRadius(3, 3, 0, 0),
                        Background = ThemePalette.Brush(ThemePalette.WithAlpha(win.IsPinned ? _theme.PinnedBorder : _theme.Accent, 90))
                    };
                    DockPanel.SetDock(topStrip, Dock.Top);
                    winInner.Children.Add(topStrip);
                }

                var winContent = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };

                if (win.Icon is not null)
                {
                    double iconSize = Math.Min(22, Math.Max(12, Math.Min(w, h) * 0.42));
                    winContent.Children.Add(new Image
                    {
                        Source = win.Icon,
                        Width = iconSize,
                        Height = iconSize,
                        HorizontalAlignment = HorizontalAlignment.Center
                    });
                }

                if (h >= 38 && w >= 46 && !string.IsNullOrWhiteSpace(win.Title))
                {
                    winContent.Children.Add(new TextBlock
                    {
                        Text = win.IsPinned ? $"PIN · {win.Title}" : win.Title,
                        Foreground = ThemePalette.Brush(win.IsPinned ? _theme.PinnedText : _theme.TextPrimary),
                        FontSize = 9,
                        FontWeight = FontWeights.Medium,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = Math.Max(18, w - 10),
                        Margin = new Thickness(0, 2, 0, 0),
                        HorizontalAlignment = HorizontalAlignment.Center
                    });
                }

                winInner.Children.Add(winContent);

                var winBox = new Border
                {
                    Width = w,
                    Height = h,
                    CornerRadius = new CornerRadius(5),
                    Background = ThemePalette.Brush(win.IsPinned ? _theme.PinnedBg : _theme.WindowBoxBg),
                    BorderBrush = ThemePalette.Brush(win.IsPinned ? _theme.PinnedBorder : _theme.WindowBoxBorder),
                    BorderThickness = new Thickness(1),
                    ToolTip = win.IsPinned ? $"{win.Title} (Pinned)" : win.Title,
                    Child = winInner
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
                    FontSize = 11,
                    FontWeight = FontWeights.Medium
                };
                Canvas.SetLeft(emptyLabel, Math.Max(4, (previewW - 36) / 2));
                Canvas.SetTop(emptyLabel, Math.Max(4, (previewH - 16) / 2));
                canvas.Children.Add(emptyLabel);
            }

            var cardFooter = new DockPanel { Margin = new Thickness(2, 8, 2, 0) };

            var wsTitle = new TextBlock
            {
                Text = $"Workspace {ws}",
                Foreground = ThemePalette.Brush(isActive ? _theme.Accent : _theme.TextPrimary),
                FontSize = 12,
                FontWeight = isActive ? FontWeights.Bold : FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(wsTitle, Dock.Left);
            cardFooter.Children.Add(wsTitle);

            var countBadge = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 1.5, 6, 1.5),
                HorizontalAlignment = HorizontalAlignment.Right,
                Background = ThemePalette.Brush(isActive
                    ? ThemePalette.WithAlpha(_theme.Accent, 42)
                    : _theme.PillInactive),
                Child = new TextBlock
                {
                    Text = isActive ? $"ACTIVE · {windows.Count}" : $"{windows.Count} {(windows.Count == 1 ? "app" : "apps")}",
                    Foreground = ThemePalette.Brush(isActive ? _theme.Accent : _theme.TextSecondary),
                    FontSize = 9.5,
                    FontWeight = FontWeights.SemiBold
                }
            };
            cardFooter.Children.Add(countBadge);

            var cardBody = new StackPanel { Orientation = Orientation.Vertical };
            cardBody.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(UiTokens.RadiusControl),
                BorderBrush = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.SurfaceBorder, 80)),
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                Child = canvas
            });
            cardBody.Children.Add(cardFooter);

            var card = new Border
            {
                Margin = new Thickness(6),
                Padding = new Thickness(10),
                CornerRadius = new CornerRadius(UiTokens.RadiusCard),
                Cursor = Cursors.Hand,
                Background = ThemePalette.Brush(isActive ? _theme.ActiveCardBg : _theme.CardBg),
                BorderBrush = isActive ? ThemePalette.Brush(_theme.Accent) : Surfaces.EdgeBrush(_theme, strong: false),
                BorderThickness = new Thickness(isActive ? 2 : 1),
                Effect = isActive
                    ? new DropShadowEffect { BlurRadius = 20, ShadowDepth = 0, Opacity = 0.35, Color = _theme.Accent }
                    : null,
                Child = cardBody
            };

            card.MouseEnter += (_, _) =>
            {
                if (!isActive)
                {
                    card.BorderBrush = ThemePalette.Brush(_theme.Accent);
                    card.Background = ThemePalette.Brush(ThemePalette.Blend(_theme.CardBg, _theme.Accent, 0.08));
                }
            };
            card.MouseLeave += (_, _) =>
            {
                if (!isActive)
                {
                    card.BorderBrush = Surfaces.EdgeBrush(_theme, strong: false);
                    card.Background = ThemePalette.Brush(_theme.CardBg);
                }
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
                    SetCard(BuildLayout(updated, _availW, _availH));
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
            Background = ThemePalette.Brush(ThemePalette.WithAlpha(_theme.SurfaceBg, (byte)176)),
            BorderBrush = Surfaces.EdgeBrush(_theme),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(UiTokens.RadiusWindow),
            Padding = new Thickness(20),
            Margin = new Thickness(16),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = availW * 0.92,
            MaxHeight = availH * 0.88,
            Effect = new DropShadowEffect
            {
                BlurRadius = 30,
                ShadowDepth = 8,
                Opacity = 0.55,
                Color = Colors.Black
            },
            Child = root
        };
    }
}
