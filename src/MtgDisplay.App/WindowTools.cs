using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MtgDisplay.App;

public static class WindowTools
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    /// <summary>A dark title bar to go with the dark window (Windows 10 2004 and later; older ones keep the light bar).</summary>
    public static void DarkTitleBar(Window window)
    {
        void Apply()
        {
            int on = 1;
            _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, 20, ref on, sizeof(int));
        }
        if (new WindowInteropHelper(window).Handle != IntPtr.Zero) Apply();
        else window.SourceInitialized += (_, _) => Apply();
    }

    /// <summary>Saves what a window shows as a PNG.</summary>
    /// <param name="scale">1 saves one pixel per unit; 2 saves a picture twice as wide and tall, drawn sharp, not stretched.</param>
    public static void SavePng(Window window, string path, double scale = 1)
    {
        if (window.Content is not FrameworkElement root || root.ActualWidth < 1 || root.ActualHeight < 1) return;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * scale), (int)Math.Ceiling(root.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(window.Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            context.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var file = File.Create(path);
        encoder.Save(file);
    }

    /// <summary>Tests answer questions through this instead of a dialog nobody is there to click.</summary>
    public static Func<string, bool>? ConfirmOverride { get; set; }

    /// <summary>A yes/no question in the app's own look. The safe answer is the default.</summary>
    public static bool Confirm(Window owner, string title, string message, string yes, bool danger = false)
    {
        if (ConfirmOverride != null) return ConfirmOverride(title);
        var dialog = new Window
        {
            Owner = owner, Title = title, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.Height, Width = 480, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            Style = (Style)Application.Current.Resources["AppWindow"],
        };
        dialog.Background = (Brush)Application.Current.Resources["PanelBg"];
        DarkTitleBar(dialog);
        var heading = new TextBlock { Text = title, Style = (Style)Application.Current.Resources["Heading"], TextWrapping = TextWrapping.Wrap };
        var body = new TextBlock { Text = message, Style = (Style)Application.Current.Resources["Dim"], TextWrapping = TextWrapping.Wrap, FontSize = 15, Margin = new Thickness(0, 10, 0, 22), LineHeight = 22 };
        var no = new Button { Content = "Cancel", IsCancel = true, IsDefault = true, MinWidth = 110 };
        var ok = new Button { Content = yes, MinWidth = 130, Margin = new Thickness(10, 0, 0, 0), Style = (Style)Application.Current.Resources[danger ? "Danger" : "Primary"] };
        ok.Click += (_, _) => dialog.DialogResult = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { no, ok } };
        dialog.Content = new StackPanel { Margin = new Thickness(24), Children = { heading, body, buttons } };
        return dialog.ShowDialog() == true;
    }
}
