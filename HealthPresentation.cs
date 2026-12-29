namespace IWA;

// Presentation only; never infer hidden enemy life from the battle rules.
// Standard displays five quantized lengths with ticks on party cards.
internal readonly record struct HealthPresentation(double Fill, uint Top, uint Bottom, string Label, string AccessibleName)
{
    private static (uint Top, uint Bottom) Colors(int tier) => tier switch
    {
        6 => (0x68B8CE, 0x43889E), 5 => (0x5B87BE, 0x3A5E96), 4 => (0x529E71, 0x33704C),
        3 => (0xA2BD58, 0x7D943E), 2 => (0xD0B35B, 0xA08032), 1 => (0xC35D63, 0x952F40),
        _ => (0x656269, 0x454249)
    };

    internal static HealthPresentation? Create(string injury, int? hp, int? maximum, int? segments,
        bool numeric, bool hiddenEnemy, bool exposedEnemy)
    {
        (uint, uint) GaugeColors(int tier) => hiddenEnemy || exposedEnemy ? Colors(tier) : tier switch
        {
            6 => (0x49D348u, 0x13782Du), 5 => (0x6AC944u, 0x357620u), 4 => (0xA6CF3Au, 0x607C13u),
            3 => (0xF5D737u, 0xB58312u), 2 => (0xF59B31u, 0xBA5416u), 1 => (0xF24447u, 0xA41C2Du),
            _ => Colors(0)
        };
        bool exact = hp is >= 0 && maximum is > 0;
        if (hiddenEnemy && !(numeric && exact))
        {
            // Only the publicly reported injury category can affect this bar.
            int category = injury switch { "意識不明" => 0, "重傷" => 1, "負傷" => 3, _ => 6 };
            var (top, bottom) = Colors(category);
            return new(1, top, bottom, injury, $"体力：{(injury.Length == 0 ? "健康" : injury)}");
        }
        if (!exact && segments is null)
            return injury.Length != 0 ? new(0, 0x656269, 0x454249, injury, $"体力：{injury}") : null;
        if (numeric && exact)
        {
            long life = Math.Min(hp!.Value, maximum!.Value), total = maximum.Value;
            int tier = life == 0 ? 0 : life == total ? 6 : life * 5 > total * 4 ? 5 :
                life * 5 > total * 3 ? 4 : life * 5 > total * 2 ? 3 : life * 5 > total ? 2 : 1;
            var (top, bottom) = GaugeColors(tier);
            return new((double)life / total, top, bottom, $"{hp}/{maximum}", $"HP {hp}/{maximum}");
        }
        int filled = segments is int count ? Math.Clamp(count, 0, 5) :
            (int)(((long)Math.Min(hp!.Value, maximum!.Value) * 5 + maximum.Value - 1) / maximum.Value);
        int color = filled == 5 && injury.Length == 0 ? 6 : filled;
        var (upper, lower) = GaugeColors(color);
        string label = exposedEnemy && filled == 5 && injury.Length == 0 ? "看破" : injury;
        return new(filled / 5d, upper, lower, label, $"HP {filled}/5 段階" + (label.Length == 0 ? "" : $"　{label}"));
    }
}
