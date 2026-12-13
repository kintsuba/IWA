using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class AdventureMessage
{
    // These are the opening and closing characters used by Py Reboot's dialogue word wrap.
    private const string Opening = "\"'(<[`{‘“〈《≪「『【〔（＜［｛｢";
    private const string Closing = "!\"'),.:;>?]`}゜’”′″、。々＞》≫」』】〕〟゛°ゝゞヽヾ〻！），．：；＞？］｝｡｣､ﾞﾟ"
        + "ぁぃぅぇぉァィゥェォｧｨｩｪｫヵっッｯゃゅょャュョｬｭｮゎヮㇵㇶㇷㇸㇹㇺ…―ーｰ";
    private static readonly Dictionary<string, Brush> Colors = new()
    {
        ["white"] = Brush(0xFFFFFF),
        ["red"] = Brush(0xFF8080),
        ["green"] = Brush(0x7FE58C),
        ["cyan"] = Brush(0x80E8F4),
        ["yellow"] = Brush(0xFFF085),
        ["purple"] = Brush(0xDBADFF),
        ["orange"] = Brush(0xFFB969)
    };
    private readonly (string Text, string Color)[] _spans;
    private readonly bool _centerX;
    private readonly bool _centerY;
    private readonly bool _boundaryCheck;

    internal AdventureMessage(JsonNode result)
    {
        _spans = result["spans"] is JsonArray spans
            ? spans.OfType<JsonObject>()
                .Select(span => (span["text"]?.GetValue<string>() ?? "", span["color"]?.GetValue<string>() ?? ""))
                .ToArray()
            : [(result["message"]?.GetValue<string>() ?? "", "")];
        Text = string.Concat(_spans.Select(span => span.Text));
        var layout = result["message_layout"];
        _centerX = layout?["centering_x"]?.GetValue<bool>() == true;
        _centerY = layout?["centering_y"]?.GetValue<bool>() == true;
        _boundaryCheck = layout?["boundary_check"]?.GetValue<bool>() == true;
        Monospace = layout?["monospace"]?.GetValue<bool>() == true;
    }

    internal string Text { get; }
    internal bool Monospace { get; }

    internal void Display(TextBlock target, bool useWsnLayout)
    {
        target.Inlines.Clear();
        target.TextAlignment = _centerX ? TextAlignment.Center : TextAlignment.Left;
        target.VerticalAlignment = _centerY ? VerticalAlignment.Center : VerticalAlignment.Top;
        AutomationProperties.SetName(target, Text);
        int offset = 0;
        foreach (var (text, color) in _spans)
        {
            if (text.Length == 0) continue;
            string display = useWsnLayout ? WrapRun(text, offset) : text;
            var run = new Run { Text = display };
            if (Colors.TryGetValue(color, out var brush)) run.Foreground = brush;
            target.Inlines.Add(run);
            offset += text.Length;
        }
    }

    private string WrapRun(string text, int offset)
    {
        // Let XAML measure the runs at the actual font and width. Only change break
        // opportunities near punctuation, including across a change of text color.
        var display = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char current = text[i];
            int index = offset + i;
            if (index > 0)
            {
                char previous = Text[index - 1];
                bool keepGrapheme = current == '\u200D' || previous == '\u200D' ||
                    char.GetUnicodeCategory(current) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
                    or UnicodeCategory.EnclosingMark;
                if (!keepGrapheme && !char.IsWhiteSpace(previous) && !char.IsWhiteSpace(current) &&
                    (_boundaryCheck || previous > 127 || current > 127) &&
                    (Opening.Contains(previous) || Closing.Contains(current)))
                    display.Append(_boundaryCheck ? '\u2060' : '\u200B');
            }
            display.Append(current);
        }
        return display.ToString();
    }
}
