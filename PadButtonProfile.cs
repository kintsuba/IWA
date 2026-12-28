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
    internal string? IconName(PadAction action) => action is PadAction.Previous or PadAction.Next or PadAction.ScrollUp
        ? (Family, action) switch
        {
            (PadControllerFamily.PlayStation, PadAction.Previous) => "playstation_trigger_l1_outline.svg",
            (PadControllerFamily.PlayStation, PadAction.Next) => "playstation_trigger_r1_outline.svg",
            (PadControllerFamily.PlayStation, _) => "playstation_trigger_l2_outline.svg",
            (PadControllerFamily.Nintendo, PadAction.Previous) => "switch_button_l_outline.svg",
            (PadControllerFamily.Nintendo, PadAction.Next) => "switch_button_r_outline.svg",
            (PadControllerFamily.Nintendo, _) => "switch_button_zl_outline.svg",
            (_, PadAction.Previous) => "xbox_lb_outline.svg",
            (_, PadAction.Next) => "xbox_rb_outline.svg",
            _ => "xbox_lt_outline.svg"
        }
        : action == PadAction.Search
        ? (Family switch
            { PadControllerFamily.PlayStation => "playstation", PadControllerFamily.Nintendo => "switch", _ => "xbox" }) + "_stick_r_press.svg"
        : Label(action) switch
    {
        "A" or "B" or "X" or "Y" =>
            (Family == PadControllerFamily.Nintendo ? "switch" : "xbox") + "_button_" + Label(action).ToLowerInvariant() + "_outline.svg",
        "×" => "playstation_button_cross_outline.svg",
        "○" => "playstation_button_circle_outline.svg",
        "□" => "playstation_button_square_outline.svg",
        "△" => "playstation_button_triangle_outline.svg",
        "View" => "xbox_button_view_outline.svg",
        "☰" => "xbox_button_menu_outline.svg",
        "Share" => Family == PadControllerFamily.PlayStation ? "playstation4_button_share_outline.svg" : "xbox_button_share_outline.svg",
        "Options" => "playstation4_button_options_outline.svg",
        "Select" => "playstation3_button_select_outline.svg",
        "Back" => "xbox_button_back_outline.svg",
        "Start" => Family == PadControllerFamily.PlayStation ? "playstation3_button_start_outline.svg" : "xbox_button_start_outline.svg",
        "+" => "switch_button_plus_outline.svg",
        "−" => "switch_button_minus_outline.svg",
        _ => null
    };

    internal string Label(PadAction action) => action switch
    {
        PadAction.Accept => Accept, PadAction.Back => Back, PadAction.Inspect => Inspect,
        PadAction.ToggleCamp => Toggle, PadAction.Log => View, PadAction.Menu => Menu, _ => ""
    };
}
