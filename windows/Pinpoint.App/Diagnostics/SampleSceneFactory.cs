using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pinpoint.Core.Capture;
using Pinpoint.Core.Color;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;

namespace Pinpoint.App.Diagnostics;

/// <summary>
/// Builds fictional UI backdrops for CI screenshots (no real desktop or personal info).
/// </summary>
internal static class SampleSceneFactory
{
    public static (PixelBuffer Backdrop, WindowInfoSnapshot SampleWindow) BuildDesktopBackdrop(bool english, int width = 1280, int height = 800)
    {
        var root = new Grid
        {
            Width = width,
            Height = height,
            Background = new LinearGradientBrush(
                Color.FromRgb(42, 48, 72),
                Color.FromRgb(108, 86, 78),
                new Point(0, 0),
                new Point(1, 1))
        };

        // Fictional code window behind
        var codeWindow = new Border
        {
            Width = 520,
            Height = 460,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromRgb(27, 29, 36)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 100, 90, 0),
            Padding = new Thickness(22)
        };
        var codeText = new TextBlock
        {
            Text = """
                   var spacing = 16;
                   var cornerRadius = 8;

                   void BuildLayout()
                   {
                       Header.Padding = new Thickness(20, 16, 20, 12);
                       SaveButton.CornerRadius = new CornerRadius(8);
                       SaveButton.Content = "Save Changes";
                       // Sample fictional source code
                       RenderSidebar(width: 220);
                       ApplyTheme(isDark: false);
                   }
                   """,
            Foreground = new SolidColorBrush(Color.FromRgb(186, 198, 224)),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 14,
            LineHeight = 24
        };
        codeWindow.Child = codeText;
        root.Children.Add(codeWindow);

        // Fictional Sample App window in foreground
        var appLeft = 140;
        var appTop = 140;
        var appW = 760;
        var appH = 440;
        var appWindow = BuildSampleAppWindow(english, appW, appH);
        appWindow.HorizontalAlignment = HorizontalAlignment.Left;
        appWindow.VerticalAlignment = VerticalAlignment.Top;
        appWindow.Margin = new Thickness(appLeft, appTop, 0, 0);
        root.Children.Add(appWindow);

        var buffer = ScreenshotHelper.RenderVisualToPixelBuffer(root, width, height);
        var winInfo = new WindowInfoSnapshot
        {
            WindowId = 1001,
            OwnerPid = 4242,
            OwnerName = "Sample App",
            WindowTitle = english ? "General Settings" : "通用设置",
            Bounds = new RectD(appLeft, appTop, appW, appH),
            Layer = 0,
            Alpha = 1.0
        };
        return (buffer, winInfo);
    }

    public static Border BuildSampleAppWindow(bool english, int width = 760, int height = 440)
    {
        var window = new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromRgb(245, 246, 248)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(210, 214, 222)),
            BorderThickness = new Thickness(1),
            ClipToBounds = true
        };

        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Left sidebar
        var sidebar = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(233, 235, 240)),
            Padding = new Thickness(14, 24, 14, 14)
        };
        var navStack = new StackPanel();
        var navItems = english
            ? new[] { "General", "Appearance", "Shortcuts", "Account", "Advanced" }
            : new[] { "通用", "外观", "快捷键", "账户", "高级" };
        for (var i = 0; i < navItems.Length; i++)
        {
            navStack.Children.Add(new Border
            {
                Background = i == 0 ? new SolidColorBrush(Color.FromRgb(59, 130, 246)) : Brushes.Transparent,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 4),
                Child = new TextBlock
                {
                    Text = navItems[i],
                    FontSize = 13.5,
                    FontWeight = i == 0 ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = i == 0 ? Brushes.White : new SolidColorBrush(Color.FromRgb(45, 49, 58))
                }
            });
        }
        sidebar.Child = navStack;
        Grid.SetColumn(sidebar, 0);
        layout.Children.Add(sidebar);

        // Right content
        var content = new Grid { Margin = new Thickness(28, 24, 28, 24) };
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
        header.Children.Add(new TextBlock
        {
            Text = english ? "General Settings" : "通用设置",
            FontSize = 22,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(24, 28, 36))
        });
        header.Children.Add(new TextBlock
        {
            Text = english ? "Adjust default application behavior" : "调整应用的默认行为",
            FontSize = 12.5,
            Margin = new Thickness(0, 4, 0, 0),
            Foreground = new SolidColorBrush(Color.FromRgb(107, 114, 128))
        });
        Grid.SetRow(header, 0);
        content.Children.Add(header);

        var cards = new StackPanel();
        cards.Children.Add(BuildToggleCard(english ? "Open last project on launch" : "启动时打开上次的项目", true));
        cards.Children.Add(BuildToggleCard(english ? "Check for updates automatically" : "自动检查更新", false));
        cards.Children.Add(BuildToggleCard(english ? "Show line numbers" : "显示行号", true));
        cards.Children.Add(new Border
        {
            Background = Brushes.White,
            CornerRadius = new CornerRadius(8),
            BorderBrush = new SolidColorBrush(Color.FromRgb(226, 229, 235)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 12, 16, 12),
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock
                    {
                        Text = english ? "API Key" : "API 密钥",
                        FontSize = 13,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = new SolidColorBrush(Color.FromRgb(30, 34, 42))
                    },
                    new TextBlock
                    {
                        Text = "demo-key-0000-1111-2222",
                        FontFamily = new FontFamily("Consolas"),
                        FontSize = 12,
                        Margin = new Thickness(0, 4, 0, 0),
                        Foreground = new SolidColorBrush(Color.FromRgb(107, 114, 128))
                    }
                }
            }
        });
        Grid.SetRow(cards, 1);
        content.Children.Add(cards);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        footer.Children.Add(new TextBlock
        {
            Text = english ? "Cancel" : "取消",
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 18, 0),
            Foreground = new SolidColorBrush(Color.FromRgb(90, 96, 108))
        });
        footer.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(59, 130, 246)),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(22, 8, 22, 8),
            Child = new TextBlock
            {
                Text = english ? "Save Changes" : "保存更改",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White
            }
        });
        Grid.SetRow(footer, 2);
        content.Children.Add(footer);

        Grid.SetColumn(content, 1);
        layout.Children.Add(content);

        window.Child = layout;
        return window;
    }

    private static Border BuildToggleCard(string label, bool isOn)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 13.5,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb(30, 34, 42))
        });

        var toggle = new Border
        {
            Width = 42,
            Height = 24,
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(isOn ? Color.FromRgb(34, 197, 94) : Color.FromRgb(203, 213, 225)),
            Child = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(9),
                Background = Brushes.White,
                HorizontalAlignment = isOn ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Margin = new Thickness(3)
            }
        };
        Grid.SetColumn(toggle, 1);
        grid.Children.Add(toggle);

        return new Border
        {
            Background = Brushes.White,
            CornerRadius = new CornerRadius(8),
            BorderBrush = new SolidColorBrush(Color.FromRgb(226, 229, 235)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 12, 16, 12),
            Margin = new Thickness(0, 0, 0, 10),
            Child = grid
        };
    }
}
