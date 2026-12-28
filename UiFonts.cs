using System.Diagnostics;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IWA;

internal enum FontRole
{
    Heading,
    Body,
    Button,
    CardCaption,
    Tab,
    FieldLabel,
    Input,
    Choice,
    ListItem,
    RosterName,
    ListDetail,
    Status,
    ProfileName,
    ProfileDetail,
    ProfileAptitude,
    MenuItem,
    Dialog,
}

internal static class UiFonts
{
    private static readonly Lazy<Dictionary<FontRole, FontSetting>> Overrides = new(Load);
    private static readonly FontFamily Mincho = new("Yu Mincho");
    private static readonly FontFamily Gothic = new("Yu Gothic UI");
    private const string BizUdMincho = "BIZ UDMincho Medium";
    internal const string MsMincho = "MS Mincho";
    internal const string MsGothic = "MS Gothic";

    // Battle status text prefers the ordinary game typeface while preserving
    // the player's explicit family and scale overrides for the status role.
    internal static FontFamily For(FontRole role, bool preferMincho = false) => Overrides.Value.GetValueOrDefault(role).Family ??
        (!preferMincho && role is (FontRole.Status or FontRole.Input or FontRole.ListDetail) ? Gothic : Mincho);

    // Yu Mincho has a taller natural line box than Yu Gothic UI. In the
    // battle header and badge use a compact line so the arena keeps its space.
    internal static void CompactBattleLine(TextBlock text)
    {
        if (text.FontFamily.Source != Mincho.Source) return;
        text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        text.LineHeight = Math.Ceiling(text.FontSize * 1.15);
        // BlockLineHeight removes the font's excess leading; the visible
        // Mincho glyphs then sit slightly above the surrounding controls.
        if (text.RenderTransform is not TranslateTransform offset || offset.Y != 3.5)
            text.RenderTransform = new TranslateTransform { Y = 3.5 };
    }

    internal static FontFamily ForDialogue(ClientSettings settings, bool monospace)
    {
        var normal = For(FontRole.Dialog);
        if (!monospace)
            return string.IsNullOrWhiteSpace(settings.DialogueFont)
                ? normal
                : new FontFamily($"{settings.DialogueFont}, {normal.Source}");

        const string fallback = $"{BizUdMincho}, {MsMincho}, {MsGothic}";
        return new FontFamily(string.IsNullOrWhiteSpace(settings.DialogueMonospaceFont)
            ? fallback
            : $"{settings.DialogueMonospaceFont}, {fallback}");
    }

    internal static double Size(FontRole role, double defaultSize) =>
        defaultSize * (Overrides.Value.TryGetValue(role, out var setting) ? setting.Scale : 1);

    private static Dictionary<FontRole, FontSetting> Load()
    {
        var settings = new Dictionary<FontRole, FontSetting>();
        string? path = Environment.GetEnvironmentVariable("IWA_FONT_SETTINGS_PATH");
        if (string.IsNullOrWhiteSpace(path))
            path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CardWirth REIWA", "fonts.json");

        if (!File.Exists(path)) return settings;

        try
        {
            using var reader = File.OpenText(path);
            using var document = JsonDocument.Parse(reader.ReadToEnd());
            if (document.RootElement.ValueKind != JsonValueKind.Object) return settings;
            foreach (var role in Enum.GetValues<FontRole>())
            {
                string key = JsonNamingPolicy.CamelCase.ConvertName(role.ToString());
                if (!document.RootElement.TryGetProperty(key, out var value)) continue;
                FontFamily? family = ReadFamily(value);
                double scale = 1;
                if (value.ValueKind == JsonValueKind.Object)
                {
                    if (value.TryGetProperty("family", out var familyValue)) family = ReadFamily(familyValue);
                    if (value.TryGetProperty("scale", out var scaleValue) && scaleValue.ValueKind == JsonValueKind.Number &&
                        scaleValue.TryGetDouble(out double candidate) && candidate is >= 0.5 and <= 2)
                    {
                        scale = candidate;
                    }
                }
                if (family is not null || scale != 1) settings[role] = new(family, scale);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning("Could not read IWA font settings: {0}", error.Message);
        }

        return settings;
    }

    private static FontFamily? ReadFamily(JsonElement value) =>
        value.ValueKind == JsonValueKind.String && value.GetString() is { } name && !string.IsNullOrWhiteSpace(name)
            ? new FontFamily(name.Trim())
            : null;

    private readonly record struct FontSetting(FontFamily? Family, double Scale);
}
