using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

// Match the card sizes used by the inventory and informant. The selection
// follows the player across both screens during the application session.
internal static class CardDisplaySize
{
    private static readonly double[] Widths=[92,110,132];
    private static readonly string[] Labels=["カード 小","カード 中","カード 大"];
    private static int _index;
    internal static int Index { get=>_index; set=>_index=Math.Clamp(value,0,Widths.Length-1); }
    internal static double Width=>Widths[Index];
    internal static double SmallWidth=>Widths[0];
    internal static ComboBox Selector()
    {
        var selector=PaperSelector("カードの大きさ",Labels,compact:true,controlHeight:IconSize,fontSize:14);
        selector.SelectedIndex=Index;return selector;
    }
}
