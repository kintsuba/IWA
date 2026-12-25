using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class AdventureScreen
{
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
                Children = { new Border { Background = Brush(0x30262A), Padding = new Thickness(4, 2, 4, 2),
                    MaxWidth = 150, Child = actor }, card } };
        }
        else
        {
            string? outcome = String(cue["outcome"]);
            string? life = String(cue["life"]);
            var (label, color) = (outcome, life) switch
            {
                ("avoided", _) => ("回避", 0xAEDCFF),
                ("resisted", "damage") => ("抵抗・ダメージ", 0xF4D595),
                ("resisted", _) => ("抵抗", 0xF4D595),
                ("no_effect", _) => ("効果なし", 0xDBD5DC),
                ("applied", "damage") => ("ダメージ", 0xFFC29D),
                ("applied", "heal") => ("回復", 0xB9FFB3),
                ("applied", "absorb") => ("吸収・回復", 0xB9FFB3),
                ("applied", _) => ("効果あり", 0xF5E1B0),
                _ => ("", 0)
            };
            if (label.Length == 0) return;
            accessible = $"{name}：{label}";
            content = new Border { Background = Brush(0x30262A), BorderBrush = Brush((uint)color),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 3, 6, 3), Child = Text(label, 14, Brush((uint)color)) };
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
}
