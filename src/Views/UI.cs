using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MyCalender;

internal static class UI
{
    public static double Clamp(double value, double min, double max) => Math.Max(min, Math.Min(max,value));

    public static SolidColorBrush Paint(string hex, double opacity = 1)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }

    public static readonly Brush Accent = Paint("#57C9FC");
    public static readonly Brush Muted = Paint("#B0B4C0");
    public static readonly Brush Panel = Paint("#2B2C30");
    public static readonly Brush Primary = Paint("#14698E");
    public static readonly string[] Palette = ["#FFFFFF","#FF655D","#FFB971","#8CE5CF","#B8D6FF","#FFE176","#E6BDFF","#FFB8DB"];

    public static TextBlock Label(string text, double size = 13, Brush? brush = null) => new()
    {
        Text = text, FontSize = size, Foreground = brush ?? Brushes.White,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };

    public static Button Button(string text, Action action, string? hint = null)
    {
        var button = new Button { Content = text, ToolTip = hint };
        button.Click += (_, _) => action();
        return button;
    }

    public static TextBlock Icon(string glyph) => new() { Text=glyph,FontSize=14,Foreground=Muted,
        FontFamily=new FontFamily("Segoe MDL2 Assets"),Width=26,VerticalAlignment=VerticalAlignment.Center };

    public static MenuItem MenuItem(ItemsControl menu, string text, Action action, bool enabled = true, string shortcut = "")
    {
        var item = new MenuItem { Header = text, IsEnabled = enabled, InputGestureText = shortcut };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
        return item;
    }

    public static void Add(Grid grid, UIElement child, int col, int row = 0)
    {
        Grid.SetColumn(child,col);
        Grid.SetRow(child,row);
        grid.Children.Add(child);
    }

    public static Window Sheet(Window owner, string title, double width, double height)
    {
        var area = SystemParameters.WorkArea;
        return new Window
        {
            Owner = owner, Title = title, Width = Math.Min(width, area.Width), Height = Math.Min(height, area.Height),
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true,
            Background = Paint("#212226"), Foreground = Brushes.White, BorderThickness = new Thickness(1),
            BorderBrush = Paint("#494B51"), FontSize = 13, FontFamily = new FontFamily("Microsoft YaHei UI"),
            UseLayoutRounding = true
        };
    }

    public static DockPanel Frame(Window window, string text, Button? accept = null)
    {
        var frame = new DockPanel { Margin = new Thickness(14,9,14,14) };
        window.Content = frame;
        var header = new DockPanel { Background = Brushes.Transparent, Margin = new Thickness(0,0,0,10) };
        header.MouseLeftButtonDown += (_,e) => { if (e.LeftButton == MouseButtonState.Pressed) window.DragMove(); };
        DockPanel.SetDock(header,Dock.Top);
        frame.Children.Add(header);
        var close = accept ?? Button("×", window.Close, "关闭");
        close.FontSize = 15;
        close.Padding = new Thickness(7,2,7,2);
        DockPanel.SetDock(close,Dock.Right);
        header.Children.Add(close);
        header.Children.Add(Label(text,14));
        return frame;
    }

    public static Brush WidgetInk(Color color) =>
        color.R*.299+color.G*.587+color.B*.114>155 ? Paint("#343638") : Brushes.White;

    public static void PositionWidget(Window sheet,double x,double y)
    {
        var dpi=VisualTreeHelper.GetDpi(sheet.Owner).DpiScaleX;
        var area=System.Windows.Forms.Screen.FromPoint(
            new System.Drawing.Point((int)(x*dpi),(int)(y*dpi))).WorkingArea;
        sheet.Left=Clamp(x,area.Left/dpi,area.Right/dpi-sheet.Width);
        sheet.Top=Clamp(y,area.Top/dpi,area.Bottom/dpi-sheet.Height);
    }

    public static void Near(Window window, FrameworkElement anchor)
    {
        var origin = anchor.PointToScreen(new Point());
        var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)origin.X,(int)origin.Y));
        var area = screen.WorkingArea;
        var scale = VisualTreeHelper.GetDpi(anchor).DpiScaleX;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = Clamp(origin.X / scale, area.Left / scale, Math.Max(area.Left / scale, area.Right / scale - window.Width));
        window.Top = Clamp(origin.Y / scale, area.Top / scale, Math.Max(area.Top / scale, area.Bottom / scale - window.Height));
    }
}

