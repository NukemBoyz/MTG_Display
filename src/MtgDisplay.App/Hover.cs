using System.Windows;
using System.Windows.Media;

namespace MtgDisplay.App;

/// <summary>
/// The background a button takes while the mouse is over it, set by the button styles in Theme.xaml. It is a property
/// of its own so that Tag stays free for what a button carries: a face with no hover brush goes blank under the
/// mouse, and a blank face only catches clicks on its text.
/// </summary>
public static class Hover
{
    public static readonly DependencyProperty BrushProperty =
        DependencyProperty.RegisterAttached("Brush", typeof(Brush), typeof(Hover), new FrameworkPropertyMetadata(null));

    public static Brush? GetBrush(DependencyObject element) => (Brush?)element.GetValue(BrushProperty);
    public static void SetBrush(DependencyObject element, Brush? value) => element.SetValue(BrushProperty, value);
}
