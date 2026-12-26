using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private void RecordCardCue(JsonObject cue, JsonObject? numeric = null)
    {
        bool use = String(cue["kind"]) == "card_use";
        if (cue[use ? "actor" : "target"] is not JsonObject unit || Integer(unit["id"]) is not int id ||
            String(unit["side"]) is not string side) return;
        int? battle = Integer(cue["battle_id"]);
        string? name = battle is int b && _battle.MatchesCueBattle(b) ? _battle.CueFighterName(side, id) :
            side == "party" ? _inn.Members.ElementAtOrDefault(id) : null;
        name ??= String(cue["name"]);
        if (string.IsNullOrEmpty(name)) return;
        string line;
        if (use)
        {
            if (String(cue["card"]?["name"]) is not { Length: > 0 } card) return;
            line = $"{name}の「{card}」";
        }
        else
        {
            string label = (String(cue["reason"]), String(cue["outcome"]), String(cue["life"])) switch
            {
                ("immune", _, _) => "無効",
                (_, "avoided", _) => "回避",
                (_, "resisted", "damage") => "抵抗・ダメージ",
                (_, "resisted", _) => "抵抗",
                (_, "no_effect", _) => "効果なし",
                (_, _, "damage") => "ダメージ",
                (_, _, "heal") => "回復",
                (_, _, "absorb") => "吸収・回復",
                _ => "効果あり"
            };
            if (NumericDisplay.ShowNumbers && numeric is not null)
            {
                if (Integer(numeric["damage"]) is > 0 and int damage) label += $" −{damage}";
                if (Integer(numeric["hp_recovered"]) is > 0 and int heal) label += $" +{heal}";
            }
            if (cue["status_before"] is JsonArray before && cue["card_status"] is JsonObject after && after["status_effects"] is JsonArray)
            {
                var previous = BattleEffect.Read(new JsonObject { ["status_effects"] = before.DeepClone() });
                var current = BattleEffect.Read(after);
                var added = current.Except(previous).Select(e => e.Name);
                var removed = previous.Except(current).Select(e => e.Name + "解除");
                var changes = added.Concat(removed).ToArray();
                if (changes.Length > 0) label += "・" + string.Join("・", changes);
            }
            line = $"{name}：{label}";
        }
        if (battle is not null && Integer(cue["round"]) is > 0 and int round) line = $"{round}R  {line}";
        _log.AddBattle(line);
        _battle.AddRecentResult(battle, line);
    }

    private async Task TryPlayCardCueAsync(JsonObject cue, JsonNode result, int duration,
        CancellationToken cancellation)
    {
        bool use = String(cue["kind"]) == "card_use";
        if (!cue.ContainsKey("battle_id") || (cue["battle_id"] is not null && Integer(cue["battle_id"]) is null)) return;
        if (cue[use ? "actor" : "target"] is not JsonObject fighter ||
            Integer(fighter["id"]) is not int id || id < 0 ||
            String(fighter["side"]) is not string side) return;
        FrameworkElement? anchor;
        string? name;
        if (Integer(cue["battle_id"]) is int battleId)
        {
            if (!_battle.MatchesCueBattle(battleId) ||
                (Integer(result["battle"]?["id"]) is int next && next != battleId)) return;
            name = _battle.CueFighterName(side, id);
            anchor = _battle.CardForEffect(side, id);
        }
        else
        {
            if (_battle.Visibility == Visibility.Visible || side != "party" ||
                _party.Visibility != Visibility.Visible) return;
            anchor = _party.CardForEffect(id);
            name = _inn.Members.ElementAtOrDefault(id);
        }
        if (name is null || anchor is not { IsLoaded: true, Visibility: Visibility.Visible,
            ActualWidth: > 0, ActualHeight: > 0 }) return;
        var bounds = anchor.TransformToVisual(_numericEffectLayer).TransformBounds(
            new Rect(0, 0, anchor.ActualWidth, anchor.ActualHeight));
        var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        if (!NumericTargetVisible(anchor, center)) return;

        FrameworkElement content;
        string accessible;
        if (use)
        {
            if (String(cue["card"]?["name"]) is not { Length: > 0 } cardName) return;
            // Only the used header's embedded artwork is eligible. A missing
            // or oversized image uses the same kind icon as the hand.
            var kind = String(cue["card"]?["kind"]);
            var icon = kind switch { "skill" => Symbol.Favorite, "item" => Symbol.Library,
                "beast" => Symbol.ShowBcc, _ => Symbol.Play };
            FrameworkElement art = Icon(icon);
            if (String(cue["card"]?["image_base64"]) is { Length: > 0 and <= 65536 } encoded)
            {
                try
                {
                    using var stream = new MemoryStream(Convert.FromBase64String(encoded), writable: false);
                    if (stream.Length <= 48 * 1024 && await ScenarioImages.ReadCardArtAsync(stream, 132, cardMask: true) is { } source)
                        art = ScenarioArtViewport.Menu(source) ?? (FrameworkElement)new Image { Source = source, Stretch = Stretch.Uniform };
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                { System.Diagnostics.Trace.TraceWarning("Card cue image: {0}", ex.Message); }
            }
            cancellation.ThrowIfCancellationRequested();
            var card = new CardFace(cardName, art).Frame(width: Math.Clamp(bounds.Width * .72, 56, 86));
            accessible = $"{name}の「{cardName}」";
            var actor = Text(name, 12, Ivory);
            actor.TextAlignment = TextAlignment.Center;
            actor.TextTrimming = TextTrimming.CharacterEllipsis;
            content = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center,
                Children = { new Border { Background = Brush(OverlayCharcoal), Padding = new Thickness(4, 2, 4, 2),
                    MaxWidth = 150, Child = actor }, card } };
        }
        else
        {
            if (cue["card_status"] is JsonObject status)
            {
                if (Integer(cue["battle_id"]) is int) _battle.ApplyCueStatus(side, id, status);
                else if (side == "party") _party.ApplyCueStatus(id, status);
            }
            // Old engines did not specify the author's motion on this cue.
            // Do not guess when it is absent or explicitly disabled.
            if (CardMotion.Enabled && String(cue["visual"]) is "reverse" or "horizontal" or "vertical")
                await PlayResultMotionAsync(cue, anchor, bounds, duration, cancellation);
            return;
        }
        content.IsHitTestVisible = false;
        AutomationProperties.SetName(content, accessible);
        AutomationProperties.SetAutomationId(content, use ? "CardUseCue" : "CardResultCue");
        content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(content, Math.Clamp(center.X - content.DesiredSize.Width / 2, 0,
            Math.Max(0, ActualWidth - content.DesiredSize.Width)));
        Canvas.SetTop(content, Math.Clamp(center.Y - content.DesiredSize.Height / 2, 0,
            Math.Max(0, _viewport.ActualHeight - content.DesiredSize.Height)));
        try
        {
            cancellation.ThrowIfCancellationRequested();
            _numericEffectLayer.Children.Add(content);
            // Static card/result cues remain readable when Windows animations
            // are disabled. Ctrl/Space/Esc/pointer skip the same bounded timeline.
            await Task.Delay(Math.Clamp(duration + (use ? 65 : 25), 80, 275), cancellation);
        }
        finally { _numericEffectLayer.Children.Remove(content); }
    }
    private async Task PlayResultMotionAsync(JsonObject cue, FrameworkElement anchor, Rect bounds,
        int duration, CancellationToken token)
    {
        var outcome = String(cue["outcome"]);
        var life = String(cue["life"]);
        bool immune = String(cue["reason"]) == "immune";
        bool evade = outcome == "avoided" && !immune;
        bool barrier = immune || outcome == "resisted";
        bool heal = life is "heal" or "absorb";
        bool damage = life == "damage";
        if (!evade && !barrier && !heal && !damage) return;
        int ms = Math.Clamp(duration * 2, 130, 290);
        var motion = new Storyboard();
        var visuals = new List<FrameworkElement>();
        var original = anchor.RenderTransform;
        var origin = anchor.RenderTransformOrigin;
        double x = bounds.X + bounds.Width / 2, y = bounds.Y + bounds.Height * .49;
        void Animate(DependencyObject target, string property, params (double T, double Value)[] frames)
        {
            var animation = new DoubleAnimationUsingKeyFrames();
            foreach (var (t, value) in frames)
                animation.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(t * ms)), Value = value });
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, property);
            motion.Children.Add(animation);
        }
        Ellipse Light(double cx, double cy, double width, double height, uint color, bool ring = false)
        {
            var shape = new Ellipse { Width = width, Height = height, IsHitTestVisible = false,
                Fill = ring ? null : Brush(color),
                Stroke = ring ? Brush(color) : null, StrokeThickness = ring ? 2 : 0, RenderTransformOrigin = new(.5,.5) };
            Canvas.SetLeft(shape, cx - width / 2); Canvas.SetTop(shape, cy - height / 2);
            _numericEffectLayer.Children.Add(shape); visuals.Add(shape);
            return shape;
        }
        try
        {
            token.ThrowIfCancellationRequested();
            if (evade)
            {
                var move = new CompositeTransform();
                anchor.RenderTransform = move; anchor.RenderTransformOrigin = new(.5,.5);
                double shift = Math.Clamp(bounds.Width * .22, 12, 25) * (x < ActualWidth / 2 ? 1 : -1);
                Animate(move, nameof(CompositeTransform.TranslateX), (0, 0), (.25, shift), (.55, shift), (1, 0));
            }
            if (immune)
            {
                // A solid block is a brief shield outline and outward scatter,
                // not a recoloring of the portrait or a reflected attack.
                double w = bounds.Width * .80, h = bounds.Height * .78;
                var shield = new Polygon
                {
                    Width = w, Height = h, Stretch = Stretch.Fill,
                    Points = new PointCollection { new(0, 14), new(50, 0), new(100, 14),
                        new(94, 62), new(72, 87), new(50, 100), new(28, 87), new(6, 62) },
                    Stroke = Brush(0xD6F7FF), StrokeThickness = 3.5,
                    StrokeLineJoin = PenLineJoin.Round, Fill = null,
                    RenderTransformOrigin = new(.5, .5), IsHitTestVisible = false
                };
                Canvas.SetLeft(shield, x - w / 2); Canvas.SetTop(shield, y - h / 2);
                visuals.Add(shield); _numericEffectLayer.Children.Add(shield);
                var scale = new CompositeTransform(); shield.RenderTransform = scale;
                Animate(scale, nameof(CompositeTransform.ScaleX), (0, .86), (.20, 1.04), (1, 1.10));
                Animate(scale, nameof(CompositeTransform.ScaleY), (0, .86), (.20, 1.04), (1, 1.10));
                Animate(shield, nameof(UIElement.Opacity), (0, 0), (.18, 1), (.52, .92), (1, 0));
                var flash = Light(x, y, w * .82, h * .78, 0x84DFFF, true);
                var pulse = new CompositeTransform(); flash.RenderTransform = pulse;
                Animate(pulse, nameof(CompositeTransform.ScaleX), (0, .65), (.25, 1), (1, 1.38));
                Animate(pulse, nameof(CompositeTransform.ScaleY), (0, .65), (.25, 1), (1, 1.38));
                Animate(flash, nameof(UIElement.Opacity), (0, 0), (.20, .95), (.42, .8), (1, 0));
                for (int i = 0; i < 8; i++)
                {
                    double angle = (i + .5) * Math.Tau / 8;
                    double dx = Math.Cos(angle) * w * .46, dy = Math.Sin(angle) * h * .42;
                    var spark = Light(x + dx, y + dy, 13, 3.5, 0xEBFBFF);
                    var move = new CompositeTransform { Rotation = angle * 180 / Math.PI };
                    spark.RenderTransform = move;
                    Animate(move, nameof(CompositeTransform.TranslateX), (0, 0), (.20, 0), (1, dx * .40));
                    Animate(move, nameof(CompositeTransform.TranslateY), (0, 0), (.20, 0), (1, dy * .40));
                    Animate(spark, nameof(UIElement.Opacity), (0, 0), (.18, 0), (.35, 1), (.65, .9), (1, 0));
                }
            }
            else if (barrier)
            {
                // Resistance is just two staggered ripples. No tinted fill.
                for (int i = 0; i < 2; i++)
                {
                    double delay = i * .22;
                    var ripple = Light(x, y, bounds.Width * .80, bounds.Height * .76, 0xEEE5D0, true);
                    ripple.StrokeThickness = i == 0 ? 2 : 1.5;
                    var scale = new CompositeTransform(); ripple.RenderTransform = scale;
                    Animate(scale, nameof(CompositeTransform.ScaleX), (0, .65), (delay + .20, .86), (1, 1.26));
                    Animate(scale, nameof(CompositeTransform.ScaleY), (0, .65), (delay + .20, .86), (1, 1.26));
                    Animate(ripple, nameof(UIElement.Opacity), (0, 0), (delay, 0), (delay + .16, 1), (1, 0));
                }
            }
            if (damage && !immune || heal)
            {
                uint color = heal ? 0xB9FFB3u : 0xFFC29Du;
                int count = barrier ? 4 : 9;
                for (int i = 0; i < count; i++)
                {
                    double angle = i * Math.Tau / count;
                    double dx = Math.Cos(angle) * bounds.Width * (barrier ? .22 : .42);
                    double dy = Math.Sin(angle) * bounds.Height * (barrier ? .17 : .34);
                    var particle = Light(x + dx * .32, y + dy * .32, heal ? 6 : 11, heal ? 10 : 4, color);
                    var move = new CompositeTransform { Rotation = heal ? 0 : angle * 180 / Math.PI };
                    particle.RenderTransform = move;
                    Animate(move, nameof(CompositeTransform.TranslateX), (0, 0), (1, dx));
                    Animate(move, nameof(CompositeTransform.TranslateY), (0, 0), (1, heal ? dy - bounds.Height * .20 : dy));
                    Animate(particle, nameof(UIElement.Opacity), (0, .55), (.20, 1), (.43, .95), (1, 0));
                }

            }
            if (life == "absorb" && cue["source"] is JsonObject source && Integer(source["id"]) is int sourceId &&
                String(source["side"]) is string sourceSide && _battle.Visibility == Visibility.Visible &&
                _battle.CardForEffect(sourceSide, sourceId) is { IsLoaded: true } from)
            {
                var point = from.TransformToVisual(_numericEffectLayer).TransformPoint(new Point(from.ActualWidth / 2, from.ActualHeight / 2));
                if (NumericTargetVisible(from, point))
                {
                    var orb = Light(point.X, point.Y, 12, 12, 0xD2FFC5);
                    var move = new CompositeTransform(); orb.RenderTransform = move;
                    Animate(move, nameof(CompositeTransform.TranslateX), (0, 0), (1, x - point.X));
                    Animate(move, nameof(CompositeTransform.TranslateY), (0, 0), (.5, (y - point.Y) * .5 - 16), (1, y - point.Y));
                    Animate(orb, nameof(UIElement.Opacity), (0, 0), (.2, 1), (.8, 1), (1, 0));
                }
            }
            if (motion.Children.Count > 0) motion.Begin();
            await Task.Delay(ms, token);
        }
        finally
        {
            motion.Stop();
            if (evade) { anchor.RenderTransform = original; anchor.RenderTransformOrigin = origin; }
            foreach (var visual in visuals) _numericEffectLayer.Children.Remove(visual);
        }
    }

}
