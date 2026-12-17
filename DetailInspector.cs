using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.Text.Json.Nodes;
using Windows.System;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed record InspectorCard(string Name, string Kind, string Description, Func<FrameworkElement>? Art = null,
    string? Scenario = null, string? Author = null, string? Availability = null, Action? Operations = null);

internal sealed record InspectorPerson(string Name, int? Level, string Description, string Traits,
    string? Portrait, string[] History, string[] Conditions, InspectorCard[] Cards, int? Ep = null,
    string? Notes = null, Func<Task<InspectorCard[]>>? LoadCards = null, bool LoadingCards = false, bool CardsFailed = false);

internal sealed class DetailInspector : Grid
{
    private const double DrawerWidth = 415;
    private const double WideBreakpoint = 760;
    private readonly FrameworkElement _game;
    private readonly Grid _overlay = new() { Visibility = Visibility.Collapsed };
    private readonly Border _sheet;
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Grid _pane = new() { RowSpacing = 12 };
    private readonly Grid _toolbar = new() { ColumnSpacing = 8 };
    private readonly Border _closeFooter = new() { Visibility = Visibility.Collapsed };
    private readonly StackPanel _links = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly Button _close;
    private readonly Button _back;
    private readonly Button _previous;
    private readonly Button _next;
    private InspectorPerson[]? _people;
    private InspectorCard[]? _cards;
    private int _person, _card, _tab;
    private FrameworkElement? _source;
    private uint _version;
    private double _personScroll;
    private Button[] _tabs = [];

