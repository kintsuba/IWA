using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace IWA;

// The compatibility layout preserves the original logical selection bars.
// Normal mode uses a readable list with the scenario's explicit column count.
internal sealed class AdventureChoicePanel : Panel
{
    private const int ClassicRowHeight = 25;
    internal static readonly Color ClassicBackground = Color.FromArgb(166, 35, 29, 46);
    private static readonly SolidColorBrush Clear = new(Color.FromArgb(0, 0, 0, 0));
    private static readonly SolidColorBrush TextColor = new(Color.FromArgb(255, 250, 243, 230));
    private static readonly SolidColorBrush MarkerColor = new(Color.FromArgb(255, 228, 198, 140));
    private static readonly LinearGradientBrush FocusFill = Gradient(0x009C743C, 0xB09C743C, 0x607C5C35, 0x0054412A);
    private static readonly LinearGradientBrush PressedFill = Gradient(0x009C743C, 0xD09C743C, 0x887C5C35, 0x0054412A);
    private bool _classic;
    private int? _preferredColumns;
    private double _modernScale = 1;

    internal static LinearGradientBrush Backdrop() =>
        Gradient(0x002A2521, 0xF5221E1B, 0xF5221E1B, 0x002A2521, .025, .975);

    internal static LinearGradientBrush Edge() =>
        Gradient(0x00AE9466, 0x80AE9466, 0x60AE9466, 0x00AE9466, .10, .90);

    private static LinearGradientBrush Gradient(uint start, uint inner, uint outer, uint end,
        double innerOffset = .04, double outerOffset = .68)
    {
        var brush = new LinearGradientBrush { StartPoint = new(0, .5), EndPoint = new(1, .5) };
        brush.GradientStops.Add(new GradientStop { Offset = 0, Color = ColorFromArgb(start) });
        brush.GradientStops.Add(new GradientStop { Offset = innerOffset, Color = ColorFromArgb(inner) });
        brush.GradientStops.Add(new GradientStop { Offset = outerOffset, Color = ColorFromArgb(outer) });
        brush.GradientStops.Add(new GradientStop { Offset = 1, Color = ColorFromArgb(end) });
        return brush;
    }

    private static Color ColorFromArgb(uint argb) =>
        Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    internal void SetClassicLayout(bool classic)
    {
        if (_classic == classic) return;
        _classic = classic;
        // WinUI caches visual-state resources in an applied Button template.
        // Create new controls for the other mode rather than replacing those
        // cached resources and content in-place. Choice identity stays the same.
        var rows = Children.OfType<Button>()
            .Select(button => ((ChoiceDescriptor)button.Tag, button.IsEnabled, button.FocusState)).ToArray();
        Children.Clear();
        foreach (var (descriptor, enabled, focus) in rows)
        {
            var button = AddChoice(descriptor);
            button.IsEnabled = enabled;
            if (enabled && focus != FocusState.Unfocused)
                button.Focus(FocusState.Programmatic);
        }
        InvalidateMeasure();
    }

    // If a scenario requires a scaled logical table, counteract that transform for
    // choices so their normal-mode text is sized in effective screen pixels.
    internal void SetModernScale(double scale)
    {
        if (Math.Abs(scale - _modernScale) < .0001) return;
        _modernScale = scale;
        if (_classic) return;
        foreach (var button in Children.OfType<Button>()) SizeModern(button);
        InvalidateMeasure();
    }

    private sealed record ChoiceDescriptor(string Caption, Action Click, string? AutomationId, string? HelpText, bool Defeat);

    internal Button AddChoice(string caption, Action click, string? automationId = null, string? helpText = null,
        bool defeat = false) => AddChoice(new ChoiceDescriptor(caption, click, automationId, helpText, defeat));

