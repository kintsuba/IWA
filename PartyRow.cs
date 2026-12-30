using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace IWA;

internal sealed class PartyRow : Grid
{
    private const int Columns = 6;
    private const double CompactCardWidth = 100;
    private const double WideCardWidth = 112;
    private const double CompactColumnGap = 8;
    private const int TabStopsPerMember = 5;
    private readonly List<MemberCard> _cards = [];
    private readonly bool _selectMember;
    private readonly bool _reserveEmptySpace;
    private readonly (Button Previous, Button Next, Button Remove)? _actions;
    private int _selected = -1;
    private StackPanel? _formationActions;
    private TextBlock? _actionName;
    private Button? _details;
    private double _formationCardLimit = WideCardWidth;
    private readonly HashSet<int> _concealed = [];

    internal PartyRow(InnView inn, Action<int>? openMember = null,
        (Button Previous, Button Next, Button Remove)? actions = null,
        Func<FrameworkElement, int, bool>? inspectMember = null, bool reserveEmptySpace = false, Button? details = null)
    {
        _actions = actions;
        _reserveEmptySpace = reserveEmptySpace;
        bool selectMember = actions.HasValue;
        _selectMember = selectMember;
        if (!selectMember)
        {
            MaxWidth = reserveEmptySpace ? LedgerTheme.PartyCoverWidth : 1100;
            Margin = new Thickness(LedgerTheme.CoverMargin, 0, LedgerTheme.CoverMargin, 10);
        }
        ColumnSpacing = selectMember ? 0 : 14;
        AutomationProperties.SetName(this, "パーティ");
        foreach (var (name, slot) in inn.Members.Select((name, slot) => (name, slot)))
        {
            string? portrait = slot < inn.MemberPortraits.Length ? inn.MemberPortraits[slot] : null;
            var face = new CardFace(name, RegistrationScreen.PortraitPicture(portrait, Stretch.UniformToFill),
                portrait: true);
            Button? button = null;
            if (openMember is not null)
            {
                button = face.CreateButton();
                void Open()
                {
                    int currentSlot = _cards.FindIndex(card => card.InitialSlot == slot);
                    if (selectMember) SelectSlot(currentSlot);
                    openMember(currentSlot);
                }
                PadNavigation.Bind(button, Open, $"party-member-{slot}");
                if (selectMember)
                    button.GotFocus += (_, _) =>
                    {
                        if (button.FocusState == FocusState.Keyboard) Open();
                    };
            }
            else if (inspectMember is not null)
            {
                // Adventure portraits must be reachable by keyboard/pad without
                // turning a normal left click into a new game action.
                button = face.CreateButton(clickable: false);
                button.AllowFocusOnInteraction = false;
                button.Resources["ButtonBackgroundPointerOver"] = LedgerTheme.Clear;
                button.Resources["ButtonBackgroundPressed"] = LedgerTheme.Clear;
                PadNavigation.Register(button, () => { }, $"party-member-{slot}");
            }
            if (selectMember)
                face.NameBand.SizeChanged += (_, _) =>
                {
                    if (_selected >= 0 && _cards[_selected].Face == face) PositionActions(ActualWidth);
                };
            var frame = face.Frame(button, selectMember ? CompactCardWidth : CardFace.DefaultWidth);
            var card = new Viewbox
            {
                Child = frame,
                StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = selectMember ? HorizontalAlignment.Center : HorizontalAlignment.Left
            };
            if (inspectMember is not null) DetailInspector.Bind(frame,
                () =>
                {
                    int currentSlot = _cards.FindIndex(card => card.InitialSlot == slot);
                    return currentSlot >= 0 && !_concealed.Contains(currentSlot) && inspectMember(button is not null ? button : frame, currentSlot);
                });
            Children.Add(card);
            _cards.Add(new MemberCard(slot, card, frame, button, face, name, portrait));
        }
        for (int column = 0; column < Columns; column++) ColumnDefinitions.Add(new ColumnDefinition());
        if (actions is { } controls && _cards.Count > 0)
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = Math.Max(LedgerTheme.IconSize, LedgerTheme.FieldHeight) + 4 });
            _actionName = LedgerTheme.Text("", LedgerTheme.NoteSize);
            _actionName.VerticalAlignment = VerticalAlignment.Center;
            _actionName.TextTrimming = TextTrimming.CharacterEllipsis;
            _actionName.MaxWidth = 140;
            _formationActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5,
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0), Children = { _actionName } };
            _details = details;
            if (details is not null) { details.VerticalAlignment = VerticalAlignment.Center; _formationActions.Children.Add(details); }
            foreach (var button in new[] { controls.Previous, controls.Next, controls.Remove })
            {
                button.VerticalAlignment = VerticalAlignment.Center;
                _formationActions.Children.Add(button);
            }
            SetRow(_formationActions, 1);
            SetColumnSpan(_formationActions, Columns);
            Children.Add(_formationActions);
            SizeChanged += (_, args) => PositionActions(args.NewSize.Width);
        }
        PositionCards();
    }

    internal const int ClassicLeft = 9, ClassicStep = 104;
    internal const double ClassicWidth = 95;
    internal const int ClassicTop = 285;
    private bool _classicLayout;

    internal void SetClassicLayout(bool classic)
    {
        if (_classicLayout == classic) return;
        _classicLayout = classic;
        Margin = classic ? new Thickness(0, 0, 0, 5)
            : new Thickness(LedgerTheme.CoverMargin, 0, LedgerTheme.CoverMargin, 10);
        if (!classic) return;
        Padding = new Thickness(ClassicLeft, 0, 8, 0);
        ColumnSpacing = ClassicStep - ClassicWidth;
        foreach (var card in _cards) CardFace.Resize(card.Frame, ClassicWidth, portrait: true);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (!_selectMember && !_classicLayout && double.IsFinite(availableSize.Width))
        {
            // Spend less space on gutters before shrinking the names inside the six columns.
            double inset = Math.Clamp((availableSize.Width - 540) / 6, 6,
                LedgerTheme.CoverContentInset + LedgerTheme.PageContentInset);
            Padding = new Thickness(inset, 0, inset, 0);
            ColumnSpacing = Math.Clamp(inset / 2, 6, 14);
            double column = (availableSize.Width - 2 * inset - (Columns - 1) * ColumnSpacing) / Columns;
            double maximum = _reserveEmptySpace ? ResponsiveLayout.InnCardLimit(this) : CardFace.DefaultWidth;
            double width = Math.Clamp(Math.Floor(column), 64, maximum);
            foreach (var card in _cards)
                if (card.Frame.Width != width) CardFace.Resize(card.Frame, width, portrait: true);

            // Keep the inn table's vertical geometry stable without displaying a phantom card.
            if (_reserveEmptySpace && _cards.Count == 0)
            {
                var measured = base.MeasureOverride(availableSize);
                return new Size(measured.Width, Math.Max(measured.Height, CardFace.HeightFor(width, portrait: true)));
            }
        }
        return base.MeasureOverride(availableSize);
    }

    // AdventureScreen alone updates the game field; the inn/formation
    // constructor continues to display the normal portrait cards.
    internal void ApplyAdventureStatus(JsonNode view)
    {
        // During scripted party hide/show, do not flash a replacement card
        // before the outgoing row finishes its existing slide animation.
        if (view["party_visible"]?.GetValue<bool>() == false) return;
        for (int slot = 0; slot < _cards.Count; slot++)
        {
            ApplyFieldStatus(slot, FieldCardStatus.At(view, slot));
        }
    }

    internal void ApplyCueStatus(int slot, JsonObject status)
    {
        if (slot < 0 || slot >= _cards.Count || _concealed.Contains(slot)) return;
        FieldCardStatus.Read(new JsonObject { ["card_status"] = status.DeepClone() }, null).Apply(_cards[slot].Face);
    }

    private void ApplyFieldStatus(int slot, FieldCardStatus status)
    {
        var card = _cards[slot];
        if (status.Concealed) _concealed.Add(slot);
        else _concealed.Remove(slot);
        status.Apply(card.Face);
        card.Frame.IsHitTestVisible = !status.Concealed;
        if (card.Button is { } button)
        {
            AutomationProperties.SetAutomationId(button, $"AdventurePartyMember{slot}");
            AutomationProperties.SetName(button, status.Concealed ? "" : card.Name);
            AutomationProperties.SetAccessibilityView(button, status.Concealed
                ? Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw
                : Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Control);
            button.IsTabStop = !status.Concealed;
        }
        else AutomationProperties.SetAutomationId(card.Face, $"AdventurePartyMember{slot}");
    }

    internal FrameworkElement? CardForEffect(int slot) =>
        slot >= 0 && slot < _cards.Count && !_concealed.Contains(slot) ? _cards[slot].Frame : null;

    internal IEnumerable<Button> MemberButtons => _cards.Select(card => card.Button).OfType<Button>();

    internal int SlotOf(Button button) => _cards.FindIndex(card => card.Button == button);

    internal (string Name, string? Portrait) AdventurerFor(Button button)
    {
        var card = _cards[SlotOf(button)];
        return (card.Name, card.Portrait);
    }

    internal void MoveMember(int from, int to)
    {
        var card = _cards[from];
        _cards.RemoveAt(from);
        _cards.Insert(to, card);
        PositionCards();
    }

    internal void SelectSlot(int slot)
    {
        _selected = slot;
        for (int i = 0; i < _cards.Count; i++)
            _cards[i].Face.SetState(selected: i == slot);
        if (_actions is { } actions)
        {
            actions.Previous.Visibility = slot > 0 ? Visibility.Visible : Visibility.Collapsed;
            actions.Next.Visibility = slot >= 0 && slot + 1 < _cards.Count ? Visibility.Visible : Visibility.Collapsed;
            actions.Remove.Visibility = slot >= 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_formationActions is not null) _formationActions.Visibility = slot >= 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_actionName is not null) _actionName.Text = slot >= 0 ? _cards[slot].Name : "";
            if (slot >= 0)
            {
                AutomationProperties.SetName(actions.Previous, $"{_cards[slot].Name}を前へ");
                AutomationProperties.SetName(actions.Next, $"{_cards[slot].Name}を後ろへ");
                AutomationProperties.SetName(actions.Remove, $"{_cards[slot].Name}を外す");
            }
            if (_details is not null) _details.TabIndex = TabStopsPerMember * slot + 1;
            actions.Previous.TabIndex = TabStopsPerMember * slot + 2;
            actions.Next.TabIndex = TabStopsPerMember * slot + 3;
            actions.Remove.TabIndex = TabStopsPerMember * slot + 4;
        }
        PositionActions(ActualWidth);
    }

    internal void FitFormationHeight(double availableHeight, double reservedHeight = 320)
    {
        if (!_selectMember || _cards.Count == 0 || availableHeight <= 0) return;
        // Reserve room for the roster and its controls before enlarging the top cards.
        double limit = Math.Clamp(Math.Floor(Math.Min((availableHeight - reservedHeight) / CardFace.CharacterHeightRatio, availableHeight * .17)), 64, 176);
        // On a short window the roster must not lose a row to an empty command strip.
        RowDefinitions[1].MinHeight = availableHeight >= 620 ? Math.Max(LedgerTheme.IconSize, LedgerTheme.FieldHeight) + 4 : 0;
        if (Math.Abs(limit - _formationCardLimit) < 1) return;
        _formationCardLimit = limit;
        PositionActions(ActualWidth);
    }

    private void PositionActions(double width)
    {
        if (_actions is null || _cards.Count == 0 || width <= 0) return;
        double column = width / Columns;
        double cardWidth = Math.Clamp(column - CompactColumnGap, 0, _formationCardLimit);
        foreach (var card in _cards)
        {
            CardFace.Resize(card.Frame, cardWidth, portrait: true);
            card.View.Margin = new Thickness(0);
        }
        if (_actionName is not null) _actionName.MaxWidth = Math.Clamp(width - 205, 45, 140);
    }

    private void PositionCards()
    {
        for (int slot = 0; slot < _cards.Count; slot++)
        {
            var view = _cards[slot].View;
            SetColumn(view, slot);
            if (_selectMember && _cards[slot].Button is { } button) button.TabIndex = TabStopsPerMember * slot;
        }
    }

    private sealed record MemberCard(int InitialSlot, Viewbox View, Grid Frame, Button? Button, CardFace Face,
        string Name, string? Portrait);
}
