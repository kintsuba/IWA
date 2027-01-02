using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.Text.Json.Nodes;
using Windows.System;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed record InspectorCard(string Name, string Kind, string Description,
    string? Scenario = null, string? Author = null, string? Availability = null, Action? Operations = null, InventoryCard? Inventory = null, JsonObject? Numeric = null, CardUses? Uses = null);

internal sealed record InspectorPerson(string Name, int? Level, string Description, string Traits,
    string? Portrait, string[] History, string[] Conditions, InspectorCard[] Cards, int? Ep = null,
    string? Notes = null, Func<Task<InspectorCard[]>>? LoadCards = null, bool LoadingCards = false, bool CardsFailed = false, JsonObject? Numeric = null,
    Func<Task<JsonObject?>>? LoadNumeric = null, bool LoadingNumeric = false, bool NumericOnly = false,
    Func<FrameworkElement>? EnemyArt = null, HealthPresentation? EnemyHealth = null, bool EnemyDetails = false,
    string? Aptitude = null, string[]? TraitNames = null, Func<Task>? EditDescription = null, bool DescriptionKnown = false,
    Func<Task>? EditCoupons = null, string[]? DebugHistory = null, Func<Task<string[]?>>? LoadDebugHistory = null,
    int? LevelLimit = null, Func<Task>? AdjustLevel = null);

internal sealed partial class DetailInspector : Grid
{
    private const double DrawerWidth = 415;
    private const double WideBreakpoint = 760;
    private readonly FrameworkElement _game;
    private readonly Grid _overlay = new() { Visibility = Visibility.Collapsed };
    private readonly Border _sheet, _personScrim;
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Grid _pane = new() { RowSpacing = 12 };
    private readonly Grid _toolbar = new() { ColumnSpacing = 8 };
    private readonly Border _closeFooter = new() { Visibility = Visibility.Collapsed };
    private readonly StackPanel _links = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly StackPanel _toolbarActions = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Button _close;
    private readonly Button _edit;
    private bool _editingPerson;
    private readonly Button _previous;
    private readonly Button _next;
    private InspectorPerson[]? _people;
    private int _person, _tab;
    private FrameworkElement? _source;
    private Action<bool>? _inspectionHighlight;
    private Button[] _tabs = [];

