namespace IWA;

internal enum PadControllerFamily { Xbox, PlayStation, Nintendo }

// WGI supplies the actual labels of its standardized gamepad buttons.
// Keep the labels and logical action remapping together to avoid showing a
// shortcut that differs from the button accepted by the interpreter.
internal sealed record PadButtonProfile(string Accept, string Back, string Inspect, string Toggle,
    string View, string Menu, bool SwapAcceptBack, PadControllerFamily Family = PadControllerFamily.Xbox)
{
    internal static PadButtonProfile Standard { get; } = new("A", "B", "X", "Y", "View", "☰", false);

    internal static PadButtonProfile FromLabels(string a, string b, string x, string y, string view, string menu)
    {
        string Glyph(string token, string fallback) => token switch
        {
            "XboxA" or "LetterA" => "A", "XboxB" or "LetterB" => "B",
            "XboxX" or "LetterX" => "X", "XboxY" or "LetterY" => "Y",
            "Cross" => "×", "Circle" => "○", "Square" => "□", "Triangle" => "△",
            "XboxView" or "View" => "View", "Share" => "Share", "Select" => "Select", "XboxBack" or "Back" => "Back",
            "XboxMenu" or "Menu" => "☰", "Options" => "Options", "XboxStart" or "Start" => "Start",
            "Plus" => "+", "Minus" => "−", _ => fallback
        };
        string first = Glyph(a, "A"), second = Glyph(b, "B");
        // Japanese circle-confirm and letter-A-confirm when the driver exposes
        // both physical face labels. Unknown/virtual Xbox layouts stay standard.
        bool swap = (first, second) is ("×", "○") or ("B", "A");
        var family = first is "×" or "○" || second is "×" or "○" || x == "Square" || y == "Triangle"
            ? PadControllerFamily.PlayStation
            : view == "Minus" || menu == "Plus" ? PadControllerFamily.Nintendo : PadControllerFamily.Xbox;
        return new(swap ? second : first, swap ? first : second, Glyph(x, "X"), Glyph(y, "Y"),
            Glyph(view, "View"), Glyph(menu, "☰"), swap, family);
    }

    internal PadButtons Map(PadButtons source)
    {
        if (!SwapAcceptBack) return source;
        var result = source & ~(PadButtons.A | PadButtons.B);
        if (source.HasFlag(PadButtons.A)) result |= PadButtons.B;
        if (source.HasFlag(PadButtons.B)) result |= PadButtons.A;
        return result;
    }

    // Use the physical label, not the logical action name, to select Kenney artwork.
    // WGI does not identify the PlayStation generation for Share/Options.
    internal string? IconName(PadAction action) => Label(action) switch
    {
        "A" or "B" or "X" or "Y" =>
            (Family == PadControllerFamily.Nintendo ? "switch" : "xbox") + "_button_" + Label(action).ToLowerInvariant() + "_outline.png",
        "×" => "playstation_button_cross_outline.png",
        "○" => "playstation_button_circle_outline.png",
        "□" => "playstation_button_square_outline.png",
        "△" => "playstation_button_triangle_outline.png",
        "View" => "xbox_button_view_outline.png",
        "☰" => "xbox_button_menu_outline.png",
        "Share" => Family == PadControllerFamily.PlayStation ? "playstation4_button_share_outline.png" : "xbox_button_share_outline.png",
        "Options" => "playstation4_button_options_outline.png",
        "Select" => "playstation3_button_select_outline.png",
        "Back" => "xbox_button_back_outline.png",
        "Start" => Family == PadControllerFamily.PlayStation ? "playstation3_button_start_outline.png" : "xbox_button_start_outline.png",
        "+" => "switch_button_plus_outline.png",
        "−" => "switch_button_minus_outline.png",
        _ => null
    };

    internal string Label(PadAction action) => action switch
    {
        PadAction.Accept => Accept, PadAction.Back => Back, PadAction.Inspect => Inspect,
        PadAction.ToggleCamp => Toggle, PadAction.Log => View, PadAction.Menu => Menu, _ => ""
    };
}
