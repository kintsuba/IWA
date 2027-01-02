namespace IWA;

internal sealed partial class ScenarioBoard
{
    private enum LevelMode { Any, Unspecified, Range }
    private readonly partial record struct LevelFilter(LevelMode Mode, uint? Min = null, uint? Max = null)
    {
        internal bool Matches(uint? minimum, uint? maximum) => Mode switch
        {
            LevelMode.Unspecified => minimum is null || maximum is null,
            LevelMode.Range => minimum is uint min && maximum is uint max
                && (Min is null || max >= Min) && (Max is null || min <= Max),
            _ => true
        };

        internal string Label => Mode switch
        {
            LevelMode.Unspecified => "レベル未設定",
            LevelMode.Range when Min == Max => $"Lv. {Min}",
            LevelMode.Range when Min is null => $"Lv. {Max}以下",
            LevelMode.Range when Max is null => $"Lv. {Min}以上",
            LevelMode.Range => $"Lv. {Min}–{Max}",
            _ => "絞り込み"
        };
    }

    private static bool TryRange(string lower, string upper, out LevelFilter filter, out string error)
    {
        filter = default;
        error = "";
        static bool Parse(string text, out uint? result)
        {
            result = null;
            if (string.IsNullOrWhiteSpace(text)) return true;
            if (!uint.TryParse(text.Trim(), out uint value) || value == 0) return false;
            result = value;
            return true;
        }
        bool validMin = Parse(lower, out uint? min);
        bool validMax = Parse(upper, out uint? max);
        if (!validMin || !validMax)
            error = "1以上の整数を入力してください。";
        else if (min is null && max is null) error = "下限か上限を入力してください。";
        else if (min > max) error = "下限は上限以下にしてください。";
        if (error.Length > 0) return false;
        filter = new(LevelMode.Range, min, max);
        return true;
    }
}
