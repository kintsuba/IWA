using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace IWA;

// Measure against the dialogue viewport, not the outer window or the choice count.
internal sealed class AdventureChoicePanel : Panel
{
    private const double Gap = 8;
    private const double PreferredButtonWidth = 104;
    private const int ClassicRowHeight = 25;
    internal static readonly Windows.UI.Color ClassicBackground = Windows.UI.Color.FromArgb(166, 35, 29, 46);
    private bool _classic;
    private int? _preferredColumns;
    private bool _equalColumns;
    private readonly List<Row> _rows = [];

    internal void SetClassicLayout(bool classic)
    {
        if (_classic == classic) return;
        _classic = classic;
        foreach (var button in Children.OfType<Button>())
            SetCaption(button, Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(button));
        InvalidateMeasure();
    }

    internal void SetCaption(Button button, string caption)
    {
        var text = new TextBlock
        {
            Text = caption, TextAlignment = TextAlignment.Center,
            TextWrapping = _classic ? TextWrapping.NoWrap : TextWrapping.Wrap
        };
        // Shrink long labels inside the fixed bar without changing the hit target.
        button.Content = _classic
            ? new Viewbox { Child = text, StretchDirection = StretchDirection.DownOnly }
            : text;
        if (_classic)
        {
            button.MinWidth = button.MinHeight = 0;
            button.Padding = new Thickness(0);
            button.CornerRadius = new CornerRadius(0);
            button.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(ClassicBackground);
        }
        else
        {
            button.ClearValue(MinWidthProperty);
            button.MinHeight = 44;
            button.Padding = new Thickness(14, 9, 14, 5);
            button.CornerRadius = new CornerRadius(2);
            LedgerTheme.ApplyRaisedButtonPalette(button, primary: true);
        }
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

    protected override Size MeasureOverride(Size availableSize)
    {
        _rows.Clear();
        if (_classic) return LayoutClassic(arrange: false);
        double availableWidth = availableSize.Width;
        int columns = _preferredColumns is int requested ? Math.Min(requested, Math.Max(1, Children.Count)) : int.MaxValue;
        _equalColumns = _preferredColumns.HasValue && columns > 1 && double.IsFinite(availableWidth);
        if (_equalColumns)
            columns = Math.Max(1, Math.Min(columns, (int)((availableWidth + Gap) / (PreferredButtonWidth + Gap))));
        double columnWidth = _equalColumns ? Math.Max(0, (availableWidth - (columns - 1) * Gap) / columns) : 0;

        var row = new Row();
        foreach (var child in Children)
        {
            // First measure the natural width; the second measure wraps long labels within the slot.
            child.Measure(new Size(_equalColumns ? columnWidth : availableWidth, double.PositiveInfinity));
            double width = _equalColumns ? columnWidth : Math.Min(availableWidth, Math.Max(PreferredButtonWidth, child.DesiredSize.Width));
            if (row.Cells.Count > 0 && (row.Cells.Count >= columns || row.Width + Gap + width > availableWidth + .01))
            {
                _rows.Add(row);
                row = new Row();
            }
            child.Measure(new Size(width, double.PositiveInfinity));
            row.Width += (row.Cells.Count > 0 ? Gap : 0) + width;
            row.Height = Math.Max(row.Height, child.DesiredSize.Height);
            row.Cells.Add((child, width));
        }
        if (row.Cells.Count > 0) _rows.Add(row);
        double height = _rows.Sum(r => r.Height) + Math.Max(0, _rows.Count - 1) * Gap;
        double desiredWidth = _equalColumns ? availableWidth : (_rows.Count == 0 ? 0 : _rows.Max(r => r.Width));
        return new Size(desiredWidth, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_classic)
        {
            LayoutClassic(arrange: true);
            return finalSize;
        }
        double y = 0;
        foreach (var row in _rows)
        {
            double x = _equalColumns ? 0 : Math.Max(0, (finalSize.Width - row.Width) / 2);
            foreach (var (child, width) in row.Cells)
            {
                child.Arrange(new Rect(x, y, Math.Max(0, Math.Min(width, finalSize.Width - x)), row.Height));
                x += width + Gap;
            }
            y += row.Height + Gap;
        }
        return finalSize;
    }

    private sealed class Row
    {
        internal readonly List<(UIElement Child, double Width)> Cells = [];
        internal double Width;
        internal double Height;
    }
}
