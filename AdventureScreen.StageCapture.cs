using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private async Task<JsonNode> ResolveStageCapturesAsync(JsonNode result, CancellationToken cancellation)
    {
        UpdateMaterialScope(result);
        const int maxCapturesPerInput = 32;
        for (int count = 0; String(result["phase"]) == "capture_stage"; count++)
        {
            ApplyEffectBoosterEpoch(result);
            ClearEffectBoosterBackdrop();
            cancellation.ThrowIfCancellationRequested();
            if (count >= maxCapturesPerInput ||
                result["capture_id"] is not JsonValue captureId || !captureId.TryGetValue<ulong>(out ulong id) ||
                Integer(result["capture_mode"]) is not (1 or 2) ||
                !IsKnownStageCapture(result))
                return result; // Fail closed; display the current scene so the player can still abort.

            await _audio.ApplyScenarioResponseAsync(result, AssetPath, ReportAudio, _skinDeparture ? _scenarioMaterialIdentity + "#skin-departure" : _scenarioMaterialIdentity,
                _packedScenario,
                (request, token) => _engine.RequestAsync(request, token), cancellation);
            await PlayVisualTimelineAsync(result, cancellation);
            EndNextMenuPlayback();
            try
            {
                if ((Integer(result["capture_mode"]) == 2 ||
                        result["effect_booster_clear_overlay"]?.GetValue<bool>() == true) &&
                    !await ShowEffectBoosterFrameAsync(result, cancellation))
                    throw new InvalidOperationException("The requested transient stage image could not be rendered.");
                bool backdrop = IsEffectBoosterBackdrop(result);
                var (rgba, bitmap) = await CaptureLogicalStageAsync(result, cancellation);
                cancellation.ThrowIfCancellationRequested();
                result = await _engine.RequestAsync(new JsonObject
                {
                    ["command"] = "ack_capture",
                    ["capture_id"] = JsonValue.Create(id),
                    ["width"] = (int)SceneWidth,
                    ["height"] = (int)SceneHeight,
                    ["rgba_b64"] = rgba,
                    // Only the party may use a different visual coordinate system here.
                    // Menu cards, enemies and authored card layers need the exact raster.
                    ["effect_booster_live_overlay"] = backdrop && _engine.HasCapability("effect_booster_live_overlay") &&
                        result["battle"] is null && result["scene_cards"] is not JsonArray { Count: > 0 } &&
                        result["cards"] is not JsonArray { Count: > 0 }
                }, cancellation);
                UpdateMaterialScope(result);
                if (backdrop && UsesEffectBoosterBackdrop(result))
                    _capturedEffectBoosterBackdrop = bitmap;
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or
                System.Runtime.InteropServices.COMException)
            {
                System.Diagnostics.Trace.TraceWarning("EffectBooster stage capture failed: {0}", error.Message);
                return result;
            }
        }
        ApplyEffectBoosterEpoch(result);
        if (!UsesEffectBoosterBackdrop(result))
        {
            // A fresh normal timeline can begin with an audio-only frame. The prior
            // backdrop's delta must not linger over the live scene until the next draw.
            if (_effectBoosterBackdrop.Source is not null) ClearEffectBoosterOverlay();
            ClearEffectBoosterBackdrop();
        }
        return result;
    }

    private static bool IsKnownStageCapture(JsonNode snapshot) =>
        snapshot["capture_kind"] is null ||
        IsEffectBoosterBackdrop(snapshot) &&
            Integer(snapshot["capture_mode"]) == 1 && snapshot["capture_paths"] is JsonArray { Count: 0 };

    private static bool IsEffectBoosterBackdrop(JsonNode snapshot) =>
        String(snapshot["capture_kind"]) == "effect_booster_backdrop";

    private async Task<(string Rgba, RenderTargetBitmap Image)> CaptureLogicalStageAsync(
        JsonNode snapshot, CancellationToken cancellation,
        Dictionary<int, Image>? liveBlends = null, JsonNode?[]? liveLayers = null)
    {
        // This stage is built only from the game view. Neither the actual window nor any of
        // its UI, dialogue, transient selection effects, or other apps are a capture source.
        var stage = new Canvas
        {
            Width = SceneWidth, Height = SceneHeight,
            // Blend must sample the displayed base underneath transparent authored layers.
            // Preserve the original JPDC backing color for legacy capture recipes.
            Background = liveBlends is not null || IsEffectBoosterBackdrop(snapshot) ? this.Background : Brush(0x000000),
            IsHitTestVisible = false,
            Clip = new RectangleGeometry { Rect = new Rect(0, 0, SceneWidth, SceneHeight) }
        };
        var layers = liveLayers ?? (snapshot["background_layers"] is JsonArray authored
            ? authored.ToArray() : new[] { snapshot["background"] });
        var (elements, _) = await CreateBackgroundLayersAsync(layers, cancellation,
            reportErrors: false, requireEffectBooster: liveBlends is null);
        bool layered = elements.Any(cell => cell.Layer is not null) &&
            (liveBlends is null || snapshot["battle"] is null || snapshot["battle"]?["auto_arrange"]?.GetValue<bool>() == false);
        foreach (var (element, foreground, layer) in elements)
        {
            if (layered)
            {
                Canvas.SetZIndex(element, SceneLayerZ(layer ?? (foreground ? PartyLayer + 1 : 0), card: false));
                stage.Children.Add(element);
            }
            else if (!foreground) stage.Children.Add(element);
        }

        bool inBattle = snapshot["battle"] is JsonObject;
        bool authoredBattle = snapshot["battle"]?["auto_arrange"]?.GetValue<bool>() == false;
        var front = new Canvas { Width = SceneWidth, Height = SceneHeight };
        if (inBattle && snapshot["battle"]?["enemies"] is JsonArray enemies)
            await AddStageCardsAsync(stage, front, enemies, cancellation, battlefield: true, authoredBattle: authoredBattle, layered: layered, live: liveBlends is not null);
        else if ((liveBlends is null || snapshot["camp_open"]?.GetValue<bool>() != true) &&
            (snapshot["scene_cards"] ?? snapshot["cards"]) is JsonArray scenery)
            await AddStageCardsAsync(stage, front, scenery, cancellation, battlefield: false, layered: layered, live: liveBlends is not null);

        bool sharedTable = authoredBattle || !inBattle && (_temporaryClassicLayout || OverlapsParty(snapshot));
        if (inBattle || snapshot["party_visible"]?.GetValue<bool>() != false && (liveBlends is null || sharedTable))
        {
            for (int slot = 0; slot < Math.Min(_inn.Members.Length, 6); slot++)
            {
                var status = FieldCardStatus.At(snapshot, slot);
                if (status.Vanished) continue;
                // A reversed card never loads or draws the face in a logical
                // stage capture, either. Keep the original position intact.
                var portrait = status.Reversed ? Icon(Symbol.Contact) : await StagePortraitAsync(slot, cancellation);
                if (sharedTable)
                    AddStageCard(stage, _inn.Members[slot], portrait,
                        PartyRow.ClassicLeft + slot * PartyRow.ClassicStep, PartyRow.ClassicTop, PartyRow.ClassicWidth, character: true, status: status, layer: layered ? PartyLayer : null, allowNumeric: liveBlends is not null);
                else
                    AddStageCard(stage, _inn.Members[slot], portrait, 19 + slot * 104, 302, TableCardWidth, character: true, status: status, layer: layered ? PartyLayer : null, allowNumeric: liveBlends is not null);
            }
        }
        if (!layered)
            foreach (var (element, foreground, _) in elements)
                if (foreground) stage.Children.Add(element);
        if (front.Children.Count > 0) stage.Children.Add(front);
        if (Integer(snapshot["capture_mode"]) == 2 && _frozenEffectBoosterOverlay is { } frozen)
        {
            if (layered)
            {
                var overlay = new Canvas { Width = SceneWidth, Height = SceneHeight };
                Canvas.SetZIndex(overlay, int.MaxValue);
                frozen.AddTo(overlay);
                stage.Children.Add(overlay);
            }
            else frozen.AddTo(stage);
        }
        cancellation.ThrowIfCancellationRequested();

        // RenderTargetBitmap requires a connected element. The offscreen host belongs to
        // this adventure but is never shown and cannot receive input. Capture only stage.
        var offscreenHost = new Canvas
        {
            Width = 0, Height = 0, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false
        };
        Canvas.SetLeft(stage, -SceneWidth - 16);
        offscreenHost.Children.Add(stage);
        Children.Insert(0, offscreenHost);
        try
        {
            // Resolve each non-normal cell against the pixels of the already-painted
            // lower layers. Only the affected rectangle becomes an opaque raster;
            // higher cells/cards continue to draw normally and retain hit testing.
            if (stage.Children.OfType<Image>().Any(image => image.Tag is AdventureColorBlend))
            {
                var ordered = stage.Children.OrderBy(Canvas.GetZIndex).ToArray();
                stage.Children.Clear();
                foreach (var element in ordered)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (element is Image image && image.Tag is AdventureColorBlend blend)
                    {
                        UpdateLayout();
                        // Use a denser raster on the live view so a color effect
                        // does not unnecessarily pixelate a high-resolution card.
                        int density = liveBlends is null ? 1 : 2;
                        int rasterWidth = (int)SceneWidth * density, rasterHeight = (int)SceneHeight * density;
                        var lower = new RenderTargetBitmap();
                        await lower.RenderAsync(stage, rasterWidth, rasterHeight);
                        var lowerPixels = (await lower.GetPixelsAsync()).ToArray();
                        cancellation.ThrowIfCancellationRequested();
                        if (lower.PixelWidth != rasterWidth || lower.PixelHeight != rasterHeight ||
                            lowerPixels.Length != rasterWidth * rasterHeight * 4)
                            throw new InvalidOperationException("Background blend source was not rendered.");
                        blend.Apply(image, lowerPixels, rasterWidth, rasterHeight, density);
                        if (liveBlends is not null && liveBlends.TryGetValue(blend.Index, out var target))
                        {
                            target.Source = image.Source;
                            target.Width = image.Width;
                            target.Height = image.Height;
                            Canvas.SetLeft(target, Canvas.GetLeft(image));
                            Canvas.SetTop(target, Canvas.GetTop(image));
                        }
                    }
                    stage.Children.Add(element);
                }
            }
            if (liveBlends is not null) return ("", new RenderTargetBitmap());
            UpdateLayout();
            var bitmap = new RenderTargetBitmap();
            await bitmap.RenderAsync(stage, (int)SceneWidth, (int)SceneHeight);
            cancellation.ThrowIfCancellationRequested();
            if (bitmap.PixelWidth != (int)SceneWidth || bitmap.PixelHeight != (int)SceneHeight)
                throw new InvalidOperationException("Unexpected logical stage image dimensions.");
            var pixels = (await bitmap.GetPixelsAsync()).ToArray();
            cancellation.ThrowIfCancellationRequested();
            if (pixels.Length != (int)(SceneWidth * SceneHeight * 4) || pixels[3] != 255)
                throw new InvalidOperationException("The game stage was not rendered.");
            for (int index = 0; index < pixels.Length; index += 4)
            {
                byte alpha = pixels[index + 3];
                (pixels[index], pixels[index + 2]) = (pixels[index + 2], pixels[index]);
                if (alpha is > 0 and < 255)
                {
                    for (int channel = 0; channel < 3; channel++)
                        pixels[index + channel] = (byte)Math.Min(255,
                            (pixels[index + channel] * 255 + alpha / 2) / alpha);
                }
            }
            return (Convert.ToBase64String(pixels), bitmap);
        }
        finally { Children.Remove(offscreenHost); }
    }

    private async Task AddStageCardsAsync(Canvas stage, Canvas front, JsonArray cards, CancellationToken cancellation,
        bool battlefield, bool authoredBattle = false, bool layered = false, bool live = false)
    {
        int count = Math.Min(cards.Count, 64);
        var ordered = Enumerable.Range(0, count).Where(i => cards[i] is JsonObject)
            .OrderBy(i => Integer(cards[i]?["layer"]) ?? 100).ThenBy(i => Integer(cards[i]?["id"]) ?? i);
        foreach (int index in ordered)
        {
            var card = (JsonObject)cards[index]!;
            var tableCard = new TableCard(card);
            bool large = !battlefield && live && card["large_menu"]?.GetValue<bool>() == true;
            double width = (authoredBattle || large ? PartyRow.ClassicWidth : TableCardWidth) * tableCard.SnapshotPercentage / 100;
            int density = ScenarioDensityArt.Bucket(width / (battlefield ? 95 : 80));
            var source = await ReadCardImageAsync(card, portrait: battlefield, initialScale: density);
            cancellation.ThrowIfCancellationRequested();
            if (source is null && IsEffectBoosterAlias(tableCard.ImagePath))
                throw new InvalidOperationException("A required virtual card image is unavailable.");
            FrameworkElement art = source is not null && ScenarioImageLayers.IsComposite(source)
                ? TableCardArt(source, battlefield ? Symbol.Flag : Symbol.MapPin, withMargin: live && !battlefield, adaptive: false)
                : tableCard.PortraitSlot is int slot ? await StagePortraitAsync(slot, cancellation)
                : TableCardArt(source, battlefield ? Symbol.Flag : Symbol.MapPin, withMargin: live && !battlefield, adaptive: false);
            // Keep the prior operation order for the capture raster's rounding.
            double x = tableCard.X ?? (SceneWidth / (count + 1) * (index + 1) - width / 2);
            double y = tableCard.Y ?? (battlefield ? 62 : 124);
            FieldCardStatus? status = null;
            bool exposed = false, hidden = false;
            if (battlefield && live)
            {
                // Logical captures historically omit enemy status UI, but a live
                // blend must also preserve and tint the visible enemy gauge.
                var debug = NumericDisplay.Debug ? card["debug_details"] as JsonObject : null;
                int? hp = Integer(debug?["hp"] ?? card["hp"]), maximum = Integer(debug?["max_hp"] ?? card["max_hp"]);
                bool reversed = card["reversed"]?.GetValue<bool>() == true;
                exposed = card["hp"] is not null && card["max_hp"] is not null && !reversed;
                hidden = !exposed && card["injury"] is not null && !reversed;
                string injury = String(card["injury"]) switch
                {
                    "unconscious" => "意識不明", "heavy" => "重傷", "injured" => "負傷", _ => ""
                };
                status = new(reversed, false, injury, Integer(card["hp_segments"]), hp, maximum, BattleEffect.Read(card));
            }
            AddStageCard(!layered && tableCard.Layer > PartyLayer ? front : stage,
                tableCard.CaptureLabel, art, x, y, width, character: battlefield || large, status: status,
                layer: layered ? tableCard.Layer : null, allowNumeric: live, hiddenEnemy: hidden, exposedEnemy: exposed);
        }
    }

    private async Task<FrameworkElement> StagePortraitAsync(int slot, CancellationToken cancellation)
    {
        if (slot >= 0 && slot < _inn.MemberPortraits.Length &&
            _inn.MemberPortraits[slot] is { Length: > 0 } portrait)
        {
            try
            {
                var image = await AdventureBackgroundPortrait.CreateAsync(RegistrationScreen.PortraitFile(portrait),
                    74, 94, expand: true, smooth: true);
                cancellation.ThrowIfCancellationRequested();
                return image;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
                InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                System.Diagnostics.Trace.TraceWarning("Could not load game stage portrait for slot {0}.", slot);
            }
        }
        return Icon(Symbol.Contact);
    }

    private static void AddStageCard(Canvas stage, string label, FrameworkElement art,
        double x, double y, double width, bool character, FieldCardStatus? status = null, int? layer = null, bool allowNumeric = false,
        bool hiddenEnemy = false, bool exposedEnemy = false)
    {
        var tile = CreateSnapshotCard(label, art, width, portrait: character, status: status,
            allowNumeric: allowNumeric, hiddenEnemy: hiddenEnemy, exposedEnemy: exposedEnemy);
        Place(tile, new Point(x, y));
        if (layer is int number) Canvas.SetZIndex(tile, SceneLayerZ(number, card: true));
        stage.Children.Add(tile);
    }

    private static FrameworkElement? CreateColorLayer(JsonNode layer, int index, double width, double height)
    {
        if (Integer(layer["blend"]) != 0) return AdventureColorBlend.Read(layer, index, width, height)?.Create();
        if (AdventureColorBlend.ReadColor(layer["rgba"]) is not { } start) return null;
        int gradient = Integer(layer["gradient"]) ?? 0;
        Brush background = new SolidColorBrush(start);
        if (gradient is 1 or 2 && AdventureColorBlend.ReadColor(layer["end_rgba"]) is { } end)
        {
            background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0), EndPoint = gradient == 1 ? new Point(1, 0) : new Point(0, 1),
                GradientStops = { new GradientStop { Color = start, Offset = 0 }, new GradientStop { Color = end, Offset = 1 } }
            };
        }
        return new Border { Width = width, Height = height, Background = background };
    }
}
