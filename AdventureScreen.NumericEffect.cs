using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class AdventureScreen
{
    // The canvas is a visual overlay, not part of the battle/party card measure pass.
    private readonly Canvas _numericEffectLayer = new() { IsHitTestVisible = false };

    private async Task PlayNumericEffectAsync(JsonObject[] events, bool motionEnabled, int timelineDuration,
        CancellationToken token)
    {
        if (!NumericDisplay.ShowNumbers || !_active || CtrlDown()) return;
        var motion = new Storyboard();
        int duration = motionEnabled ? Math.Clamp(timelineDuration * 2 + 80, 190, 430) : 200;
        var used = new Dictionary<(string Side, int Id), int>();
        var labels = new List<FrameworkElement>();
        try
        {
            foreach (var effect in events)
            {
                if (effect["target"] is not JsonObject target || Integer(target["id"]) is not int id ||
                    String(target["side"]) is not string side) continue;
                var card = _battle.Visibility == Visibility.Visible
                    ? _battle.CardForEffect(side, id)
                    : side == "party" && _party.Visibility == Visibility.Visible ? _party.CardForEffect(id) : null;
                if (card is not { IsLoaded: true, Visibility: Visibility.Visible, ActualWidth: > 0, ActualHeight: > 0 }) continue;
                var bounds = card.TransformToVisual(_numericEffectLayer).TransformBounds(
                    new Rect(0, 0, card.ActualWidth, card.ActualHeight));
                var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height * .45);
                if (!NumericTargetVisible(card, center)) continue;
                if (Integer(effect["damage"]) is > 0 and int damage) Add("−" + damage, false);
                if (Integer(effect["hp_recovered"]) is > 0 and int heal) Add("+" + heal, true);

                void Add(string value, bool healing)
                {
                    // The same fighter can be affected more than once in one reply. Keep their
                    // numbers separate without stacking multiple labels in exactly the same place.
                    var key = (side, id);
                    int offset = used.GetValueOrDefault(key);
                    used[key] = offset + 1;
                    double size = Math.Clamp(bounds.Width * .27, 18, 32);
                    var label = new Grid { IsHitTestVisible = false };
                    TextBlock NumberText(SolidColorBrush color) => new()
                    {
                        Text = value, FontSize = size, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                        FontFamily = UiFonts.For(FontRole.Status, preferMincho: _battle.Visibility == Visibility.Visible), Foreground = color,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                    };
                    // Offset copies provide a legible dark outline against either light or dark artwork.
                    foreach (var (x, y) in new (double, double)[] { (-1, -1), (-1, 1), (1, -1), (1, 1), (0, 2) })
                    {
                        var outline = NumberText(Brush(0x211A22));
                        outline.RenderTransform = new TranslateTransform { X = x, Y = y };
                        label.Children.Add(outline);
                    }
                    label.Children.Add(NumberText(healing ? Brush(0xB9FFB3) : Brush(0xFFC29D)));
                    AutomationProperties.SetName(label, healing ? $"回復 {value}" : $"ダメージ {value}");
                    AutomationProperties.SetAutomationId(label, "NumericLifeChange");
                    label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    Canvas.SetLeft(label, Math.Clamp(center.X - label.DesiredSize.Width / 2, 0,
                        Math.Max(0, ActualWidth - label.DesiredSize.Width)));
                    Canvas.SetTop(label, Math.Clamp(center.Y - label.DesiredSize.Height / 2 + offset * (size + 1),
                        0, Math.Max(0, _viewport.ActualHeight - label.DesiredSize.Height)));
                    _numericEffectLayer.Children.Add(label);
                    labels.Add(label);
                    if (!motionEnabled) return;
                    var translate = new TranslateTransform();
                    label.RenderTransform = translate;
                    Animate(translate, nameof(TranslateTransform.Y), 0, -Math.Max(10, size * .7));
                    Animate(label, nameof(UIElement.Opacity), 1, .05, duration / 2);
                }
            }
            if (labels.Count == 0) return;
            if (motion.Children.Count > 0) motion.Begin();
            await Task.Delay(duration, token);
        }
        finally
        {
            motion.Stop();
            foreach (var label in labels) _numericEffectLayer.Children.Remove(label);
        }

        void Animate(DependencyObject target, string property, double from, double to, int delay = 0)
        {
            var animation = new DoubleAnimation { From = from, To = to, BeginTime = TimeSpan.FromMilliseconds(delay),
                Duration = new Duration(TimeSpan.FromMilliseconds(duration - delay)) };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, property);
            motion.Children.Add(animation);
        }
    }

    private bool NumericTargetVisible(FrameworkElement card, Point center)
    {
        // Do not paint through a scroll viewport, a concealed or an inactive table layer.
        for (DependencyObject? element = card; element is not null && element != this; element = VisualTreeHelper.GetParent(element))
        {
            if (element is not FrameworkElement view) continue;
            if (view.Visibility != Visibility.Visible || view.Opacity == 0) return false;
            if (view is ScrollViewer || view == _viewport)
            {
                var bounds = view.TransformToVisual(_numericEffectLayer).TransformBounds(
                    new Rect(0, 0, view.ActualWidth, view.ActualHeight));
                if (!bounds.Contains(center)) return false;
            }
        }
        return center.X >= 0 && center.X <= ActualWidth && center.Y >= 0 && center.Y <= _viewport.ActualHeight;
    }
}