    internal DetailInspector(FrameworkElement game)
    {
        _game = game;
        Children.Add(game);
        _personScrim = new Border { Background = new SolidColorBrush(Windows.UI.Color.FromArgb(155, 22, 21, 20)) };
        _personScrim.Tapped += (_, e) =>
        {
            e.Handled = true;
            Close();
        };
        _overlay.TabFocusNavigation = KeyboardNavigationMode.Cycle;
        _sheet = new Border { BorderBrush = Edge, Background = InspectorPaper, Child = _pane, RenderTransform = _personOffset };
        _overlay.Children.Add(_personScrim);
        _overlay.Children.Add(_sheet);
        Children.Add(_overlay);
        _close = DismissIconButton(Close, ButtonRole.Standard);
        _edit = Button("編集", ButtonRole.Standard, accessibleName: "解説を編集");
        _edit.Visibility = Visibility.Collapsed;
        AutomationProperties.SetAutomationId(_edit, "InspectorEdit");
        PadNavigation.Bind(_edit, async () => await EditPersonAsync());
        _previous = StepIconButton(false, "前へ", () => Move(-1), ButtonRole.Standard);
        _next = StepIconButton(true, "次へ", () => Move(1), ButtonRole.Standard);
        AutomationProperties.SetName(_previous, "前へ");
        AutomationProperties.SetName(_next, "次へ");
        AutomationProperties.SetAutomationId(_overlay, "DetailInspector");
        AutomationProperties.SetAutomationId(_close, "InspectorClose");
        AutomationProperties.SetAutomationId(_previous, "InspectorPrevious");
        AutomationProperties.SetAutomationId(_next, "InspectorNext");
        _overlay.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape) return;
            e.Handled = true;
            Close();
        };
        _overlay.AddHandler(RightTappedEvent, new RightTappedEventHandler((_, e) =>
        {
            if (e.Handled) return;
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
        _toolbarActions.Children.Add(_edit);
        _toolbarActions.Children.Add(_close);
        _toolbar.Children.Add(_toolbarActions);
        SetColumn(_toolbarActions, 1);
        _pane.Children.Add(_toolbar);
        _pane.Children.Add(_scroll);
        SetRow(_scroll, 1);
        _pane.Children.Add(_closeFooter);
        SetRow(_closeFooter, 2);
        SizeChanged += (_, _) => PersonViewportChanged();
        Unloaded += (_, _) => FinishPersonClose(restoreFocus: false);
        InitializeEnemyOwnedCards();
        InitializeCardTooltip();
    }

    private void Fit()
    {
        bool wide = PersonUsesDrawer;
        _sheet.Width = wide ? PersonDrawerWidth : double.NaN;
        _sheet.MaxWidth = wide ? PersonDrawerWidth : 600;
        // Keep the attack target and the inspected card identifiable behind
        // the enemy drawer. The scrim still intercepts input and closes on click.
        _personScrim.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(
            PersonIsEnemy && wide ? (byte)48 : (byte)155, 22, 21, 20));
        _sheet.HorizontalAlignment = wide ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        _sheet.VerticalAlignment = VerticalAlignment.Stretch;
        _sheet.Margin = wide ? new Thickness(0) : new Thickness(10);
        _sheet.CornerRadius = wide ? new CornerRadius(0) : new CornerRadius(6);
        _sheet.BorderThickness = wide ? new Thickness(1, 0, 0, 0) : new Thickness(1);
        _pane.RowDefinitions[2].Height = wide ? new GridLength(0) : GridLength.Auto;

        // Reuse the same CLOSE control, so changing layout cannot reset the details or its tab.
        if (_toolbarActions.Children.Contains(_close) == wide) return;
        bool restoreCloseFocus = _close.FocusState != FocusState.Unfocused;
        if (wide)
        {
            _closeFooter.Child = null;
            _closeFooter.Visibility = Visibility.Collapsed;
            _toolbarActions.Children.Add(_close);
            SetDismissGlyph(_close);
            _close.Width = IconSize;
            _close.Padding = new Thickness(0);
            _close.MinHeight = 36;
        }
        else
        {
            _toolbarActions.Children.Remove(_close);
            _closeFooter.Child = _close;
            _closeFooter.Visibility = Visibility.Visible;
            _close.Content = "閉じる";
            _close.Width = double.NaN;
            CenterButtonContent(_close, ButtonLabelPadding(12));
            _close.MinHeight = 48;
        }
        _close.HorizontalAlignment = HorizontalAlignment.Stretch;
        if (restoreCloseFocus) _close.Focus(FocusState.Programmatic);
    }

    private static DetailInspector? Find(DependencyObject? source) => source?.FindAscendantOrSelf<DetailInspector>();

    internal static bool IsOpen(DependencyObject? source) => Find(source) is { } host &&
        (host._overlay.Visibility == Visibility.Visible || host.EnemyOwnedOpen || host._tooltipCards is not null);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, Func<bool>> _inspectionActions = new();

    internal static void Bind(FrameworkElement target, Func<bool> open)
    {
        _inspectionActions.Remove(target);
        _inspectionActions.Add(target, open);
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

    internal static bool TryInspect(DependencyObject? focused)
    {
        var target = focused?.FindAscendantOrSelf<FrameworkElement>(static element => _inspectionActions.TryGetValue(element, out _));
        return target is not null && _inspectionActions.TryGetValue(target, out var open) && open();
    }

    internal object? PadScope => _tooltipCards is not null ? _tooltipOverlay :
        EnemyOwnedOpen ? this : _overlay.Visibility == Visibility.Visible ? _overlay : null;

    internal bool HandlePad(PadAction action)
    {
        if (_tooltipCards is not null)
        {
            if (action is PadAction.Back or PadAction.Inspect) DismissCardTooltip();
            else if (action is PadAction.ScrollUp or PadAction.ScrollDown)
                PadNavigation.Scroll(_tooltipScroll, action == PadAction.ScrollUp ? -1 : 1);
            return true;
        }
        if (EnemyOwnedOpen)
        {
            if (action == PadAction.Back) DismissEnemyOwnedCards();
            return true;
        }
        if (_overlay.Visibility != Visibility.Visible) return false;
        if (_closingPerson || _editingPerson || XamlRoot is not { } root) return true;
        if (action == PadAction.Back) Close();
        else if (action is PadAction.ScrollUp or PadAction.ScrollDown)
            PadNavigation.Scroll(_scroll, action == PadAction.ScrollUp ? -1 : 1);
        else if (action == PadAction.Inspect)
            TryInspect(FocusManager.GetFocusedElement(root) as DependencyObject);
        else PadNavigation.Route(action, root, _pane, PadNavigation.Candidates(_pane), preferred: _close);
        return true;
    }
    internal static bool ShowPeople(FrameworkElement anchor, IReadOnlyList<InspectorPerson> people, int selected, bool numericTab = false, Action<bool>? inspectionHighlight = null)
    {
        if (Find(anchor) is not { } host || selected < 0 || selected >= people.Count) return false;
        host._people = people.ToArray();
        host._person = selected;
        host._tab = numericTab && NumericDisplay.ShowNumbers ? 3 : 0;
        host.Show(anchor, inspectionHighlight);
        return true;
    }

    internal static bool RefreshPeople(FrameworkElement anchor, IReadOnlyList<InspectorPerson> people, int selected)
    {
        if (Find(anchor) is not { } host || host._overlay.Visibility != Visibility.Visible ||
            selected < 0 || selected >= people.Count || host._person != selected) return false;
        host._people = people.ToArray();
        host.Render();
        if (host._tab == 1) host.FetchDebugHistory();
        if (host._tab == 2) host.FetchCards();
        if (host._tab == 3) host.FetchNumeric();
        return true;
    }

    private async Task EditPersonAsync()
    {
        if (_editingPerson || _closingPerson || _people is not { } people ||
            people[_person].EditDescription is not { } edit) return;
        _editingPerson = true;
        SetEditControls();
        try { await edit(); }
        catch (Exception error)
        {
            NotificationHost.Report(this, L.Format("Error.Description", ErrorMessages.Describe(error)), InfoBarSeverity.Error, error: error);
        }
        finally
        {
            _editingPerson = false;
            if (_people is not null && _overlay.Visibility == Visibility.Visible)
            {
                SetEditControls();
                if (_edit.Visibility == Visibility.Visible) _edit.Focus(FocusState.Programmatic);
            }
            else _close.IsEnabled = true;
        }
    }

    private void SetEditControls()
    {
        if (_people is not { } people) return;
        bool editable = people[_person].EditDescription is not null;
        _edit.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
        _edit.IsEnabled = editable && !_editingPerson;
        _previous.IsEnabled = !_editingPerson && _person > 0;
        _next.IsEnabled = !_editingPerson && _person + 1 < people.Length;
        _close.IsEnabled = !_editingPerson;
    }

    private void Show(FrameworkElement anchor, Action<bool>? inspectionHighlight = null)
    {
        StopPersonMotion();
        _closingPerson = false;
        _sheet.IsHitTestVisible = true;
        DismissEnemyOwnedCards(restoreFocus: false);
        DismissCardTooltip(restoreFocus: false);
        _inspectionHighlight?.Invoke(false);
        _inspectionHighlight = inspectionHighlight;
        _inspectionHighlight?.Invoke(true);
        _source = FocusManager.GetFocusedElement(anchor.XamlRoot) as FrameworkElement ?? anchor;
        Fit();
        _overlay.Visibility = Visibility.Visible;
        _game.IsHitTestVisible = false;
        Render();
        _close.Focus(FocusState.Programmatic);
        AnimatePerson(opening: true);
    }

    internal void Close() => Close(restoreFocus: true);

    internal void Close(bool restoreFocus)
    {
        DismissEnemyOwnedCards(restoreFocus);
        DismissCardTooltip(restoreFocus && _overlay.Visibility != Visibility.Visible);
        if (_overlay.Visibility != Visibility.Visible) return;
        if (!restoreFocus)
        {
            FinishPersonClose(restoreFocus: false);
            return;
        }
        if (_closingPerson || _editingPerson) return;
        _closingPerson = true;
        _sheet.IsHitTestVisible = false;
        AnimatePerson(opening: false);
    }

    private void FinishPersonClose(bool restoreFocus)
    {
        if (_overlay.Visibility != Visibility.Visible) return;
        _overlay.Visibility = Visibility.Collapsed;
        _inspectionHighlight?.Invoke(false);
        _inspectionHighlight = null;
        StopPersonMotion();
        _closingPerson = false;
        _sheet.IsHitTestVisible = true;
        _game.IsHitTestVisible = true;
        _scroll.Content = null;
        _people = null;
        _edit.Visibility = Visibility.Collapsed;
        _tabs = [];
        if (restoreFocus && _source is Control { IsLoaded: true } target) target.Focus(FocusState.Programmatic);
        _source = null;
    }

    private void Move(int delta)
    {
        if (_closingPerson || _editingPerson) return;
        if (_people is { } people) _person = Math.Clamp(_person + delta, 0, people.Length - 1);
        Render();
        var focus = delta < 0 ? _previous : _next;
        var alternative = delta < 0 ? _next : _previous;
        if (_links.Children.Contains(focus) && focus.IsEnabled) focus.Focus(FocusState.Programmatic);
        else if (_links.Children.Contains(alternative) && alternative.IsEnabled) alternative.Focus(FocusState.Programmatic);
        else _close.Focus(FocusState.Programmatic);
        if (_tab == 1) FetchDebugHistory();
        if (_tab == 2) FetchCards();
        if (_tab == 3) FetchNumeric();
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
        if (!_closingPerson && ReferenceEquals(_people, people) && _person == index && _tab == 2)
        {
            Render();
            _tabs[2].Focus(FocusState.Programmatic);
        }
    }

    private async void FetchNumeric()
    {
        if (_people is not { } people || people[_person].LoadNumeric is not { } load) return;
        int index = _person;
        var person = people[index];
        if (person.LoadingNumeric) return;
        people[index] = person with { LoadingNumeric = true };
        Render();
        JsonObject? numeric = null;
        try { numeric = await load(); }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceWarning("Inspector numeric details: {0}", error.Message);
        }
        // Do not replace concurrently loaded card information.
        people[index] = people[index] with { Numeric = numeric, LoadingNumeric = false, LoadNumeric = null };
        if (!_closingPerson && ReferenceEquals(_people, people) && _person == index && _tab == 3) Render();
    }

    private async Task EditDetailAsync(Button button, Func<Task> edit, string failure)
    {
        if (_editingPerson || _closingPerson) return;
        _editingPerson = true;
        button.IsEnabled = false;
        SetEditControls();
        try { await edit(); }
        catch (Exception error)
        {
            NotificationHost.Report(this, failure + " " + ErrorMessages.Describe(error), InfoBarSeverity.Error, error: error);
        }
        finally
        {
            _editingPerson = false;
            if (_people is not null && _overlay.Visibility == Visibility.Visible)
            {
                Render();
                if (_scroll.Content is StackPanel body)
                    body.Children.OfType<Button>().FirstOrDefault(b => AutomationProperties.GetAutomationId(b) == AutomationProperties.GetAutomationId(button))?.Focus(FocusState.Programmatic);
            }
            else _close.IsEnabled = true;
        }
    }

    private async void FetchDebugHistory()
    {
        if (!NumericDisplay.Debug || _people is not { } people ||
            people[_person].DebugHistory is not null || people[_person].LoadDebugHistory is not { } load) return;
        int index = _person;
        long modeVersion = NumericDisplay.ModeVersion;
        // Consume the optional callback once while the asynchronous read runs.
        people[index] = people[index] with { LoadDebugHistory = null };
        string[]? history = null;
        try { history = await load(); }
        catch (Exception error) { System.Diagnostics.Trace.TraceWarning("Inspector debug titles: {0}", error.Message); }
        if (!NumericDisplay.Debug || modeVersion != NumericDisplay.ModeVersion || !ReferenceEquals(_people, people)) return;
        people[index] = people[index] with { DebugHistory = history };
        if (!_closingPerson && _person == index && _tab == 1) Render();
    }

    private void Render()
    {
        _links.Children.Clear();
        var people = _people!;
        SetEditControls();
        if (people.Length > 1)
        {
            _links.Children.Add(_previous);
            _links.Children.Add(_next);
        }
        _scroll.Content = RenderPerson(people[_person]);
        _scroll.ChangeView(null, 0, null, true);
    }

    private StackPanel RenderPerson(InspectorPerson person)
    {
        var body = new StackPanel { Spacing = 11 };
        var subtitle = string.Join("　", new[] { person.Level is int lv ? $"Lv. {lv}" : "",
            person.Traits, person.Ep is int ep ? $"EP {ep}" : "" }.Where(value => value.Length > 0));
        if (person.EnemyDetails)
        {
            _tabs = [];
            body.Children.Add(Header(person.Name, subtitle, person.EnemyArt?.Invoke() ?? Icon(Symbol.Flag)));
            if (person.EnemyHealth is { } health) body.Children.Add(CardFace.HealthStrip(health));
            foreach (string condition in person.Conditions) body.Children.Add(Text(condition, 15, Ink, role: FontRole.Status));
            if (person.Description.Length > 0) body.Children.Add(Line(person.Description, 16, Ink));
            if (NumericDisplay.ShowNumbers && person.Numeric is { } enemyNumeric)
                body.Children.Add(NumericInspector.Person(enemyNumeric, showLife: person.EnemyHealth is null));
            return body;
        }
        if (person.NumericOnly)
        {
            _tabs = [];
            body.Children.Add(Line(person.Name, 21, Ink));
            if (subtitle.Length > 0) body.Children.Add(Line(subtitle, 14, Muted));
            if (NumericDisplay.ShowNumbers && person.Numeric is { } only) body.Children.Add(NumericInspector.Person(only));
            return body;
        }
        body.Children.Add(Header(person.Name, subtitle,
            RegistrationScreen.PortraitPicture(person.Portrait, Stretch.UniformToFill)));
        if (person.Conditions.Length > 0) body.Children.Add(Line(string.Join(" ・ ", person.Conditions), 15, AccentText));
        var groups = NumericDisplay.ShowNumbers ? new[] { "解説", "称号", "所有カード", "能力値" } : new[] { "解説", "称号", "所有カード" };
        if (_tab >= groups.Length) _tab = 0;
        var tabGrid = new Grid { ColumnSpacing = 5 };
        _tabs = new Button[groups.Length];
        for (int i = 0; i < groups.Length; i++)
        {
            int index = i;
            // Leave room for longer captions such as 所有カード when text is enlarged.
            tabGrid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(groups[i].Length + 1, GridUnitType.Star)
            });
            var button = Button(groups[i], i == _tab ? ButtonRole.Primary : ButtonRole.Subtle, () =>
            {
                if (_editingPerson) return;
                _tab = index;
                Render();
                _tabs[index].Focus(FocusState.Programmatic);
                if (index == 1) FetchDebugHistory();
                if (index == 2) FetchCards();
                if (index == 3) FetchNumeric();
            });
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Padding = ButtonLabelPadding(3);
            var caption = new TextBlock { FontFamily = UiFonts.For(FontRole.Button), Text = groups[i], TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            if (!UseContrastTheme) caption.Foreground = i == _tab ? PrimaryInk : Ink;
            button.Content = caption;
            AutomationProperties.SetName(button, groups[i]);
            AutomationProperties.SetAutomationId(button, "InspectorPersonTab" + i);
            SetColumn(button, i);
            tabGrid.Children.Add(button);
            _tabs[i] = button;
        }
        body.Children.Add(tabGrid);
        if (_tab == 0)
        {
            if (person.AdjustLevel is { } adjust && person.LevelLimit > 1)
            {
                var button = Button("レベルを調節する", ButtonRole.Standard);
                AutomationProperties.SetAutomationId(button, "InspectorAdjustLevel");
                button.IsEnabled = !_editingPerson;
                PadNavigation.Bind(button, async () => await EditDetailAsync(button, adjust, "レベルを調節できませんでした。"));
                body.Children.Add(button);
            }
            bool generated = FormationDescription.IsGenerated(person.Description, person.Aptitude, person.TraitNames);
            string? traits = person.TraitNames is { Length: > 0 } names ? string.Join("、", names) : person.Notes;
            if (!string.IsNullOrWhiteSpace(traits))
                body.Children.Add(Stack(4, FieldLabel("特性"), Line(traits, 16, Ink)));

            // The registration-generated description contains only the aptitude and traits
            // already shown above. Do not remove any author- or player-written prose.
            if (generated)
                body.Children.Add(Stack(4, FieldLabel("解説"), Line("個別の解説はありません。", 15, Muted)));
            else if (!string.IsNullOrWhiteSpace(person.Description))
                body.Children.Add(Stack(4, FieldLabel("解説"), Line(person.Description, 16, Ink)));
            else if (person.DescriptionKnown)
                body.Children.Add(Stack(4, FieldLabel("解説"), Line("解説はありません。", 15, Muted)));
        }
        else if (_tab == 1)
        {
            if (NumericDisplay.UtilityEnabled && person.EditCoupons is { } edit)
            {
                var button = Button("称号を編集", ButtonRole.Standard);
                AutomationProperties.SetAutomationId(button, "InspectorCouponEdit");
                button.IsEnabled = !_editingPerson;
                PadNavigation.Bind(button, async () => { if (NumericDisplay.UtilityEnabled) await EditDetailAsync(button, edit, "称号を変更できませんでした。"); });
                body.Children.Add(button);
            }
            var titles = NumericDisplay.Debug ? person.DebugHistory ?? person.History : person.History;
            if (titles.Length == 0) body.Children.Add(Line("表示できる称号はありません。", 15, Muted));
            foreach (var title in titles) body.Children.Add(Line(title, 16, Ink));
        }
        else if (_tab == 3)
        {
            if (person.LoadingNumeric) body.Children.Add(Line("能力値を読み込んでいます…", 15, Muted));
            else if (person.Numeric is { } numeric) body.Children.Add(NumericInspector.Person(numeric));
            else body.Children.Add(Line("利用できる数値情報がありません。", 15, Muted));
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
            var anchors = new FrameworkElement?[person.Cards.Length];
            for (int i = 0; i < person.Cards.Length; )
            {
                var kind = person.Cards[i].Kind;
                body.Children.Add(Line(kind, 15, AccentText));
                int begin = i++;
                while (i < person.Cards.Length && person.Cards[i].Kind == kind) i++;
                body.Children.Add(RenderOwnedCards(person.Cards, begin, i, anchors));
            }
        }
        return body;
    }

    private FrameworkElement RenderOwnedCards(InspectorCard[] cards, int start, int end, FrameworkElement?[] anchors)
    {
        const double preferred = 110, gap = 8; // Same middle card size as the backpack.
        var grid = new Grid { ColumnSpacing = gap, RowSpacing = gap, Margin = new Thickness(0, 0, 8, 3) };
        var frames = new List<Grid>();
        for (int i = start; i < end; i++)
        {
            int selected = i;
            var card = cards[i];
            bool depleted = card.Availability == "使用不可";
            var face = card.Inventory is { } source
                ? InventoryScreen.CreateInventoryFace(source, depleted)
                : new CardFace(card.Name, Icon(Symbol.ShowBcc));
            var button = face.CreateButton();
            bool Inspect()
            {
                OpenCardTooltip(button, cards, selected, index => anchors[index]);
                return true;
            }
            PadNavigation.Bind(button, () => Inspect());
            Bind(button, Inspect);
            AutomationProperties.SetAutomationId(button, $"InspectorOwnedCard{selected}");
            AutomationProperties.SetItemType(button, card.Kind);
            AutomationProperties.SetItemStatus(button, depleted ? "使用不可" : card.Inventory?.Uses.Description ?? "");
            anchors[i] = button;
            var frame = face.Frame(button, preferred);
            frames.Add(frame);
            grid.Children.Add(frame);
        }

        int lastColumns = 0;
        void Arrange(double available)
        {
            if (available <= 0) return;
            double width = Math.Min(available, preferred);
            int columns = Math.Min(frames.Count, Math.Max(1, (int)((available + gap) / (width + gap))));
            foreach (var frame in frames)
                if (frame.Width != width) CardFace.Resize(frame, width);
            if (lastColumns == columns) return;
            lastColumns = columns;
            grid.ColumnDefinitions.Clear();
            grid.RowDefinitions.Clear();
            for (int i = 0; i < columns; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int i = 0; i < frames.Count; i++)
            {
                if (i % columns == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                SetColumn(frames[i], i % columns);
                SetRow(frames[i], i / columns);
            }
        }
        Arrange(preferred); // One valid column until the inspector is measured.
        grid.SizeChanged += (_, e) => Arrange(e.NewSize.Width);
        return grid;
    }

    private static Grid Header(string name, string subtitle, FrameworkElement art)
    {
        var row = new Grid { ColumnSpacing = 13 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(new Border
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