    internal DetailInspector(FrameworkElement game)
    {
        _game = game;
        Children.Add(game);
        var scrim = new Border { Background = new SolidColorBrush(Windows.UI.Color.FromArgb(155, 22, 16, 23)) };
        scrim.Tapped += (_, e) =>
        {
            e.Handled = true;
            Close();
        };
        _overlay.TabFocusNavigation = KeyboardNavigationMode.Cycle;
        _sheet = new Border { BorderBrush = Edge, Background = PopupPaper, Child = _pane };
        _overlay.Children.Add(scrim);
        _overlay.Children.Add(_sheet);
        Children.Add(_overlay);
        _close = Button("閉じる", ButtonRole.Standard, Close);
        _back = Button("‹ 冒険者に戻る", ButtonRole.Subtle, Back);
        _previous = Button("‹", ButtonRole.Standard, () => Move(-1));
        _next = Button("›", ButtonRole.Standard, () => Move(1));
        AutomationProperties.SetName(_previous, "前へ");
        AutomationProperties.SetName(_next, "次へ");
        AutomationProperties.SetAutomationId(_overlay, "DetailInspector");
        AutomationProperties.SetAutomationId(_close, "InspectorClose");
        AutomationProperties.SetAutomationId(_back, "InspectorBack");
        AutomationProperties.SetAutomationId(_previous, "InspectorPrevious");
        AutomationProperties.SetAutomationId(_next, "InspectorNext");
        _overlay.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape) return;
            e.Handled = true;
            if (_cards is not null && _people is not null) Back(); else Close();
        };
        _overlay.AddHandler(RightTappedEvent, new RightTappedEventHandler((_, e) =>
        {
            e.Handled = true;
            Close();
        }), true);
        _pane.Padding = new Thickness(17, 12, 17, 15);
        _pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _pane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _toolbar.Children.Add(_links);
        _toolbar.Children.Add(_close);
        SetColumn(_close, 1);
        _pane.Children.Add(_toolbar);
        _pane.Children.Add(_scroll);
        SetRow(_scroll, 1);
        _pane.Children.Add(_closeFooter);
        SetRow(_closeFooter, 2);
        SizeChanged += (_, _) => Fit();
    }

    private void Fit()
    {
        bool wide = ActualWidth >= WideBreakpoint;
        _sheet.Width = wide ? DrawerWidth : double.NaN;
        _sheet.MaxWidth = wide ? DrawerWidth : 600;
        _sheet.HorizontalAlignment = wide ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        _sheet.VerticalAlignment = VerticalAlignment.Stretch;
        _sheet.Margin = wide ? new Thickness(0) : new Thickness(10);
        _sheet.CornerRadius = wide ? new CornerRadius(0) : new CornerRadius(6);
        _sheet.BorderThickness = wide ? new Thickness(1, 0, 0, 0) : new Thickness(1);
        _pane.RowDefinitions[2].Height = wide ? new GridLength(0) : GridLength.Auto;

        // Reuse the same CLOSE control, so changing layout cannot reset the details or its tab.
        if (_toolbar.Children.Contains(_close) == wide) return;
        bool restoreCloseFocus = _close.FocusState != FocusState.Unfocused;
        if (wide)
        {
            _closeFooter.Child = null;
            _closeFooter.Visibility = Visibility.Collapsed;
            _toolbar.Children.Add(_close);
            _close.MinHeight = 36;
        }
        else
        {
            _toolbar.Children.Remove(_close);
            _closeFooter.Child = _close;
            _closeFooter.Visibility = Visibility.Visible;
            _close.MinHeight = 48;
        }
        _close.HorizontalAlignment = HorizontalAlignment.Stretch;
        if (restoreCloseFocus) _close.Focus(FocusState.Programmatic);
    }

    private static DetailInspector? Find(DependencyObject? source)
    {
        for (var p = source; p is not null; p = VisualTreeHelper.GetParent(p))
            if (p is DetailInspector host) return host;
        return null;
    }

    internal static bool IsOpen(DependencyObject? source) => Find(source)?._overlay.Visibility == Visibility.Visible;

    internal static void Bind(FrameworkElement target, Func<bool> open)
    {
        target.AddHandler(RightTappedEvent, new RightTappedEventHandler((_, e) =>
        {
            if (e.Handled || !open()) return;
            e.Handled = true;
        }), true);
        target.ContextRequested += (_, e) =>
        {
            if (e.Handled || e.TryGetPosition(target, out var _) || !open()) return;
            e.Handled = true;
        };
    }

    internal static bool ShowPeople(FrameworkElement anchor, IReadOnlyList<InspectorPerson> people, int selected)
    {
        if (Find(anchor) is not { } host || selected < 0 || selected >= people.Count) return false;
        host._people = people.ToArray();
        host._person = selected;
        host._cards = null;
        host._tab = 0;
        host.Show(anchor);
        return true;
    }

    internal static bool ShowCards(FrameworkElement anchor, IReadOnlyList<InspectorCard> cards, int selected)
    {
        if (Find(anchor) is not { } host || selected < 0 || selected >= cards.Count) return false;
        host._people = null;
        host._cards = cards.ToArray();
        host._card = selected;
        host.Show(anchor);
        return true;
    }

    private void Show(FrameworkElement anchor)
    {
        _source = FocusManager.GetFocusedElement(anchor.XamlRoot) as FrameworkElement ?? anchor;
        Fit();
        _overlay.Visibility = Visibility.Visible;
        _game.IsHitTestVisible = false;
        Render();
        _close.Focus(FocusState.Programmatic);
    }

    internal void Close() => Close(restoreFocus: true);

    internal void Close(bool restoreFocus)
    {
        if (_overlay.Visibility != Visibility.Visible) return;
        _overlay.Visibility = Visibility.Collapsed;
        _game.IsHitTestVisible = true;
        _scroll.Content = null;
        _people = null;
        _cards = null;
        _tabs = [];
        if (restoreFocus && _source is Control { IsLoaded: true } target) target.Focus(FocusState.Programmatic);
        _source = null;
        _version++;
    }

    private void Back()
    {
        _cards = null;
        Render(_personScroll);
        _tabs.ElementAtOrDefault(_tab)?.Focus(FocusState.Programmatic);
    }

    private void Move(int delta)
    {
        if (_cards is { } cards) _card = Math.Clamp(_card + delta, 0, cards.Length - 1);
        else if (_people is { } people) _person = Math.Clamp(_person + delta, 0, people.Length - 1);
        Render();
        var focus = delta < 0 ? _previous : _next;
        var alternative = delta < 0 ? _next : _previous;
        if (_links.Children.Contains(focus) && focus.IsEnabled) focus.Focus(FocusState.Programmatic);
        else if (_links.Children.Contains(alternative) && alternative.IsEnabled) alternative.Focus(FocusState.Programmatic);
        else _close.Focus(FocusState.Programmatic);
        if (_cards is null && _tab == 2) FetchCards();
    }

    private async void FetchCards()
    {
        if (_people is not { } people || people[_person].LoadCards is not { } load) return;
        int index = _person;
        var person = people[index];
        if (person.LoadingCards) return;
        people[index] = person with { LoadingCards = true, CardsFailed = false };
        Render();
        _tabs[2].Focus(FocusState.Programmatic);
        var result = person with { LoadCards = null };
        try { result = result with { Cards = await load() }; }
        catch (OperationCanceledException) { result = person; }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceWarning("Inspector card list: {0}", error.Message);
            result = person with { CardsFailed = true };
        }
        people[index] = result;
        if (ReferenceEquals(_people, people) && _person == index && _cards is null && _tab == 2)
        {
            Render();
            _tabs[2].Focus(FocusState.Programmatic);
        }
    }

    private void Render(double offset = 0)
    {
        _links.Children.Clear();
        if (_cards is not null && _people is not null) _links.Children.Add(_back);
        else if ((_cards?.Length ?? _people?.Length ?? 0) > 1)
        {
            int selected = _cards is not null ? _card : _person;
            int count = _cards?.Length ?? _people!.Length;
            _previous.IsEnabled = selected > 0;
            _next.IsEnabled = selected + 1 < count;
            _links.Children.Add(_previous);
            _links.Children.Add(_next);
        }
        _scroll.Content = _cards is not null ? RenderCard(_cards[_card]) : RenderPerson(_people![_person]);
        uint version = ++_version;
        _scroll.ChangeView(null, 0, null, true);
        if (offset > 0) DispatcherQueue.TryEnqueue(() => { if (version == _version) _scroll.ChangeView(null, offset, null, true); });
    }

    private StackPanel RenderPerson(InspectorPerson person)
    {
        var body = new StackPanel { Spacing = 11 };
        var subtitle = string.Join("　", new[] { person.Level is int lv ? $"Lv. {lv}" : "",
            person.Traits, person.Ep is int ep ? $"EP {ep}" : "" }.Where(value => value.Length > 0));
        body.Children.Add(Header(person.Name, subtitle,
            RegistrationScreen.PortraitPicture(person.Portrait, Stretch.UniformToFill)));
        if (person.Conditions.Length > 0) body.Children.Add(Line(string.Join(" ・ ", person.Conditions), 15, AccentText));
        var groups = new[] { "解説", "経歴", "所有カード" };
        var tabGrid = new Grid { ColumnSpacing = 5 };
        _tabs = new Button[groups.Length];
        for (int i = 0; i < groups.Length; i++)
        {
            int index = i;
            tabGrid.ColumnDefinitions.Add(new ColumnDefinition());
            var button = Button(groups[i], i == _tab ? ButtonRole.Primary : ButtonRole.Subtle, () =>
            {
                _tab = index;
                Render();
                _tabs[index].Focus(FocusState.Programmatic);
                if (index == 2) FetchCards();
            });
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetAutomationId(button, "InspectorPersonTab" + i);
            SetColumn(button, i);
            tabGrid.Children.Add(button);
            _tabs[i] = button;
        }
        body.Children.Add(tabGrid);
        if (_tab == 0)
        {
            if (person.Description.Length > 0) body.Children.Add(Line(person.Description, 16, Ink));
            if (!string.IsNullOrEmpty(person.Notes)) body.Children.Add(Line(person.Notes, 15, Muted));
        }
        else if (_tab == 1)
        {
            if (person.History.Length == 0) body.Children.Add(Line("表示できる経歴はありません。", 15, Muted));
            foreach (var title in person.History) body.Children.Add(Line(title, 16, Ink));
        }
        else
        {
            if (person.LoadingCards) body.Children.Add(Line("所有カードを読み込んでいます…", 15, Muted));
            else if (person.CardsFailed)
            {
                body.Children.Add(Line("所有カードを読み込めませんでした。", 15, Muted));
                body.Children.Add(Button("再試行", ButtonRole.Standard, FetchCards));
            }
            else if (person.Cards.Length == 0) body.Children.Add(Line("表示できる所有カードはありません。", 15, Muted));
            for (int i = 0; i < person.Cards.Length; )
            {
                var kind = person.Cards[i].Kind;
                body.Children.Add(Line(kind, 15, AccentText));
                do
                {
                    int selected = i++;
                    var card = person.Cards[selected];
                    var row = Button(card.Name + "  ›", ButtonRole.Standard, () =>
                    {
                        _personScroll = _scroll.VerticalOffset;
                        _cards = person.Cards;
                        _card = selected;
                        Render();
                        _back.Focus(FocusState.Programmatic);
                    });
                    row.HorizontalAlignment = HorizontalAlignment.Stretch;
                    row.HorizontalContentAlignment = HorizontalAlignment.Left;
                    row.Content = Line(card.Name + "  ›", 16, Ink);
                    body.Children.Add(row);
                } while (i < person.Cards.Length && person.Cards[i].Kind == kind);
            }
        }
        return body;
    }

    private StackPanel RenderCard(InspectorCard card)
    {
        var body = new StackPanel { Spacing = 12 };
        string summary = string.Join("　", new[] { card.Kind, card.Availability ?? "" }.Where(value => value.Length > 0));
        body.Children.Add(Header(card.Name, summary, card.Art?.Invoke() ?? Icon(Symbol.Library), true));
        if (_people is not null && _cards is { Length: > 1 } cards)
        {
            var previous = Button("‹ 前のカード", ButtonRole.Subtle, () => Move(-1));
            var next = Button("次のカード ›", ButtonRole.Subtle, () => Move(1));
            previous.IsEnabled = _card > 0;
            next.IsEnabled = _card + 1 < cards.Length;
            body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { previous, next } });
        }
        body.Children.Add(Line(string.IsNullOrWhiteSpace(card.Description) ? "解説はありません。" : card.Description, 16, Ink));
        var source = string.Join("　／　", new[] { card.Scenario, card.Author }.Where(value => !string.IsNullOrWhiteSpace(value)));
        if (source.Length > 0) body.Children.Add(Line(source, 14, Muted));
        if (card.Operations is { } operations) body.Children.Add(Button("カードの操作", ButtonRole.Standard, () => { Close(); operations(); }));
        return body;
    }

    private static Grid Header(string name, string subtitle, FrameworkElement art, bool card = false)
    {
        var row = new Grid { ColumnSpacing = 13 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(card ? new CardFace(name, art).Frame(null, 76) : new Border
        {
            Width = 70, Height = 70, Child = art, Padding = new Thickness(3),
            Background = FooterPaper, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4)
        });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
        var heading = Line(name, 25, Ink);
        AutomationProperties.SetAutomationId(heading, "InspectorTitle");
        text.Children.Add(heading);
        if (subtitle.Length > 0) text.Children.Add(Line(subtitle, 15, Muted));
        row.Children.Add(text);
        SetColumn(text, 1);
        return row;
    }

    private static TextBlock Line(string value, double size, SolidColorBrush brush)
    {
        var text = Text(value, size, brush);
        text.TextWrapping = TextWrapping.Wrap;
        return text;
    }
}
