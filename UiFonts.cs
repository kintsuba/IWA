using System.Diagnostics;
using System.Text.Json;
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
    private static readonly Lazy<Dictionary<FontRole, FontFamily>> Overrides = new(Load);
    private static readonly FontFamily Mincho = new("Yu Mincho");
    private static readonly FontFamily Gothic = new("Yu Gothic UI");

    internal static FontFamily For(FontRole role) => OverrideFor(role) ?? role switch
    {
        FontRole.Heading or FontRole.Input or FontRole.RosterName or FontRole.ProfileName or
            FontRole.ProfileAptitude => Mincho,
        FontRole.MenuItem or FontRole.Dialog => FontFamily.XamlAutoFontFamily,
        _ => Gothic,
    };

    internal static FontFamily? OverrideFor(FontRole role) => Overrides.Value.GetValueOrDefault(role);

    private static Dictionary<FontRole, FontFamily> Load()
    {
        var families = new Dictionary<FontRole, FontFamily>();
        string? path = Environment.GetEnvironmentVariable("IWA_FONT_SETTINGS_PATH");
        if (string.IsNullOrWhiteSpace(path))
            path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CardWirth REIWA", "fonts.json");

        if (!File.Exists(path)) return families;

        try
        {
            using var reader = File.OpenText(path);
            using var document = JsonDocument.Parse(reader.ReadToEnd());
            if (document.RootElement.ValueKind != JsonValueKind.Object) return families;
            foreach (var role in Enum.GetValues<FontRole>())
            {
                string key = JsonNamingPolicy.CamelCase.ConvertName(role.ToString());
                if (document.RootElement.TryGetProperty(key, out var value) &&
                    value.ValueKind == JsonValueKind.String && value.GetString() is { } name &&
                    !string.IsNullOrWhiteSpace(name))
                {
                    families[role] = new FontFamily(name.Trim());
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning("Could not read IWA font settings: {0}", error.Message);
        }

        return families;
    }
}
