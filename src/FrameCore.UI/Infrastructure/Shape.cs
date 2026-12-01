using System.Windows;

namespace FrameCore.UI.Infrastructure;

/// <summary>
/// Corner radius carried by a control so one template serves every size (8 px buttons, 6 px small buttons).
/// Templates read it with <c>{TemplateBinding i:Shape.Radius}</c>.
/// </summary>
public static class Shape
{
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached(
        "Radius", typeof(CornerRadius), typeof(Shape), new FrameworkPropertyMetadata(new CornerRadius(8)));

    public static CornerRadius GetRadius(DependencyObject d) => (CornerRadius)d.GetValue(RadiusProperty);
    public static void SetRadius(DependencyObject d, CornerRadius value) => d.SetValue(RadiusProperty, value);

    /// <summary>Selected state of a tile (instrument, core, metric card): templates light their edge with it.</summary>
    public static readonly DependencyProperty SelectedProperty = DependencyProperty.RegisterAttached(
        "Selected", typeof(bool), typeof(Shape), new FrameworkPropertyMetadata(false));

    public static bool GetSelected(DependencyObject d) => (bool)d.GetValue(SelectedProperty);
    public static void SetSelected(DependencyObject d, bool value) => d.SetValue(SelectedProperty, value);
}
