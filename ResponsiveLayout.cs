using Microsoft.UI.Xaml;
using Windows.Foundation;

namespace IWA;

/// <summary>Viewport decisions in effective pixels, independent of DPI and of the current column widths.</summary>
internal static class ResponsiveLayout
{
    internal const double SmallWidth = 640;
    internal const double LargeWidth = 1008;
    internal const double ShortHeight = 600;
    // A last-resort floor for extremely short windows, not a preferred page height.
    // Adventure has an independent logical canvas and still uses its own height floor.
    internal const double MinimumPageHeight = 480;

    internal static double Width(FrameworkElement owner, double allocated) =>
        Math.Min(Math.Max(0, allocated), owner.XamlRoot?.Size.Width ?? double.PositiveInfinity);

    internal static double Height(FrameworkElement owner, double allocated) =>
        Math.Min(Math.Max(0, allocated), owner.XamlRoot?.Size.Height ?? double.PositiveInfinity);

    internal static bool CanSplit(FrameworkElement owner, double allocated, double leftMinimum, double rightMinimum, double gap = 0) =>
        (owner.XamlRoot?.Size.Width ?? allocated) > SmallWidth && Width(owner, allocated) >= leftMinimum + rightMinimum + gap;

    internal static double TextWidth(FontRole role, double nominal) => Math.Max(nominal, UiFonts.Size(role, nominal));

    internal static double InnCardLimit(FrameworkElement owner) =>
        Math.Clamp(((owner.XamlRoot?.Size.Height ?? 640) - 250) / 4.25, CardFace.DefaultWidth, 176);

    internal static bool FitsRow(double allocated, double gap, params FrameworkElement[] controls)
    {
        double required = gap * Math.Max(0, controls.Length - 1);
        foreach (var control in controls)
        {
            control.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            required += control.DesiredSize.Width;
        }
        return allocated >= required;
    }
}
