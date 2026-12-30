using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace IWA;

internal sealed class PartyFormationGestures
{
    private readonly FrameworkElement _screen;
    private readonly Canvas _overlay;
    private readonly ScrollViewer _scroll;
    private readonly FrameworkElement _party;
    private readonly FrameworkElement _roster;
    private readonly PartyRow _members;
    private readonly Func<AdventurerView, Task>? _enlist;
    private readonly Func<int, int, Task>? _move;
    private readonly Func<int, Task>? _dismiss;
    private readonly Action<ListViewItem>? _openWaiting;
    private readonly DispatcherTimer _autoScroll = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private Press? _press;
    private FrameworkElement? _target;
    private FrameworkElement? _preview;
    private Point _position;
    private bool _suppressClick;
    internal bool IsDragging => _press?.Dragging == true || _suppressClick;

    internal PartyFormationGestures(FrameworkElement screen, Canvas overlay, ScrollViewer scroll,
        FrameworkElement party, FrameworkElement roster, PartyRow members,
        Func<AdventurerView, Task>? enlist, Func<int, int, Task>? move, Func<int, Task>? dismiss, Action<ListViewItem>? openWaiting = null)
    {
        _screen = screen;
        _overlay = overlay;
        _scroll = scroll;
        _party = party;
        _roster = roster;
        _members = members;
        _enlist = enlist;
        _move = move;
        _dismiss = dismiss;
        _openWaiting = openWaiting;
        _autoScroll.Tick += (_, _) => ScrollAtEdge();
        _screen.Unloaded += (_, _) => FinishPress();
        _screen.SizeChanged += (_, _) => { if (_press?.Dragging == true) FinishPress(); };
        _screen.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, args) => Track(args)), true);
        _screen.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(async (_, args) => await DropAsync(args)), true);
        if (_move is null && _dismiss is null) return;
        foreach (var button in members.MemberButtons)
            Attach(new Source(button, null), _dismiss is null ? null : () => _dismiss(_members.SlotOf(button)));
    }

    internal void AttachWaiting(ListViewItem item, AdventurerView adventurer)
    {
        // When enlistment is unavailable, let native ListView clicks open details.
        // Do not capture the pointer or start a drag preview for a disabled action.
        if (_enlist is not null)
            Attach(new Source(item, adventurer), null);
    }

    private void Attach(Source source, Func<Task>? doubleClick)
    {
        var element = source.Element;
        element.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, args) =>
        {
            if (source.Adventurer is not null && IsRowButton(args.OriginalSource, element)) return;
            var point = args.GetCurrentPoint(_screen);
            if (!point.Properties.IsLeftButtonPressed) return;
            FinishPress();
            if (element.CapturePointer(args.Pointer))
                _press = new Press(source, args.Pointer.PointerId, point.Position);
        }), true);
        element.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, args) =>
        {
            if (_press is not { } press || press.PointerId != args.Pointer.PointerId) return;
            // WinUI can report capture loss before the release bubbles up.
            element.DispatcherQueue.TryEnqueue(() =>
            {
                if (ReferenceEquals(_press, press)) FinishPress();
            });
        }), true);
        element.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler((_, args) =>
        {
            if (_press?.PointerId == args.Pointer.PointerId) FinishPress();
        }), true);
        if (doubleClick is not null)
            element.AddHandler(UIElement.DoubleTappedEvent, new DoubleTappedEventHandler(async (_, args) =>
            {
                if (_press is { Dragging: true } ||
                    (source.Adventurer is not null && IsRowButton(args.OriginalSource, element))) return;
                args.Handled = true;
                await doubleClick();
            }), true);
    }

    private static bool IsRowButton(object originalSource, FrameworkElement row)
    {
        for (var node = originalSource as UIElement; node is not null && node != row;
            node = VisualTreeHelper.GetParent(node) as UIElement)
            if (node is Button) return true;
        return false;
    }

    private void Track(PointerRoutedEventArgs args)
    {
        if (_press is not { } press || press.PointerId != args.Pointer.PointerId) return;
        _position = args.GetCurrentPoint(_screen).Position;
        if (!press.Dragging && Math.Max(Math.Abs(_position.X - press.Start.X), Math.Abs(_position.Y - press.Start.Y)) >= 6)
        {
            press.Dragging = true;
            press.Source.Element.Opacity = 0.55;
            ShowPreview(press.Source);
            _autoScroll.Start();
        }
        if (press.Dragging)
        {
            PositionPreview();
            Highlight(TargetAt(press.Source));
        }
    }

    private void ShowPreview(Source source)
    {
        var (name, portrait) = source.Adventurer is { } waiting
            ? (waiting.Name, waiting.Portrait)
            : _members.AdventurerFor((Button)source.Element);
        const double width = 88;
        var face = new CardFace(name, RegistrationScreen.PortraitPicture(portrait, Stretch.UniformToFill), portrait: true);
        AutomationProperties.SetAccessibilityView(face, AccessibilityView.Raw);
        _preview = face.Frame(width: width);
        _preview.Opacity = 0.92;
        AutomationProperties.SetAccessibilityView(_preview, AccessibilityView.Raw);
        _overlay.Children.Add(_preview);
    }

    private void PositionPreview()
    {
        if (_preview is null) return;
        const double gap = 12;
        Canvas.SetLeft(_preview, PreviewPosition(_position.X, _preview.Width, _overlay.ActualWidth, gap));
        Canvas.SetTop(_preview, PreviewPosition(_position.Y, _preview.Height, _overlay.ActualHeight, gap));
    }

    private static double PreviewPosition(double point, double size, double limit, double gap)
    {
        double offsetPosition = point + gap + size > limit ? point - gap - size : point + gap;
        return Math.Clamp(offsetPosition, 0, Math.Max(0, limit - size));
    }

    private async Task DropAsync(PointerRoutedEventArgs args)
    {
        if (_press is not { } press || press.PointerId != args.Pointer.PointerId) return;
        Track(args);
        var target = _target;
        if(press.Dragging){_suppressClick=true;_screen.DispatcherQueue.TryEnqueue(()=>_suppressClick=false);}
        FinishPress();
        if (!press.Dragging)
        {
            // Capturing the pointer for a possible drag can prevent ListView.ItemClick.
            if (press.Source.Element is ListViewItem item && Bounds(item).Contains(_position)) _openWaiting?.Invoke(item);
            return;
        }
        args.Handled = true;
        if (target is null) return;
        if (target == _party && press.Source.Adventurer is { } adventurer)
            await _enlist!(adventurer);
        else if (press.Source.Element is Button source)
        {
            int slot = _members.SlotOf(source);
            if (target == _roster)
                await _dismiss!(slot);
            else if (target is Button member)
                await _move!(slot, _members.SlotOf(member));
        }
    }

    private FrameworkElement? TargetAt(Source source)
    {
        if (source.Adventurer is not null) return _enlist is not null && _party.Visibility==Visibility.Visible&&Bounds(_party).Contains(_position) ? _party : null;
        if (_dismiss is not null && _roster.Visibility==Visibility.Visible && Bounds(_scroll).Contains(_position) && Bounds(_roster).Contains(_position)) return _roster;
        return _move is null ? null : _members.MemberButtons.FirstOrDefault(member =>
            member != source.Element && Bounds(member).Contains(_position));
    }

    private void ScrollAtEdge()
    {
        if (_press is not { Dragging: true } press) return;
        var scroll = _roster.FindDescendant<ListView>()?.FindDescendant<ScrollViewer>() ?? _scroll;
        if(!Bounds(scroll).Contains(_position))scroll=_scroll;
        var bounds = Bounds(scroll);
        if (!bounds.Contains(_position)) return;
        const double edge = 40;
        double delta = _position.Y < bounds.Y + edge ? -18 : _position.Y > bounds.Bottom - edge ? 18 : 0;
        if (delta != 0)
        {
            scroll.ChangeView(null, Math.Clamp(scroll.VerticalOffset + delta, 0, scroll.ScrollableHeight), null, true);
            Highlight(TargetAt(press.Source));
        }
    }

    private Rect Bounds(FrameworkElement element) => element.TransformToVisual(_screen)
        .TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    private void Highlight(FrameworkElement? target)
    {
        if (_target == target) return;
        if (_target is not null) _target.Opacity = 1;
        _target = target;
        if (_target is not null) _target.Opacity = 0.83;
    }

    private void FinishPress()
    {
        _autoScroll.Stop();
        if (_preview is { } preview) _overlay.Children.Remove(preview);
        _preview = null;
        Highlight(null);
        if (_press is { } press) press.Source.Element.Opacity = 1;
        _press = null;
    }

    private sealed record Source(FrameworkElement Element, AdventurerView? Adventurer);

    private sealed record Press(Source Source, uint PointerId, Point Start)
    {
        public bool Dragging { get; set; }
    }
}
