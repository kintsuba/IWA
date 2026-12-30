using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace IWA;

// Forms use the anticipated input, not the available reader width. Measure the
// active font once when the controls are constructed; long live values scroll.
internal static class FormSizing
{
    internal static double TextWidth(string sample, FontFamily family, double size)
    {
        var label = new TextBlock { Text = sample, FontFamily = family, FontSize = size, TextWrapping = TextWrapping.NoWrap };
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Ceiling(label.DesiredSize.Width);
    }

    internal static double Entry(TextBox entry, string example, bool shortValue = false)
    {
        // The native clear button is visible while editing; short numeric fields
        // must still show every digit, including at the maximum valid value.
        double chrome = shortValue ? 48 : 36;
        double width = Math.Max(72, TextWidth(example, entry.FontFamily, entry.FontSize) + entry.Padding.Left + entry.Padding.Right + chrome);
        entry.MinWidth = 0;
        entry.MaxWidth = width;
        return width;
    }

    internal static double Selector(ComboBox selector, IEnumerable<string>? options = null, string? variableExample = null)
    {
        double width = (options ?? selector.Items.OfType<string>()).Select(value => TextWidth(value, selector.FontFamily, selector.FontSize)).DefaultIfEmpty(0).Max();
        if (variableExample is not null) width = Math.Min(width, TextWidth(variableExample, selector.FontFamily, selector.FontSize));
        if (width <= 0 && variableExample is not null) width = TextWidth(variableExample, selector.FontFamily, selector.FontSize);
        selector.MinWidth = 0;
        selector.MaxWidth = Math.Max(96, width + selector.Padding.Left + selector.Padding.Right + 38);
        return selector.MaxWidth;
    }

    // XAML centers a stretched element whose MaxWidth is smaller than its slot.
    // A capped column gives the same responsive width without moving the input
    // away from its left-aligned label.
    internal static FrameworkElement LeftField(FrameworkElement field)=>
        !double.IsFinite(field.MaxWidth)?field:new Grid
        {
            ColumnDefinitions={new ColumnDefinition { MaxWidth=field.MaxWidth }},
            Children={field}
        };
}
