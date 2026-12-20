using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace IWA;

// Line endings for Py's ordinary message mode (cw.util.txtwrap, modes 2 and 3).
// Positions refer to the original UTF-16 text, never to the log or saved scenario.
internal static class DialogueLines
{
    internal const int WindowWidth = 470, Inset = 14, PortraitInset = 99;

    // Windows ICU, UCHAR_EAST_ASIAN_WIDTH. Py counts Ambiguous as wide, too.
    [DllImport("icu.dll", ExactSpelling = true)]
    private static extern int u_getIntPropertyValue(int codePoint, int property);

    private static int Cells(string text, int offset)
    {
        var rune = Rune.GetRuneAt(text, offset);
        if (rune.IsAscii) return 1;
        return u_getIntPropertyValue(rune.Value, 0x1004) is 1 or 3 or 5 ? 2 : 1;
    }

    internal static HashSet<int> Breaks(string text, bool portrait, Dictionary<int, int>? images = null)
    {
        int width = portrait ? 32 : 42;
        int used = 0;
        var breaks = new HashSet<int>();
        for (int i = 0; i < text.Length;)
        {
            if (text[i] is '\r' or '\n')
            {
                used = 0;
                i++;
                continue;
            }

            // Color changes don't consume cells. Each decoded special glyph occupies
            // one full-width cell regardless of its source token or bitmap size.
            if (images is not null && images.TryGetValue(i, out int length))
            {
                used += 2;
                i += length;
            }
            else
            {
                used += Cells(text, i);
                i += StringInfo.GetNextTextElementLength(text.AsSpan(i));
            }
            if (i == text.Length || text[i] is '\r' or '\n' || used <= width) continue;
            // Py wraps after crossing the threshold, allowing a following half-width
            // character and a further cell for an ordinary space.
            int allowance = images?.ContainsKey(i) == true ? 0 : Cells(text, i) == 1 ? 1 : 0;
            if (text[i] == ' ') allowance++;
            if (used > width + allowance)
            {
                breaks.Add(i);
                used = 0;
            }
        }
        return breaks;
    }
}
