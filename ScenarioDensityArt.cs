using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace IWA;

// The logical image dimensions never change with a density choice. The binding
// observes the actual transformed screen extent, including a containing Viewbox,
// and a change of XamlRoot rasterization scale after moving between monitors.
internal static class ScenarioDensityArt
{
    private sealed class Plan(ImageSource initial, double width, double height,
        Func<int, Task<ImageSource?>> render)
    {
        internal double Width { get; } = width;
        internal double Height { get; } = height;
        private readonly Dictionary<int, Task<ImageSource?>> _cache = new() { [1] = Task.FromResult<ImageSource?>(initial) };
        internal Task<ImageSource?> Get(int bucket)
        {
            if (_cache.TryGetValue(bucket, out var task)) return task;
            // Keep the initial bitmap and at most two recent dense rasters.
            foreach (int old in _cache.Keys.Where(k => k != 1).Take(Math.Max(0, _cache.Count - 2)).ToArray())
                _cache.Remove(old);
            return _cache[bucket] = render(bucket);
        }
    }

    private static readonly ConditionalWeakTable<ImageSource, Plan> Plans = new();
    private static readonly ConditionalWeakTable<Image, Binding> Bindings = new();

    internal static void Register(ImageSource initial, double width, double height, Func<int, Task<ImageSource?>> render)
        => Plans.Add(initial, new(initial, width, height, render));

    internal static int Bucket(double effective) =>
        effective >= 16 ? 16 : effective >= 8 ? 8 : effective >= 4 ? 4 : effective >= 2 ? 2 : 1;

    internal static void SetSource(Image image, ImageSource? source, bool adaptive = true)
    {
        if (Bindings.TryGetValue(image, out var existing))
        {
            existing.Detach();
            Bindings.Remove(image);
        }
        image.Source = source;
        if (adaptive && source is not null && Plans.TryGetValue(source, out var plan))
        {
            var binding = new Binding(image, plan);
            Bindings.Add(image, binding);
            binding.Attach();
        }
    }

    internal static async Task<ImageSource> BackgroundAsync(byte[] primary, ScenarioImageLayers.Variant[] variants,
        double width, double height, bool mask)
    {
        async Task<ImageSource?> Render(int bucket)
        {
            foreach (var variant in variants.Where(v => v.Density <= bucket)
                .Append(new(1, primary)).OrderByDescending(v => v.Density))
            {
                if (variant.Image.Length == 0) continue;
                try
                {
                    using var stream = new MemoryStream(variant.Image, writable: false);
                    return await ScenarioImages.ReadBackgroundAsync(stream, mask);
                }
                catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException
                    or System.Runtime.InteropServices.COMException)
                {
                    System.Diagnostics.Trace.TraceWarning("Could not display background density {0}: {1}",
                        variant.Density, error.Message);
                }
            }
            return new WriteableBitmap(1, 1); // Missing base must not borrow a higher-resolution variant early.
        }
        var initial = (await Render(1))!;
        Register(initial, width, height, Render);
        return initial;
    }

    internal static async Task<ImageSource?> NoticeAsync(byte[] primary, ScenarioImageLayers.Variant[] variants)
    {
        async Task<ImageSource?> Decode(byte[] bytes)
        {
            if (bytes.Length == 0) return null;
            try
            {
                using var stream = new MemoryStream(bytes, writable: false);
                return await ScenarioImages.ReadCardArtAsync(stream, 328, preservePixelSize: true);
            }
            catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException
                or System.Runtime.InteropServices.COMException) { return null; }
        }

        var initial = await Decode(primary);
        if (variants.Length == 0) return initial;
        var (width, height) = initial is null ? (0, 0) : ScenarioArtViewport.PixelSize(initial);
        if (initial is null)
        {
            foreach (var variant in variants.OrderBy(v => v.Density))
            {
                var source = await Decode(variant.Image);
                if (source is null) continue;
                var (w, h) = ScenarioArtViewport.PixelSize(source);
                width = Math.Max(1, w / variant.Density);
                height = Math.Max(1, h / variant.Density);
                initial = new WriteableBitmap(width, height);
                break;
            }
        }
        if (initial is null || width <= 0 || height <= 0) return initial;
        var baseline = initial;
        async Task<ImageSource?> Render(int bucket)
        {
            foreach (var variant in variants.Where(v => v.Density <= bucket).OrderByDescending(v => v.Density))
                if (await Decode(variant.Image) is { } source) return source;
            return baseline;
        }
        Register(initial, width, height, Render);
        return initial;
    }

    private sealed class Binding(Image image, Plan plan)
    {
        private XamlRoot? _root;
        private int _requested = 1;
        private bool _attached;
        private bool _active;

        internal void Attach()
        {
            _attached = true;
            image.Loaded += Loaded;
            image.Unloaded += Unloaded;
            if (image.IsLoaded) Start();
        }

        internal void Detach()
        {
            _attached = false;
            image.Loaded -= Loaded;
            image.Unloaded -= Unloaded;
            Stop();
        }

        private void Loaded(object sender, RoutedEventArgs e) => Start();
        private void Unloaded(object sender, RoutedEventArgs e) => Stop();

        private void Start()
        {
            if (_active) return;
            _active = true;
            _requested = 0;
            image.LayoutUpdated += LayoutUpdated;
            _root = image.XamlRoot;
            if (_root is not null) _root.Changed += RootChanged;
            Refresh();
        }

        private void Stop()
        {
            if (!_active) return;
            _active = false;
            image.LayoutUpdated -= LayoutUpdated;
            if (_root is not null) _root.Changed -= RootChanged;
            _root = null;
        }

        private void LayoutUpdated(object? sender, object e) => Refresh();
        private void RootChanged(XamlRoot sender, XamlRootChangedEventArgs e) => Refresh();

        private async void Refresh()
        {
            if (!_attached || !_active || image.ActualWidth <= 0 || image.ActualHeight <= 0 || _root is null) return;
            int bucket;
            try
            {
                var bounds = image.TransformToVisual(null).TransformBounds(
                    new Rect(0, 0, image.ActualWidth, image.ActualHeight));
                double scale = Math.Min(bounds.Width / plan.Width, bounds.Height / plan.Height) * _root.RasterizationScale;
                bucket = Bucket(scale + 0.0001);
            }
            catch (ArgumentException) { return; }
            catch (System.Runtime.InteropServices.COMException) { return; }
            if (bucket == _requested) return;
            _requested = bucket;
            try
            {
                var source = await plan.Get(bucket);
                if (_attached && _active && _requested == bucket && source is not null)
                    image.Source = source;
            }
            catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException
                or System.Runtime.InteropServices.COMException)
            {
                System.Diagnostics.Trace.TraceWarning("Could not resize scenario image density: {0}", error.Message);
            }
        }
    }
}
