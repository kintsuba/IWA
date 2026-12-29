using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private readonly Canvas _menuPlaybackHost = new() { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    private readonly Canvas _menuPlaybackCards = new()
    {
        Width = SceneWidth, Height = SceneHeight,
        Clip = new RectangleGeometry { Rect = new Rect(0, 0, SceneWidth, SceneHeight) }
    };
    private CancellationTokenSource? _menuPlayback;
    private JsonArray? _lastNextTable;

    private async Task PlayVisualTimelineAsync(JsonNode result, CancellationToken cancellation)
    {
        if (!_active) return;
        bool motionEnabled = CardMotion.Enabled;

        // The opt-in stream has exact per-command snapshots. Do not replay the same commands
        // from the legacy movement list when the engine already sent the ordered stream.
        bool hasTimeline = result["visual_events"] is JsonArray;
        if ((result["visual_events"] ?? result["movements"]) is not JsonArray stream) return;
        var frames = stream.OfType<JsonObject>()
            .Where(frame => (motionEnabled && (((_next || frame["wsn"]?.GetValue<bool>() == true) &&
                    String(frame["kind"]) == "menu_cards" && frame["cards"] is JsonArray) ||
                (hasTimeline && (String(frame["kind"]) is "card_effect" or "wsn_enemy_cards")))) ||
                (hasTimeline && NumericDisplay.ShowNumbers && String(frame["kind"]) == "life_change") ||
                (hasTimeline && String(frame["kind"]) is "card_use" or "card_result")).ToArray();
        if (frames.Length == 0) return;
        int logged = 0;
        void LogThrough(int end)
        {
            while (logged < end)
            {
                var entry = frames[logged++];
                if (String(entry["kind"]) is "card_use" or "card_result") RecordCardCue(entry, logged < frames.Length && String(frames[logged]["kind"]) == "life_change" &&
                        JsonNode.DeepEquals(entry["target"], frames[logged]["target"]) ? frames[logged] : null);
            }
        }
        if (CtrlDown()) { LogThrough(frames.Length); return; }

        var table = _lastNextTable ?? result["cards"] as JsonArray;
        var images = new PlaybackImages(this);
        using var skip = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        skip.CancelAfter(TimeSpan.FromSeconds(3));
        _menuPlayback = skip;
        var token = skip.Token;
        Action? settle = null;
        JsonNode? previousBackground = null;
        var previousDialog = _dialog.Visibility;
        bool dismissedDialogue = false;
        void RevealTable()
        {
            if (_dialog.Visibility != Visibility.Visible) return;
            // This is the dialogue just acknowledged by the player, not the
            // following reply. Reveal only the preceding table; never build
            // fighters from the future result to play a cue.
            _dialog.Visibility = Visibility.Collapsed;
            dismissedDialogue = true;
            _scene.UpdateLayout();
        }
        int existingFrames = frames.Count(frame => String(frame["kind"]) is not ("card_use" or "card_result"));
        int duration = Math.Clamp(1000 / Math.Max(1, existingFrames), 45, 175);
        int cueDuration = Math.Clamp(1500 / frames.Length, 45, 210);
        try
        {
            for (int i = 0; i < frames.Length; i++)
            {
                var frame = frames[i];
                token.ThrowIfCancellationRequested();
                if (CtrlDown()) break;
                if (String(frame["kind"]) is "card_use" or "card_result")
                {
                    if (_battle.Visibility == Visibility.Visible && _menuPlaybackHost.Visibility == Visibility.Visible)
                        EndNextMenuPlayback();
                    RevealTable();
                    LogThrough(i + 1);
                    JsonObject? numeric = i + 1 < frames.Length && String(frame["kind"]) == "card_result" &&
                        String(frames[i + 1]["kind"]) == "life_change" && JsonNode.DeepEquals(frame["target"], frames[i + 1]["target"])
                        ? frames[i + 1] : null;
                    var playback = TryPlayCardCueAsync(frame, result, cueDuration, token);
                    if (numeric is not null)
                    {
                        bool sameBattle = Integer(frame["battle_id"]) is int bid
                            ? _battle.MatchesCueBattle(bid) && (Integer(result["battle"]?["id"]) is not int next || next == bid)
                            : _battle.Visibility != Visibility.Visible;
                        if (sameBattle) await Task.WhenAll(playback, PlayNumericEffectAsync([numeric], motionEnabled, cueDuration, token));
                        else await playback;
                        i++;
                    }
                    else await playback;
                    continue;
                }
                if (String(frame["kind"]) == "life_change")
                {
                    if (_battle.Visibility == Visibility.Visible && _menuPlaybackHost.Visibility == Visibility.Visible)
                        EndNextMenuPlayback();
                    // Animate distinct targets simultaneously, but don't merge separate
                    // hit/heal events affecting the same fighter.
                    string? Key(JsonObject effect) => effect["target"]?.ToJsonString();
                    var targets = new HashSet<string?> { Key(frame) };
                    int end = i + 1;
                    while (end < frames.Length && String(frames[end]["kind"]) == "life_change" &&
                        targets.Add(Key(frames[end]))) end++;
                    RevealTable();
                    await PlayNumericEffectAsync(frames[i..end], motionEnabled, duration, token);
                    i = end - 1;
                    continue;
                }
                if (String(frame["kind"]) == "card_effect")
                {
                    // The current party stays on screen during NEXT menu movement.
                    // Restore the battle layer if there is a fighter to animate there.
                    if (_battle.Visibility == Visibility.Visible && _menuPlaybackHost.Visibility == Visibility.Visible)
                        EndNextMenuPlayback();
                    RevealTable();
                    await TryPlayCardEffectAsync(frame, duration, token);
                    continue;
                }
                if (String(frame["kind"]) == "wsn_enemy_cards")
                {
                    if (_menuPlaybackHost.Visibility == Visibility.Visible) EndNextMenuPlayback();
                    if (_battle.Visibility == Visibility.Visible && frame["cards"] is JsonArray enemyMoves)
                        await _battle.PlayWsnEnemyMovesAsync(enemyMoves, duration, token);
                    continue;
                }
                var snapshot = frame["scene"] as JsonObject;
                // Old checkpoint formats may expose only movement coordinates. Use the last
                // known table in that case; without a known table there is nothing safe to draw.
                var cards = hasTimeline ? snapshot?["cards"] as JsonArray : table;
                if (cards is null) continue;
                var menu = await BuildMenuFrameAsync(frame, cards, images, hasTimeline, duration, token);
                if (menu is null) continue;
                var (views, animation, frameDuration, nextTable) = menu;
                if (nextTable is not null) table = nextTable;

                var background = snapshot?["background_layers"] ?? snapshot?["background"];
                if (background is not null && !JsonNode.DeepEquals(background, previousBackground))
                {
                    await LoadLayersAsync(background is JsonArray layers ? layers.ToArray() : [background], token, snapshot ?? result);
                    previousBackground = background;
                }
                token.ThrowIfCancellationRequested();
                _dialog.Visibility = Visibility.Collapsed;
                _area.Opacity = _frontHost.Opacity = _positionedHost.Opacity = _campCards.Opacity = _campShade.Opacity = _battle.Opacity = 0;
                _menuPlaybackCards.Children.Clear();
                ClearLayeredPlaybackTiles();
                if (_wsn && HasLayeredCells)
                {
                    // Reuse the authored planes during movement so overlay cells
                    // keep covering lower-layer cards throughout the animation.
                    foreach (var tile in _positionedTiles) tile.Opacity = 0;
                    _positionedHost.Opacity = _frontHost.Opacity = 1;
                    _positionedHost.Visibility = _frontHost.Visibility = Visibility.Visible;
                    foreach (var (tile, _) in views)
                    {
                        var plane = Canvas.GetZIndex(tile) > SceneLayerZ(PartyLayer, card: true)
                            ? _frontCards : _positionedCards;
                        plane.Children.Add(tile);
                        _layeredPlaybackTiles.Add((plane, tile));
                    }
                }
                else foreach (var (tile, _) in views) _menuPlaybackCards.Children.Add(tile);
                ReadSceneFraming(snapshot ?? result);
                _menuPlaybackHost.Visibility = Visibility.Visible;
                FitSceneLayers(_scene.ActualWidth, _sceneViewportHeight);
                settle = () =>
                {
                    foreach (var (tile, destination) in views)
                        if (destination is Point end) Place(tile, end);
                    animation.Stop();
                };
                if (animation.Children.Count > 0)
                {
                    animation.Begin();
                    await Task.Delay(frameDuration, token);
                    settle();
                    settle = null;
                    // Keep the completed pose for one frame. A second move in the same reply
                    // starts from this authored destination, not from the first or last screen.
                    await Task.Delay(25, token);
                }
                settle = null;
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { }
        finally
        {
            LogThrough(frames.Length);
            settle?.Invoke();
            if (dismissedDialogue && _menuPlaybackHost.Visibility != Visibility.Visible)
                _dialog.Visibility = previousDialog;
            _menuPlayback = null;
        }
    }

    // Cache only within one reply. Area changes can reuse IDs for different artwork.
    private sealed class PlaybackImages(AdventureScreen screen)
    {
        private readonly Dictionary<string, ImageSource?> _art = new(StringComparer.Ordinal);
        private readonly Dictionary<int, (JsonArray Image, ImageSource? Source)> _embeddedArt = new();

        internal async Task<ImageSource?> ReadAsync(TableCard tableCard, JsonObject card, int id)
        {
            string asset = tableCard.ImagePath ?? "";
            ImageSource? source;
            if ((card["image_layers"] ?? card["image"]) is JsonArray { Count: > 0 } image)
            {
                // Different embedded cards have the same empty path. Snapshots may also
                // reuse an ID after an area change, so compare the actual image bytes.
                if (_embeddedArt.TryGetValue(id, out var cached) && JsonNode.DeepEquals(cached.Image, image))
                    source = cached.Source;
                else
                {
                    source = await screen.ReadCardImageAsync(card);
                    _embeddedArt[id] = (image, source);
                }
            }
            else if (!_art.TryGetValue(asset, out source))
            {
                source = asset.Length == 0 ? null : await screen.ReadCardImageAsync(card);
                _art[asset] = source;
            }
            return source;
        }
    }

    private sealed record MenuFrame(List<(Viewbox Tile, Point? Destination)> Views,
        Storyboard Animation, int Duration, JsonArray? NextTable);

    private async Task<MenuFrame?> BuildMenuFrameAsync(JsonObject frame, JsonArray cards,
        PlaybackImages images, bool hasTimeline, int duration, CancellationToken token)
    {
        bool wsn = frame["wsn"]?.GetValue<bool>() == true;
        var moving = ReadCardMoves((JsonArray)frame["cards"]!);
        if (moving.Count == 0) return null;
        var mode = String(frame["animation"]);
        if (mode is not ("slide" or "flip")) return null;
        bool flip = mode == "flip";
        var views = new List<(Viewbox Tile, Point? Destination)>();
        var nextTable = hasTimeline ? null : new JsonArray();
        var animation = new Storyboard();
        int frameDuration = wsn ? 0 : duration;
        foreach (var card in cards.OfType<JsonObject>())
        {
            token.ThrowIfCancellationRequested();
            var tableCard = new TableCard(card);
            if (tableCard.Id is not int id || tableCard.Position is not Point position) continue;
            bool moves = moving.TryGetValue(id, out var move);
            string label = tableCard.Label ?? "";
            var source = await images.ReadAsync(tableCard, card, id);
            token.ThrowIfCancellationRequested();
            var artElement = TableCardArt(source, battlefield: false, withMargin: true);
            double scale = tableCard.SnapshotScale;
            var tile = CreateSnapshotCard(label, artElement, TableCardWidth * scale,
                rawAccessibility: true);
            int milliseconds = moves && wsn ? CardMotion.WsnMoveMilliseconds(move.Speed, duration) : duration;
            bool animate = moves && milliseconds > 0;
            Place(tile, animate ? move.From : position);
            if (wsn) Canvas.SetZIndex(tile, SceneLayerZ(tableCard.Layer, card: true));
            if (animate)
            {
                double oldScale = wsn ? move.FromScale / Math.Max(1, move.ToScale) : 1;
                CardMotion.AddAuthorMove(animation, tile, move.To.X - move.From.X, move.To.Y - move.From.Y,
                    flip, milliseconds, oldScale);
                frameDuration = Math.Max(frameDuration, milliseconds);
            }
            views.Add((tile, animate ? move.To : null));
            if (nextTable is not null)
            {
                var copy = (JsonObject)card.DeepClone();
                if (moves) { copy["x"] = move.To.X; copy["y"] = move.To.Y; }
                nextTable.Add(copy);
            }
        }
        if (animation.Children.Count == 0 && !wsn) return null;
        return new(views, animation, frameDuration, nextTable);
    }

    private void ClearLayeredPlaybackTiles()
    {
        foreach (var (plane, tile) in _layeredPlaybackTiles) plane.Children.Remove(tile);
        _layeredPlaybackTiles.Clear();
    }

    private void EndNextMenuPlayback()
    {
        if (_menuPlaybackHost.Visibility != Visibility.Visible) return;
        _menuPlaybackHost.Visibility = Visibility.Collapsed;
        _menuPlaybackCards.Children.Clear();
        ClearLayeredPlaybackTiles();
        foreach (var tile in _positionedTiles) tile.Opacity = 1;
        _area.Opacity = _frontHost.Opacity = _positionedHost.Opacity = _campCards.Opacity = _campShade.Opacity = _battle.Opacity = 1;
        FitSceneLayers(_scene.ActualWidth, _sceneViewportHeight);
    }

    private readonly record struct MenuMove(Point From, Point To, double FromScale, double ToScale, int? Speed);

    private static Dictionary<int, MenuMove> ReadCardMoves(JsonArray cards)
    {
        var result = new Dictionary<int, MenuMove>();
        foreach (var card in cards.OfType<JsonObject>())
        {
            if (Integer(card["id"]) is int id && ReadPoint(card["from"] as JsonObject) is Point from &&
                ReadPoint(card["to"] as JsonObject) is Point to)
                result[id] = new(from, to,
                    Number(card["from"]?["scale"]) ?? 100, Number(card["to"]?["scale"]) ?? 100,
                    Integer(card["speed"]));
        }
        return result;
    }

    private static int? Integer(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out int count) ? count : null;

    private static double? Number(JsonNode? node) => node is JsonValue value &&
        value.TryGetValue<double>(out double count) && double.IsFinite(count) ? count : null;

    private static string? String(JsonNode? node) => node is JsonValue value &&
        value.TryGetValue<string>(out string? text) ? text : null;

}
