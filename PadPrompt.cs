using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Globalization;
using System.Text.RegularExpressions;
using Windows.Foundation;
using System.Xml.Linq;
using ShapePath = Microsoft.UI.Xaml.Shapes.Path;

namespace IWA;

// A reusable shortcut marker. The accessible button name and click callback
// do not change when switching between keyboard/mouse and gamepad.
internal sealed class PadPrompt
{
    private readonly Button _button;
    private readonly PadAction _action;
    private readonly Canvas _badge;
    private readonly ShapePath _shape;
    private static readonly Dictionary<string, string> PathData = new(StringComparer.Ordinal);
    private readonly StackPanel _content;
    private readonly double _originalWidth;

    internal PadPrompt(Button button, PadAction action)
    {
        _button = button;
        _action = action;
        _originalWidth = button.Width;
        var original = button.Content;
        if (original is string title && string.IsNullOrEmpty(AutomationProperties.GetName(button)))
            AutomationProperties.SetName(button, title);
        var text = original as UIElement ?? new TextBlock
        {
            Text = original?.ToString() ?? "", FontFamily = button.FontFamily,
            FontSize = button.FontSize, FontWeight = button.FontWeight,
            CharacterSpacing = button.CharacterSpacing,
            VerticalAlignment = VerticalAlignment.Center
        };
        // Text-only button padding includes an optical offset. Putting an icon in
        // the same padded content shifts its geometric center downward as well.
        // Center the shared row instead, and compensate only the Mincho caption.
        var padding = button.Padding;
        double vertical = (padding.Top + padding.Bottom) / 2;
        button.Padding = new Thickness(padding.Left, vertical, padding.Right, vertical);
        if (text is TextBlock caption)
        {
            bool primary = caption.FontWeight.Weight >= 600;
            caption.RenderTransform = new TranslateTransform
                { Y = Math.Round(caption.FontSize * (primary ? .22 : .15), 1) };
        }
        button.Content = null;
        // The SVG tile preserves the original 64-unit coordinate system and
        // padding. Draw the path at the requested size, not a scaled bitmap.
        double size = Math.Ceiling(Math.Max(25, (button.FontSize * .77 + 8) / .75));
        _shape = new ShapePath { Stretch = Stretch.None, IsHitTestVisible = false };
        _badge = new Canvas
        {
            Width = size, Height = size, Children = { _shape },
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Visibility = Visibility.Collapsed, IsHitTestVisible = false
        };
        AutomationProperties.SetAccessibilityView(_badge, AccessibilityView.Raw);
        _content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center, Children = { _badge, text } };
        button.Content = _content;
        button.IsEnabledChanged += (_, _) => _badge.Opacity = _badge.Visibility == Visibility.Collapsed ? 0 : button.IsEnabled ? 1 : .5;
    }

    internal static Geometry ReadGeometry(string name, double scale)
    {
        if (!PathData.TryGetValue(name, out var data))
        {
            // Only the bundled, single-path monochrome SVGs are accepted. Never
            // parse SVG markup as XAML or load arbitrary external resources.
            var file = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "PadPrompts", name);
            var svg = XDocument.Load(file).Root!;
            XNamespace ns = "http://www.w3.org/2000/svg";
            var path = svg.Descendants(ns + "path").Single();
            data = (string?)path.Attribute("d") ?? throw new InvalidDataException("Missing icon geometry");
            PathData.Add(name, data);
        }
        // The vendored SVGs use absolute M/L/Q commands only. WinUI's XAML
        // parser does not reliably accept SVG's repeated quadratic coordinates.
        // Scale coordinates before drawing so no intermediate bitmap is scaled.
        // Construct native curves directly, retaining SVG's nonzero fill rule
        // and implicit closing of each filled subpath.
        var tokens = Regex.Matches(data, @"[MLQ]|-?(?:\d+(?:\.\d*)?|\.\d+)")
            .Select(match => match.Value).ToArray();
        if (Regex.IsMatch(data, @"[^MLQ0-9.\- ,\r\n\t]"))
            throw new InvalidDataException("Unsupported icon path command");
        var geometry = new PathGeometry { FillRule = FillRule.Nonzero };
        PathFigure? figure = null;
        int i = 0;
        string command = "";
        double ReadNumber() => double.Parse(tokens[i++], CultureInfo.InvariantCulture);
        Point ReadPoint() => new(ReadNumber() * scale, ReadNumber() * scale);
        while (i < tokens.Length)
        {
            if (tokens[i] is "M" or "L" or "Q") command = tokens[i++];
            switch (command)
            {
                case "M":
                    figure = new PathFigure { StartPoint = ReadPoint(), IsClosed = true, IsFilled = true };
                    geometry.Figures.Add(figure);
                    command = "L";
                    break;
                case "L" when figure is not null:
                    figure.Segments.Add(new LineSegment { Point = ReadPoint() });
                    break;
                case "Q" when figure is not null:
                    figure.Segments.Add(new QuadraticBezierSegment { Point1 = ReadPoint(), Point2 = ReadPoint() });
                    break;
                default: throw new InvalidDataException("Invalid icon path");
            }
        }
        return geometry;
    }

    internal void SetProfile(PadButtonProfile? profile)
    {
        string? icon = profile?.IconName(_action);
        bool visible = icon is not null;
        _shape.Fill = _button.Foreground;
        _shape.Data = visible ? ReadGeometry(icon!, _badge.Width / 64) : null;
        _badge.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        // Detach hidden visuals as well as collapsing them: compact status-bar
        // buttons otherwise can briefly retain the old badge at their former bounds.
        if (!visible) _content.Children.Remove(_badge);
        else if (!_content.Children.Contains(_badge)) _content.Children.Insert(0, _badge);
        _badge.Opacity = !visible ? 0 : _button.IsEnabled ? 1 : .5;
        _content.Spacing = !visible ? 0 : 2;
        _button.Width = !visible ? _originalWidth : double.NaN;
        _content.InvalidateMeasure();
        _button.InvalidateMeasure();
    }
}
