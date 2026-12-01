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
}
