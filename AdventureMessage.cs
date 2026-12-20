using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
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
        ["orange"] = Brush(0xFFB969),
        ["light_gray"] = Brush(0xC8C4CC),
        ["dark_gray"] = Brush(0x958D9B)
    };
    private sealed class Span(string text, string color, JsonArray? glyph, int scale = 1)
    {
        internal string Text { get; } = text;
        internal string Color { get; } = color;
        internal JsonArray? Glyph { get; set; } = glyph;
        internal ImageSource? Image { get; set; }
        internal int Scale { get; } = scale;
        internal bool Native => Image is Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap bitmap &&
            (bitmap.PixelWidth > 24 * Scale || bitmap.PixelHeight > 24 * Scale);
    }

    private readonly Span[] _spans;
    internal bool HasImages => _spans.Any(span => span.Image is not null);
    private readonly bool _centerX;
    private readonly bool _centerY;
    private readonly bool _boundaryCheck;

    internal AdventureMessage(JsonNode result)
    {
        _spans = result["spans"] is JsonArray spans
            ? spans.OfType<JsonObject>()
                .Select(span => new Span(span["text"]?.GetValue<string>() ?? "", span["color"]?.GetValue<string>() ?? "",
                    span["glyph_image"] as JsonArray,
                    span["glyph_scale"] is JsonValue scale && scale.TryGetValue<int>(out int factor) && factor == 2 ? 2 : 1))
                .ToArray()
            : [new Span(result["message"]?.GetValue<string>() ?? "", "", null)];
        Text = string.Concat(_spans.Select(span => span.Text));
        var layout = result["message_layout"];
        _centerX = layout?["centering_x"]?.GetValue<bool>() == true;
        _centerY = layout?["centering_y"]?.GetValue<bool>() == true;
        _boundaryCheck = layout?["boundary_check"]?.GetValue<bool>() == true;
        Monospace = layout?["monospace"]?.GetValue<bool>() == true;
    }

    internal string Text { get; }
    internal bool Monospace { get; }
    // The log displays one-line thumbnails, not the dialogue surface. Keep the authored
    // colors and fallback text without retaining a full 2× backing raster for every entry.
    internal AdventureMessage ForLog() => _spans.Any(span => span.Native) ? new AdventureMessage(this) : this;

    private AdventureMessage(AdventureMessage original)
    {
        Text = original.Text;
        Monospace = original.Monospace;
        _centerX = original._centerX;
        _centerY = original._centerY;
        _boundaryCheck = original._boundaryCheck;
        _spans = original._spans.Select(span => span.Native && span.Image is WriteableBitmap image
            ? new Span(span.Text, span.Color, null) { Image = ScenarioImages.Thumbnail(image, 48) }
            : span).ToArray();
    }

    private HashSet<int>? DialogueBreaks(bool portrait, FontFamily family, double size)
    {
        // Explicit WSN kinsoku needs the actual break opportunities in WrapRun.
        if (_boundaryCheck) return null;
        Dictionary<int, int>? images = null;
        int offset = 0;
        foreach (var span in _spans)
        {
            if (span.Image is not null && span.Text.Length > 0)
                (images ??= new())[offset] = span.Text.Length;
            offset += span.Text.Length;
        }
        var breaks = DialogueLines.Breaks(Text, portrait, images);
        if (breaks.Count == 0) return null;

        // A proportional W can be almost twice the width of a half-width cell.
        // Don't force a second break immediately after WinUI wrapped a wide line.
        var probe = new TextBlock { FontFamily = family, FontSize = size, TextWrapping = TextWrapping.NoWrap };
        double available = DialogueLines.WindowWidth - 2 * DialogueLines.Inset - (portrait ? DialogueLines.PortraitInset : 0);
        int start = 0;
        bool naturalWrap = false;
        foreach (int end in breaks.Order().ToArray())
        {
            int newline = Text.LastIndexOfAny(['\r', '\n'], end - 1, end - start);
            if (newline >= 0)
            {
                start = newline + 1;
                naturalWrap = false;
            }
            if (!naturalWrap)
            {
                probe.Text = Text[start..end];
                probe.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
                naturalWrap = probe.DesiredSize.Width > available;
            }
            if (naturalWrap) breaks.Remove(end);
            start = end;
        }
        return breaks;
    }

    internal bool HasGlyphOnlyAnnotationLine()
    {
        if (!_spans.Any(span => span.Image is null && span.Text.Any(c => !char.IsWhiteSpace(c)))) return false;
        bool glyph = false, ink = false;
        foreach (var span in _spans)
        {
            if (span.Image is not null)
            {
                glyph |= !span.Native;
                ink |= span.Native;
                continue;
            }
            foreach (char c in span.Text)
            {
                if (c == '\n')
                {
                    if (glyph && !ink) return true;
                    glyph = ink = false;
                }
                else if (!char.IsWhiteSpace(c)) ink = true;
            }
        }
        return glyph && !ink;
    }

    internal void Display(TextBlock target, bool useWsnLayout, bool portrait)
    {
        target.Inlines.Clear();
        target.TextAlignment = _centerX ? TextAlignment.Center : TextAlignment.Left;
        target.VerticalAlignment = _centerY ? VerticalAlignment.Center : VerticalAlignment.Top;
        AutomationProperties.SetName(target, Text);
        AppendInlines(target.Inlines, target.FontSize, useWsnLayout, breaks: DialogueBreaks(portrait, target.FontFamily, target.FontSize));
    }

    internal async Task DecodeGlyphsAsync(CancellationToken cancellation)
    {
        foreach (var span in _spans)
        {
            cancellation.ThrowIfCancellationRequested();
            var data = span.Glyph;
            span.Glyph = null; // The log keeps the decoded image, not its JSON payload.
            if (data is not { Count: > 0 and <= 2097152 }) continue;
            var bytes = new byte[data.Count];
            int i = 0;
            foreach (var value in data)
            {
                if (value is not JsonValue number || !number.TryGetValue<byte>(out bytes[i])) break;
                i++;
            }
            if (i != bytes.Length) continue;
            try
            {
                using var buffer = new MemoryStream(bytes, writable: false);
                var bitmap = await ScenarioImages.ReadCardArtAsync(buffer, 128, maxEdge: 1024);
                cancellation.ThrowIfCancellationRequested();
                span.Image = bitmap;
            }
            catch (Exception) when (!cancellation.IsCancellationRequested) { } // Keep the text fallback.
        }
    }

    internal void Display(RichTextBlock target, bool useWsnLayout, bool portrait,
        Action<FrameworkElement, Image, double, double>? placeNative = null)
    {
        target.Blocks.Clear();
        target.TextAlignment = _centerX ? TextAlignment.Center : TextAlignment.Left;
        target.VerticalAlignment = _centerY ? VerticalAlignment.Center : VerticalAlignment.Top;
        AutomationProperties.SetName(target, Text);
        var paragraph = new Paragraph();
        AppendInlines(paragraph.Inlines, target.FontSize, useWsnLayout, placeNative: placeNative, breaks: DialogueBreaks(portrait, target.FontFamily, target.FontSize));
        target.Blocks.Add(paragraph);
    }

    internal void AppendInlines(InlineCollection target, double size, bool wrap = false, bool trim = false,
        Action<FrameworkElement, Image, double, double>? placeNative = null, HashSet<int>? breaks = null)
    {
        int start = trim ? Text.Length - Text.TrimStart('\r', '\n').Length : 0;
        int end = trim ? Text.TrimEnd().Length : Text.Length;
        int offset = 0;
        foreach (var span in _spans)
        {
            int lo = Math.Max(start, offset);
            int hi = Math.Min(end, offset + span.Text.Length);
            if (hi > lo)
            {
                string part = span.Text[(lo - offset)..(hi - offset)];
                if (breaks?.Contains(lo) == true) target.Add(new LineBreak());
                if (span.Image is { } image)
                {
                    var glyph = new Image { Source = image, Width = size, Height = size,
                        Stretch = Stretch.Uniform, IsHitTestVisible = false };
                    AutomationProperties.SetName(glyph, part);
                    if (placeNative is not null && span.Native && image is Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap bitmap)
                    {
                        var slot = new Border { Width = size, Height = size, IsHitTestVisible = false };
                        target.Add(new InlineUIContainer { Child = slot });
                        placeNative(slot, glyph, bitmap.PixelWidth / (double)span.Scale, bitmap.PixelHeight / (double)span.Scale);
                    }
                    else target.Add(new InlineUIContainer { Child = glyph });
                }
                else
                {
                    var run = new Run { Text = wrap || breaks is { Count: > 0 } ? WrapRun(part, lo, breaks, wrap) : part };
                    if (Colors.TryGetValue(span.Color, out var brush)) run.Foreground = brush;
                    target.Add(run);
                }
            }
            offset += span.Text.Length;
        }
    }

    private string WrapRun(string text, int offset, HashSet<int>? breaks, bool adjustPunctuation)
    {
        // Let XAML measure the runs at the actual font and width. Only change break
        // opportunities near punctuation, including across a change of text color.
        var display = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char current = text[i];
            int index = offset + i;
            if (i > 0 && breaks?.Contains(index) == true) display.Append('\n');
            else if (adjustPunctuation && index > 0)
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
