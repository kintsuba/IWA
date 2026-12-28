using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using System.Text.Json.Nodes;
using Windows.Foundation;

namespace IWA;

internal sealed partial class BattlePanel
{
    private const double AuthoredWidth = 632;
    private const double AuthoredHeight = 420;
    private readonly Canvas _authoredArena = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Top,
        Visibility = Visibility.Collapsed
    };
    // The authored 632×420 surface clips scenery and characters, but not the
    // modern action captions, which live just below that surface.
    private readonly Canvas _authoredFighters = new();
    private readonly List<(Viewbox View, double X, double Y, double Width, double Height)> _authoredCells = [];

    // Cells in WSN authored battles share the same layer order as fighters. The
    // viewboxes only scale logical pixels; they never intercept target clicks.
    internal void SetAuthoredCells(IEnumerable<(FrameworkElement Element, int Layer)> cells)
    {
        foreach (var cell in _authoredCells) _authoredFighters.Children.Remove(cell.View);
        _authoredCells.Clear();
        foreach (var (element, layer) in cells)
        {
            var view = new Viewbox { Child = element, IsHitTestVisible = false, Stretch = Stretch.Fill,
                StretchDirection = StretchDirection.Both };
            Canvas.SetZIndex(view, AdventureScreen.SceneLayerZ(layer, card: false));
            _authoredCells.Add((view, Canvas.GetLeft(element), Canvas.GetTop(element), element.Width, element.Height));
        }
        if (UsesAuthoredLayout)
        {
            AddAuthoredCells();
            FitAuthoredFighters();
        }
    }

    private void AddAuthoredCells()
    {
        foreach (var cell in _authoredCells)
            if (!_authoredFighters.Children.Contains(cell.View)) _authoredFighters.Children.Add(cell.View);
    }
    private readonly RectangleGeometry _authoredClip = new();
    private Rect _lastAuthoredBounds;
    private bool UsesAuthoredLayout => _view?["battle"]?["auto_arrange"]?.GetValue<bool>() == false;

    internal event Action? AuthoredLayoutChanged;

    private void SetAuthoredLayout(bool authored)
    {
        _enemyScroll.Visibility = _allyScroll.Visibility = authored ? Visibility.Collapsed : Visibility.Visible;
        _authoredArena.Visibility = authored ? Visibility.Visible : Visibility.Collapsed;
        if (!authored) NotifyAuthoredLayoutChanged();
    }

    private void FitAuthoredFighters()
    {
        double availableWidth = Math.Max(0, _tableScroll.ActualWidth - _board.Margin.Left - _board.Margin.Right);
        double availableHeight = Math.Max(0, _tableScroll.ActualHeight - _board.Margin.Top - _board.Margin.Bottom);
        double captionHeight = Ready ? _intentStripHeight + IntentGap + IntentTrailingGap + _allyRouteGap : 0;
        if (availableWidth <= 0 || availableHeight <= 0) return;
        // The floating badge never changes the authored stage's scale or origin.
        double widthScale = Math.Min(availableWidth / AuthoredWidth, CardFace.DefaultWidth / PartyRow.ClassicWidth);
        double scale = Math.Min(widthScale, Math.Max(0.25, (availableHeight - captionHeight) / AuthoredHeight));
        double stageWidth = AuthoredWidth * scale, stageHeight = AuthoredHeight * scale;
        _board.RowSpacing = 0;
        _board.Height = Math.Max(availableHeight, stageHeight + captionHeight);
        _board.RowDefinitions[0].Height = new GridLength(_board.Height);
        _board.RowDefinitions[1].Height = new GridLength(0);
        _authoredArena.Width = _authoredFighters.Width = stageWidth;
        _authoredArena.Height = stageHeight + captionHeight;
        _authoredFighters.Height = stageHeight;
        // Center the complete stage rather than its visible cards: card
        // visibility changes must not pan or zoom the authored coordinates.
        _authoredArena.Margin = new Thickness(0, Math.Max(0, (_board.Height - _authoredArena.Height) / 2), 0, 0);
        _authoredClip.Rect = new Rect(0, 0, stageWidth, stageHeight);
        _authoredFighters.Clip = _authoredClip;
        foreach (var (view, x, y, width, height) in _authoredCells)
        {
            view.Width = width * scale;
            view.Height = height * scale;
            Canvas.SetLeft(view, x * scale);
            Canvas.SetTop(view, y * scale);
        }
        foreach (var enemy in Enemies.OfType<System.Text.Json.Nodes.JsonObject>())
        {
            int id = enemy["id"]!.GetValue<int>();
            if (!_enemyCards.TryGetValue(id, out var card)) continue;
            double percentage = enemy["scale"]?.GetValue<double>() ?? 100;
            if (percentage <= 0) percentage = 100;
            CardFace.Resize(card.Host, PartyRow.ClassicWidth * scale * percentage / 100, portrait: true);
            Canvas.SetLeft(card.Host, (enemy["x"]?.GetValue<double>() ?? 0) * scale);
            Canvas.SetTop(card.Host, (enemy["y"]?.GetValue<double>() ?? 0) * scale);
        }
        foreach (var (slot, card) in _memberCards)
        {
            double x = (PartyRow.ClassicLeft + PartyRow.ClassicStep * slot) * scale;
            double width = PartyRow.ClassicWidth * scale;
            CardFace.Resize(card.Host, width, portrait: true);
            Canvas.SetLeft(card.Host, x);
            Canvas.SetTop(card.Host, PartyRow.ClassicTop * scale);
            if (_intents.TryGetValue(slot, out var intent))
            {
                intent.Container.Width = width;
                Canvas.SetLeft(intent.Container, x);
                Canvas.SetTop(intent.Container, PartyRow.ClassicTop * scale + CardFace.HeightFor(width, portrait: true) + IntentGap);
            }
        }
        _targetLines.Refresh();
    }

    internal async Task PlayWsnEnemyMovesAsync(JsonArray moves, int fallback, CancellationToken cancellation)
    {
        // An auto-layout battle may first become authored after this reply; the
        // normal final redraw places the cards there. Animate nodes that were
        // already visible on the authored game surface without an extra rebuild.
        if (!UsesAuthoredLayout || _authoredFighters.ActualWidth <= 0) return;
        double stageScale = _authoredFighters.ActualWidth / AuthoredWidth;
        var animation = new Storyboard();
        var settle = new List<Action>();
        int duration = 0;
        foreach (var move in moves.OfType<JsonObject>())
        {
            if (move["id"]?.GetValue<int>() is not int id || !_enemyCards.TryGetValue(id, out var fighter)
                || move["from"] is not JsonObject from || move["to"] is not JsonObject to) continue;
            var card = fighter.Host;
            double x0 = (from["x"]?.GetValue<double>() ?? 0) * stageScale;
            double y0 = (from["y"]?.GetValue<double>() ?? 0) * stageScale;
            double x1 = (to["x"]?.GetValue<double>() ?? 0) * stageScale;
            double y1 = (to["y"]?.GetValue<double>() ?? 0) * stageScale;
            double oldScale = Math.Max(1, from["scale"]?.GetValue<double>() ?? 100);
            double newScale = Math.Max(1, to["scale"]?.GetValue<double>() ?? 100);
            int layer = to["layer"]?.GetValue<int>() ?? 100;
            int milliseconds = CardMotion.WsnMoveMilliseconds(move["speed"]?.GetValue<int>(), fallback);
            var oldTransform = card.RenderTransform;
            var oldOrigin = card.RenderTransformOrigin;
            CardFace.Resize(card, PartyRow.ClassicWidth * stageScale * newScale / 100, portrait: true);
            Canvas.SetLeft(card, milliseconds > 0 ? x0 : x1);
            Canvas.SetTop(card, milliseconds > 0 ? y0 : y1);
            Canvas.SetZIndex(card, AdventureScreen.SceneLayerZ(layer, card: true));
            if (milliseconds > 0)
            {
                CardMotion.AddAuthorMove(animation, card, x1-x0, y1-y0, true, milliseconds, oldScale/newScale);
                duration = Math.Max(duration, milliseconds);
            }
            settle.Add(() =>
            {
                Canvas.SetLeft(card, x1);
                Canvas.SetTop(card, y1);
                card.RenderTransform = oldTransform;
                card.RenderTransformOrigin = oldOrigin;
            });
        }
        try
        {
            if (animation.Children.Count > 0)
            {
                cancellation.ThrowIfCancellationRequested();
                animation.Begin();
                await Task.Delay(duration, cancellation);
            }
        }
        finally
        {
            if (animation.Children.Count > 0) animation.Stop();
            foreach (var apply in settle) apply();
        }
    }

    internal bool TryGetAuthoredTransform(FrameworkElement relativeTo, out CompositeTransform? transform)
    {
        transform = null;
        if (!UsesAuthoredLayout || Visibility != Visibility.Visible || !_authoredFighters.IsLoaded ||
            _authoredFighters.ActualWidth <= 0 || _authoredFighters.ActualHeight <= 0) return false;
        var origin = _authoredFighters.CoordinatesFrom(relativeTo);
        double scale = _authoredFighters.ActualWidth / AuthoredWidth;
        transform = new CompositeTransform { ScaleX = scale, ScaleY = scale, TranslateX = origin.X, TranslateY = origin.Y };
        return true;
    }

    private void NotifyAuthoredLayoutChanged()
    {
        Rect bounds = default;
        if (TryGetAuthoredTransform(this, out var transform) && transform is not null)
            bounds = new Rect(transform.TranslateX, transform.TranslateY, _authoredFighters.ActualWidth, _authoredFighters.ActualHeight);
        if (bounds == _lastAuthoredBounds) return;
        _lastAuthoredBounds = bounds;
        AuthoredLayoutChanged?.Invoke();
    }
}
