using CommunityToolkit.WinUI;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace IWA;

// Only controls with an explicit game action participate. The same callback
// is used for both a native Click and an A press; no synthetic input or UIA.
internal static class PadNavigation
{
    private sealed record Target(Action Accept, string? Key);
    private static readonly ConditionalWeakTable<Control, Target> Targets = new();

    internal static void Bind(Button button, Action action, string? key = null)
    {
        Register(button, action, key);
        button.Click += (_, _) => action();
    }

    internal static void Register(Control control, Action action, string? key = null)
    {
        Targets.Remove(control);
        Targets.Add(control, new(action, key));
    }

    internal static bool Within(DependencyObject? node, DependencyObject? root) =>
        root is not null && node?.FindAscendantOrSelf<DependencyObject, DependencyObject>(
            root, static (element, owner) => ReferenceEquals(element, owner)) is not null;

    internal static bool Available(Control control)
    {
        if (!control.IsLoaded || !control.IsTabStop || control.ActualWidth <= 0 || control.ActualHeight <= 0) return false;
        for (DependencyObject? node = control; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is UIElement { Visibility: not Visibility.Visible } or UIElement { IsHitTestVisible: false }) return false;
            if (node is Control { IsEnabled: false }) return false;
        }
        return true;
    }

    internal static bool Editing(XamlRoot root)
    {
        for (var node = FocusManager.GetFocusedElement(root) as DependencyObject; node is not null;
             node = VisualTreeHelper.GetParent(node))
            if (node is TextBox or RichEditBox or PasswordBox or ComboBoxItem ||
                node is ComboBox { IsDropDownOpen: true }) return true;
        return false;
    }

    private static IEnumerable<Control> Walk(DependencyObject root)
    {
        if (root is UIElement { Visibility: not Visibility.Visible } or UIElement { IsHitTestVisible: false } ||
            root is Control { IsEnabled: false }) yield break;
        if (root is Control control && Targets.TryGetValue(control, out _) && Available(control))
        {
            yield return control;
            yield break;
        }
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Walk(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    internal static Control[] Candidates(params FrameworkElement?[] roots) =>
        roots.OfType<FrameworkElement>().SelectMany(Walk).Distinct().ToArray();

    private static string Key(Control control)
    {
        if (Targets.TryGetValue(control, out var target) && target.Key is { } key) return key;
        var id = AutomationProperties.GetAutomationId(control);
        if (!string.IsNullOrEmpty(id)) return id;
        var name = AutomationProperties.GetName(control);
        return !string.IsNullOrEmpty(name) ? name : (control as ContentControl)?.Content as string ?? "";
    }

    internal static Control? Focused(XamlRoot root, Control[] candidates)
    {
        var focus = FocusManager.GetFocusedElement(root) as DependencyObject;
        return candidates.FirstOrDefault(c => Within(focus, c));
    }

    internal static string? FocusedKey(XamlRoot? root, params FrameworkElement?[] scopes) =>
        root is null || Focused(root, Candidates(scopes)) is not { } control ? null : Key(control);

    internal static bool Focus(Control control)
    {
        if (!Available(control)) return false;
        if (control is ListView list && list.Items.Count != 0)
        {
            if (list.SelectedIndex < 0) list.SelectedIndex = 0;
            list.ScrollIntoView(list.SelectedItem);
            if (list.ContainerFromIndex(list.SelectedIndex) is Control row && row.Focus(FocusState.Keyboard)) return true;
        }
        control.StartBringIntoView();
        return control.Focus(FocusState.Keyboard);
    }

    internal static bool Restore(Control[] candidates, string? key, Control? preferred = null)
    {
        var target = !string.IsNullOrEmpty(key) ? candidates.FirstOrDefault(c => Key(c) == key) : null;
        target ??= preferred is not null && candidates.Contains(preferred) ? preferred : candidates.FirstOrDefault();
        return target is not null && Focus(target);
    }

    internal static bool Activate(Control control)
    {
        if (!Available(control) || !Targets.TryGetValue(control, out var target)) return false;
        target.Accept();
        return true;
    }

    internal static bool MoveList(ListView list, int offset)
    {
        if (!Available(list) || list.Items.Count == 0) return false;
        list.SelectedIndex = Math.Clamp(list.SelectedIndex < 0 ? 0 : list.SelectedIndex + offset, 0, list.Items.Count - 1);
        Focus(list);
        return true;
    }

    internal static bool Route(PadAction action, XamlRoot root, FrameworkElement coordinates,
        Control[] candidates, string? restoreKey = null, Control? preferred = null)
    {
        if (candidates.Length == 0) return false;
        if (Editing(root)) return true;
        var focused = Focused(root, candidates);
        if (focused is null)
        {
            if (action is PadAction.Accept or PadAction.Up or PadAction.Down or PadAction.Left or PadAction.Right)
                Restore(candidates, restoreKey, preferred);
            return true;
        }
        if (action == PadAction.Accept) return Activate(focused);
        if (action is not (PadAction.Up or PadAction.Down or PadAction.Left or PadAction.Right)) return false;
        if (focused is ListView list && action is PadAction.Up or PadAction.Down)
            return MoveList(list, action == PadAction.Up ? -1 : 1);

        var current = Bounds(focused, coordinates);
        if (current is null) return true;
        var next = candidates.Where(c => c != focused)
            .Select((c, i) => (Control: c, Bounds: Bounds(c, coordinates), Order: i))
            .Where(c => c.Bounds is not null)
            .Select(c => (c.Control, Score: PadSpatial.Score(current.Value, c.Bounds!.Value, action), c.Order))
            .Where(c => c.Score.HasValue)
            .OrderBy(c => c.Score!.Value.Band).ThenBy(c => c.Score!.Value.Distance).ThenBy(c => c.Order)
            .FirstOrDefault().Control;
        if (next is not null) Focus(next);
        return true;
    }

    internal static PadRect? Bounds(Control control, FrameworkElement relative)
    {
        if (control.XamlRoot != relative.XamlRoot) return null;
        try
        {
            var r = control.TransformToVisual(relative).TransformBounds(new Rect(0, 0, control.ActualWidth, control.ActualHeight));
            return r.Width > 0 && r.Height > 0 ? new(r.X, r.Y, r.Width, r.Height) : null;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        { return null; }
    }

    internal static ScrollViewer? FindReadingScroll(DependencyObject element)
    {
        if (element is UIElement { Visibility: not Visibility.Visible }) return null;
        if (element is ScrollViewer { ScrollableHeight: > 0, VerticalScrollMode: not ScrollMode.Disabled } scroll) return scroll;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            if (FindReadingScroll(VisualTreeHelper.GetChild(element, i)) is { } found) return found;
        return null;
    }
    internal static void Scroll(ScrollViewer viewer, int direction) =>
        viewer.ChangeView(null, Math.Clamp(viewer.VerticalOffset + direction * viewer.ViewportHeight * .8, 0, viewer.ScrollableHeight), null);
}
