using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private const double TableCardWidth = 80;
    private const double TableCardHeight = TableCardWidth * CardFace.HeightRatio;

    // The live table requires a valid identity; retrospective draw snapshots are tolerant
    // and use their own bounds. Keep those policies explicit rather than making either
    // surface inherit another surface's defaults or failure handling.
    private readonly record struct TableCard(JsonObject Data)
    {
        internal (int Id, string Label, string? ImagePath) RequiredKey =>
            (Data["id"]!.GetValue<int>(), Data["label"]!.GetValue<string>(), Data["image_path"]?.GetValue<string>());

        internal int Layer => Integer(Data["layer"]) ?? 100;
        internal int? Id => Integer(Data["id"]);
        internal string? Label => String(Data["label"]);
        internal string? ImagePath => String(Data["image_path"]);
        internal string CaptureLabel => Label ?? String(Data["name"]) ?? "";
        internal int? PortraitSlot => Integer(Data["portrait_slot"]);
        internal Point? Position => ReadPoint(Data);
        internal double? X => Number(Data["x"]);
        internal double? Y => Number(Data["y"]);
        private double? Percentage => Number(Data["scale"]);
        internal double LivePercentage => Percentage is double percent && percent > 0 ? percent : 100;
        internal double SnapshotPercentage => Math.Clamp(Percentage ?? 100, 1, 1000);
        internal double SnapshotScale => SnapshotPercentage / 100;
    }

    private const int PartyLayer = 200;
    // Py uses background cells before menu/PC cards at the same layer.
    // Its layer range is below 2^20; clamp only malformed extreme values.
    internal static int SceneLayerZ(int layer, bool card) =>
        (int)Math.Clamp((long)layer * 2 + (card ? 1 : 0), int.MinValue, int.MaxValue);

    // Use one coordinate system when a scenario places labels or artwork across the party.
    private bool OverlapsParty(JsonNode scene)
    {
        if (scene["battle"] is JsonObject || scene["party_visible"]?.GetValue<bool>() == false ||
            (scene["cards"] ?? scene["scene_cards"]) is not JsonArray cards) return false;
        foreach (var item in cards.OfType<JsonObject>())
        {
            var card = new TableCard(item);
            if (card.Position is not Point p) continue;
            double scale = card.LivePercentage / 100;
            if (p.Y >= PartyRow.ClassicTop + 130 || p.Y + TableCardHeight * scale <= PartyRow.ClassicTop) continue;
            for (int slot = 0; slot < Math.Min(_inn.Members.Length, 6); slot++)
            {
                double left = PartyRow.ClassicLeft + PartyRow.ClassicStep * slot;
                if (p.X < left + PartyRow.ClassicWidth && p.X + TableCardWidth * scale > left) return true;
            }
        }
        return false;
    }

    private static FrameworkElement TableCardArt(ImageSource? source, Symbol placeholder, bool withMargin, bool adaptive = true) =>
        source is null ? Icon(placeholder) :
        (placeholder == Symbol.Flag ? ScenarioArtViewport.Cast(source, adaptive) : ScenarioArtViewport.Menu(source, adaptive)) is { } legacy
            ? legacy : new Image
        {
            Source = source, Stretch = Stretch.Uniform, Margin = new Thickness(withMargin ? 4 : 0)
        };

    private static Viewbox CreateSnapshotCard(string label, FrameworkElement art, double width,
        bool rawAccessibility = false, bool portrait = false, FieldCardStatus? status = null,
        bool allowNumeric = false, bool hiddenEnemy = false, bool exposedEnemy = false)
    {
        var face = new CardFace(label, art, portrait);
        // Authored capture images use the standard display, so the optional
        // numeric/debug readouts do not become permanent parts of scenario art.
        status?.Apply(face, allowNumeric, hiddenEnemy, exposedEnemy);
        if (rawAccessibility) AutomationProperties.SetAccessibilityView(face, AccessibilityView.Raw);
        var view = new Viewbox
        {
            Child = face.Frame(), Width = width, Height = CardFace.HeightFor(width, portrait),
            StretchDirection = StretchDirection.Both, IsHitTestVisible = false
        };
        if (rawAccessibility) AutomationProperties.SetAccessibilityView(view, AccessibilityView.Raw);
        return view;
    }

    private static Point? ReadPoint(JsonObject? node) =>
        Number(node?["x"]) is double x && Number(node?["y"]) is double y ? new Point(x, y) : null;

    private static void Place(Viewbox tile, Point point)
    {
        Canvas.SetLeft(tile, point.X);
        Canvas.SetTop(tile, point.Y);
    }
}
