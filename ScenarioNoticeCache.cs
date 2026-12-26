using Microsoft.UI.Xaml.Media;

namespace IWA;

// This cache is scoped to a single board, not persisted or shared with gameplay.
// The value is the decoded notice bitmap; ScenarioDensityArt owns its small
// per-density cache and selects the correct density when the image is attached.
internal sealed class ScenarioNoticeCache
{
    private const long Budget = 128L * 1024 * 1024;
    private const int MaxEntries = 64;
    private sealed record Entry(ScenarioView Work, ImageSource Source, long Cost);
    private readonly Dictionary<ScenarioView, LinkedListNode<Entry>> _entries = new();
    private readonly LinkedList<Entry> _recent = new();
    private long _cost;

    internal bool TryGet(ScenarioView work, out ImageSource? source)
    {
        source = null;
        if (!_entries.TryGetValue(work, out var node)) return false;
        _recent.Remove(node);
        _recent.AddFirst(node);
        source = node.Value.Source;
        return true;
    }

    internal void Put(ScenarioView work, ImageSource source, ScenarioImageLayers.Variant[] variants)
    {
        var (width, height) = ScenarioArtViewport.PixelSize(source);
        if (width <= 0 || height <= 0) return;
        long bytes = (long)width * height * 4;
        // A density plan retains compressed variants and at most two decoded
        // dense rasters in addition to the baseline. Decode is already bounded
        // to 8,000,000 pixels. Reserve that upper bound before retaining a plan.
        if (variants.Length > 0)
            bytes += 2L * 8_000_000 * 4 + variants.Sum(variant => variant.Image.LongLength);
        if (bytes > Budget) return;
        if (_entries.Remove(work, out var previous))
        {
            _recent.Remove(previous);
            _cost -= previous.Value.Cost;
        }
        while (_recent.Last is { } oldest && (_cost + bytes > Budget || _entries.Count >= MaxEntries))
        {
            _recent.RemoveLast();
            _entries.Remove(oldest.Value.Work);
            _cost -= oldest.Value.Cost;
        }
        _entries[work] = _recent.AddFirst(new Entry(work, source, bytes));
        _cost += bytes;
    }

    internal void Clear()
    {
        _entries.Clear();
        _recent.Clear();
        _cost = 0;
    }
}