    private Button AddChoice(ChoiceDescriptor descriptor)
    {
        var button = descriptor.Defeat
            ? LedgerTheme.Button(descriptor.Caption, LedgerTheme.ButtonRole.Standard, descriptor.Click, descriptor.Caption)
            : LedgerTheme.Button(descriptor.Caption, descriptor.Click, primary: true, accessibleName: descriptor.Caption);
        button.Tag = descriptor;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.VerticalAlignment = VerticalAlignment.Stretch;
        if (descriptor.AutomationId is { } id) AutomationProperties.SetAutomationId(button, id);
        if (descriptor.HelpText is { } help) AutomationProperties.SetHelpText(button, help);
        if (descriptor.Defeat && _classic)
            button.Content = new TextBlock { Text = descriptor.Caption, Foreground = LedgerTheme.Ivory,
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        else
            SetCaption(button, descriptor.Caption);
        Children.Add(button);
        return button;
    }

    private void SetCaption(Button button, string caption)
    {
        if (_classic)
        {
            // Keep the same original Button defaults and logical selection bars.
            button.Content = new Viewbox
            {
                Child = new TextBlock { Text = caption, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.NoWrap },
                StretchDirection = StretchDirection.DownOnly
            };
            button.MinWidth = button.MinHeight = 0;
            button.Padding = new Thickness(0);
            button.CornerRadius = new CornerRadius(0);
            button.Background = new SolidColorBrush(ClassicBackground);
            return;
        }

        button.FontFamily = UiFonts.For(FontRole.Choice);
        button.FontWeight = Microsoft.UI.Text.FontWeights.Normal;
        button.CharacterSpacing = 0;
        button.ClearValue(FrameworkElement.MinWidthProperty);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        // In an authored multi-column row a very long label can span several
        // viewport heights. Keep short neighbours visible at the start of that row.
        bool multiColumn = (_preferredColumns ?? 1) > 1;
        button.VerticalContentAlignment = multiColumn ? VerticalAlignment.Top : VerticalAlignment.Center;
        button.CornerRadius = new CornerRadius(0);
        var marker = new TextBlock
        {
            Text = "›", Foreground = MarkerColor, Opacity = 0,
            VerticalAlignment = multiColumn ? VerticalAlignment.Top : VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        AutomationProperties.SetAccessibilityView(marker, AccessibilityView.Raw);
        var text = new TextBlock
        {
            Text = caption, TextAlignment = TextAlignment.Left, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        var content = new Grid();
        content.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new());
        Grid.SetColumn(text, 1);
        content.Children.Add(marker);
        content.Children.Add(text);
        button.Content = content;
        SizeModern(button);
        // High contrast gets the ordinary system control colours and a system focus frame.
        if (LedgerTheme.UseContrastTheme)
        {
            button.ClearValue(Control.BackgroundProperty);
            button.ClearValue(Control.ForegroundProperty);
            button.ClearValue(Control.BorderBrushProperty);
            button.BorderThickness = new Thickness(1);
            button.UseSystemFocusVisuals = true;
            foreach (string key in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed",
                     "ButtonBackgroundDisabled", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed",
                     "ButtonBorderBrushDisabled", "ButtonForegroundPointerOver", "ButtonForegroundPressed",
                     "ButtonForegroundDisabled" })
                button.Resources.Remove(key);
            return;
        }
        button.UseSystemFocusVisuals = false;
        button.BorderThickness = new Thickness(0);
        button.BorderBrush = Clear;
        button.Background = Clear;
        button.Foreground = TextColor;
        button.Resources["ButtonBackgroundPointerOver"] = FocusFill;
        button.Resources["ButtonBackgroundPressed"] = PressedFill;
        button.Resources["ButtonBackgroundDisabled"] = Clear;
        button.Resources["ButtonBorderBrushPointerOver"] = Clear;
        button.Resources["ButtonBorderBrushPressed"] = Clear;
        button.Resources["ButtonBorderBrushDisabled"] = Clear;
        button.Resources["ButtonForegroundPointerOver"] = TextColor;
        button.Resources["ButtonForegroundPressed"] = TextColor;
        button.Resources["ButtonForegroundDisabled"] = new SolidColorBrush(Color.FromArgb(255, 177, 169, 156));
        button.GotFocus += OnFocusChanged;
        button.LostFocus += OnFocusChanged;
        button.PointerEntered += OnPointerEntered;
        button.PointerExited += OnPointerExited;
        UpdateFocus(button);
    }

    private void SizeModern(Button button)
    {
        button.FontSize = UiFonts.Size(FontRole.Choice, 26) * _modernScale;
        button.MinHeight = 40 * _modernScale;
        // Yu Mincho's visible glyphs sit slightly above the centre of its line box.
        // Offset the contents at this control only, without increasing the row height.
        button.Padding = new Thickness(10 * _modernScale, 6 * _modernScale, 10 * _modernScale, 0);
        if (button.Content is Grid { Children.Count: 2 } grid &&
            grid.Children[0] is TextBlock marker && grid.Children[1] is TextBlock text)
        {
            marker.FontSize = 24 * _modernScale;
            marker.Width = 22 * _modernScale;
            text.FontSize = button.FontSize;
            text.Margin = new Thickness(5 * _modernScale, 0, 0, 0);
        }
    }

    private void OnFocusChanged(object sender, RoutedEventArgs args) => UpdateFocus((Button)sender);
    private void OnPointerEntered(object sender, PointerRoutedEventArgs args) => ShowMarker((Button)sender, true);
    private void OnPointerExited(object sender, PointerRoutedEventArgs args) => UpdateFocus((Button)sender);
    private void UpdateFocus(Button button)
    {
        if (_classic || LedgerTheme.UseContrastTheme) return;
        bool focused = button.FocusState != FocusState.Unfocused;
        button.Background = focused ? FocusFill : Clear;
        ShowMarker(button, focused);
    }
    private static void ShowMarker(Button button, bool visible)
    {
        if (button.Content is Grid { Children.Count: 2 } grid && grid.Children[0] is TextBlock marker)
            marker.Opacity = visible ? 1 : 0;
    }

    private Size LayoutClassic(bool arrange)
    {
        // Hidden choices can leave a partially filled row. Keep the authored column count.
        int columns = _preferredColumns ?? 1;
        int width = DialogueLines.WindowWidth / columns;
        int remainder = DialogueLines.WindowWidth % columns;
        for (int i = 0; i < Children.Count; i++)
        {
            int column = i % columns;
            int cellWidth = width + (column < remainder ? 1 : 0);
            if (arrange)
                Children[i].Arrange(new Rect(column * width + Math.Min(column, remainder),
                    i / columns * ClassicRowHeight, cellWidth, ClassicRowHeight));
            else
                Children[i].Measure(new Size(cellWidth, ClassicRowHeight));
        }
        int rows = Children.Count == 0 ? 0 : (Children.Count - 1) / columns + 1;
        return new Size(DialogueLines.WindowWidth, rows * ClassicRowHeight);
    }

    internal void SetPreferredColumns(int? columns)
    {
        if (_preferredColumns == columns) return;
        _preferredColumns = columns;
        InvalidateMeasure();
    }

    private readonly List<double> _rowHeights = [];
    protected override Size MeasureOverride(Size availableSize)
    {
        _rowHeights.Clear();
        if (_classic) return LayoutClassic(arrange: false);
        int columns = _preferredColumns ?? 1;
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : DialogueLines.WindowWidth;
        double cellWidth = Math.Max(0, width / columns);
        for (int start = 0; start < Children.Count; start += columns)
        {
            double rowHeight = 0;
            for (int i = start; i < Math.Min(Children.Count, start + columns); i++)
            {
                Children[i].Measure(new Size(cellWidth, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, Children[i].DesiredSize.Height);
            }
            _rowHeights.Add(rowHeight);
        }
        return new Size(width, _rowHeights.Sum());
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_classic)
        {
            LayoutClassic(arrange: true);
            return finalSize;
        }
        int columns = _preferredColumns ?? 1;
        double width = finalSize.Width / columns;
        double y = 0;
        for (int row = 0; row < _rowHeights.Count; row++)
        {
            double height = _rowHeights[row];
            for (int i = row * columns; i < Math.Min(Children.Count, (row + 1) * columns); i++)
                Children[i].Arrange(new Rect((i % columns) * width, y, width, height));
            y += height;
        }
        return finalSize;
    }
}
