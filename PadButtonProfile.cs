namespace IWA;

// WGI supplies the actual labels of its standardized gamepad buttons.
// Keep the labels and logical action remapping together to avoid showing a
// shortcut that differs from the button accepted by the interpreter.
internal sealed record PadButtonProfile(string Accept, string Back, string Inspect, string Toggle,
    string View, string Menu, bool SwapAcceptBack)
{
    internal static PadButtonProfile Standard { get; } = new("A", "B", "X", "Y", "View", "☰", false);

    internal static PadButtonProfile FromLabels(string a, string b, string x, string y, string view, string menu)
    {
        string Glyph(string token, string fallback) => token switch
        {
            "XboxA" or "LetterA" => "A", "XboxB" or "LetterB" => "B",
            "XboxX" or "LetterX" => "X", "XboxY" or "LetterY" => "Y",
            "Cross" => "×", "Circle" => "○", "Square" => "□", "Triangle" => "△",
            "XboxView" or "View" => "View", "Share" => "Share", "Select" or "XboxBack" or "Back" => "Select",
            "XboxMenu" or "Menu" => "☰", "Options" => "Options", "XboxStart" or "Start" => "Start",
            "Plus" => "+", "Minus" => "−", _ => fallback
        };
        string first = Glyph(a, "A"), second = Glyph(b, "B");
        // Japanese circle-confirm and letter-A-confirm when the driver exposes
        // both physical face labels. Unknown/virtual Xbox layouts stay standard.
        bool swap = (first, second) is ("×", "○") or ("B", "A");
        return new(swap ? second : first, swap ? first : second, Glyph(x, "X"), Glyph(y, "Y"),
            Glyph(view, "View"), Glyph(menu, "☰"), swap);
    }

    internal PadButtons Map(PadButtons source)
    {
        if (!SwapAcceptBack) return source;
        var result = source & ~(PadButtons.A | PadButtons.B);
        if (source.HasFlag(PadButtons.A)) result |= PadButtons.B;
        if (source.HasFlag(PadButtons.B)) result |= PadButtons.A;
        return result;
    }

    internal string Label(PadAction action) => action switch
    {
        PadAction.Accept => Accept, PadAction.Back => Back, PadAction.Inspect => Inspect,
        PadAction.ToggleCamp => Toggle, PadAction.Log => View, PadAction.Menu => Menu, _ => ""
    };
}
