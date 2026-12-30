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
    private const double ActionSize = LedgerTheme.IconSize;
    private const double ActionGap = 4;
    private const double SideSpace = ActionSize + ActionGap;
    private const double SideGutter = SideSpace + 2;
    private const double CompactColumnGap = 8;
    private const int TabStopsPerMember = 5;
    private readonly List<MemberCard> _cards = [];
    private readonly bool _selectMember;
    private readonly bool _reserveEmptySpace;
    private readonly (Button Previous, Button Next, Button Remove)? _actions;
    private int _selected = -1;
    private readonly Button? _details;
    private double _formationCardLimit = WideCardWidth;
    private bool _reserveFormationActions = true;
    private readonly HashSet<int> _concealed = [];

    internal PartyRow(InnView inn, Action<int>? openMember = null,
        (Button Previous, Button Next, Button Remove)? actions = null,
        Func<FrameworkElement, int, bool>? inspectMember = null, bool reserveEmptySpace = false, Button? details = null)
    {
        _actions = actions;
        _details = details;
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
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(ActionSize + ActionGap) });
            var overlay = new Grid();
            SetRowSpan(overlay, 2);
            SetColumnSpan(overlay, Columns);
            foreach (var button in new[] { controls.Previous, controls.Next, controls.Remove })
            {
                button.HorizontalAlignment = HorizontalAlignment.Left;
                button.VerticalAlignment = VerticalAlignment.Top;
                overlay.Children.Add(button);
            }
            if (details is not null)
            {
                details.HorizontalAlignment = HorizontalAlignment.Left;
                details.VerticalAlignment = VerticalAlignment.Top;
                details.Width = Math.Max(48, FormSizing.TextWidth("詳細", details.FontFamily, details.FontSize) + details.Padding.Left + details.Padding.Right + 4);
                details.Height = Math.Max(ActionSize, details.MinHeight);
                overlay.Children.Add(details);
            }
            Children.Add(overlay);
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
            if (_details is not null)
            {
                _details.Visibility = slot >= 0 ? Visibility.Visible : Visibility.Collapsed;
                _details.TabIndex = TabStopsPerMember * slot + 4;
            }
            if (slot >= 0)
            {
                AutomationProperties.SetName(actions.Previous, $"{_cards[slot].Name}を前へ");
                AutomationProperties.SetName(actions.Next, $"{_cards[slot].Name}を後ろへ");
                AutomationProperties.SetName(actions.Remove, $"{_cards[slot].Name}を外す");
            }
            actions.Previous.TabIndex = TabStopsPerMember * slot + 1;
            actions.Next.TabIndex = TabStopsPerMember * slot + 2;
            actions.Remove.TabIndex = TabStopsPerMember * slot + 3;
        }
        PositionActions(ActualWidth);
    }

    internal void FitFormationHeight(double availableHeight, double reservedHeight = 320)
    {
        if (!_selectMember || _cards.Count == 0 || availableHeight <= 0) return;
        // Reserve room for the roster and its controls before enlarging the top cards.
        double limit = Math.Clamp(Math.Floor(Math.Min((availableHeight - reservedHeight) / CardFace.CharacterHeightRatio, availableHeight * .17)), 64, 176);
        bool reserve=availableHeight>=600;
        if (Math.Abs(limit - _formationCardLimit) < 1 && reserve==_reserveFormationActions) return;
        _formationCardLimit = limit;_reserveFormationActions=reserve;
        PositionActions(ActualWidth);
    }

    private void PositionActions(double width)
    {
        if (_actions is not { } actions || _cards.Count == 0 || width <= 0) return;
        // Only the selected card uses the gutters, so adjacent cards can share one gutter.
        double column = width / Columns;
        bool placeAtSides = column >= CompactCardWidth + SideGutter;
        double cardWidth = placeAtSides
            ? Math.Min(_formationCardLimit, column - SideGutter)
            : Math.Clamp(column - CompactColumnGap, 0, Math.Min(CompactCardWidth, _formationCardLimit));
        foreach (var card in _cards)
        {
            CardFace.Resize(card.Frame, cardWidth, portrait: true);
            card.View.Margin = placeAtSides ? new Thickness(0, 0, SideGutter, 0) : new Thickness(0);
            card.Face.SetCaptionActionHeight(placeAtSides ? actions.Remove.Height : 0);
        }
        double detailSpace = _details is null ? 0 : _details.Height + ActionGap;
        var reservedHeight = new GridLength(placeAtSides
            ? (_selected >= 0 ? detailSpace : 0)
            : (!_reserveFormationActions && _selected < 0 ? 0 : Math.Max(SideSpace, detailSpace)));
        if (RowDefinitions[1].Height != reservedHeight) RowDefinitions[1].Height = reservedHeight;
        if (_selected < 0) return;

        double cardHeight = CardFace.HeightFor(cardWidth, portrait: true);
        double center = _selected * column + (column - (placeAtSides ? SideGutter : 0)) / 2;
        double right = center + cardWidth / 2;
        if (placeAtSides)
        {
            double arrowTop = (cardHeight - ActionSize) / 2;
            double nextLeft = right + ActionGap;
            double nameCenter = _cards[_selected].Face.BorderThickness.Top + _cards[_selected].Face.NameBand.Height / 2;
            actions.Remove.Margin = new Thickness(nextLeft + (ActionSize - actions.Remove.Width) / 2,
                Math.Max(0, nameCenter - actions.Remove.Height / 2), 0, 0);
            actions.Previous.Margin = new Thickness(center - cardWidth / 2 - SideSpace, arrowTop, 0, 0);
            actions.Next.Margin = new Thickness(nextLeft, arrowTop, 0, 0);
            // Leave the original side controls alone; only the new detail command goes under the card.
            if (_details is not null)
                _details.Margin = new Thickness(Math.Clamp(center - _details.Width / 2, 0, Math.Max(0, width - _details.Width)),
                    cardHeight + ActionGap, 0, 0);
            return;
        }

        // Keep the dismissal button directly below its member, including the end slots.
        double top = cardHeight + ActionGap;
        double offset = (actions.Remove.Width + ActionSize) / 2 + ActionGap;
        actions.Remove.Margin = new Thickness(center - actions.Remove.Width / 2,
            top + (ActionSize - actions.Remove.Height) / 2, 0, 0);
        actions.Previous.Margin = new Thickness(Math.Max(0, center - offset - ActionSize / 2), top, 0, 0);
        actions.Next.Margin = new Thickness(center + offset - ActionSize / 2, top, 0, 0);
        if (_details is not null)
        {
            // Use whichever side of the original three controls has room, without moving them.
            double left = (actions.Previous.Visibility == Visibility.Visible ? actions.Previous.Margin.Left : actions.Remove.Margin.Left) - ActionGap;
            double rightEdge = (actions.Next.Visibility == Visibility.Visible ? actions.Next.Margin.Left + ActionSize : actions.Remove.Margin.Left + actions.Remove.Width) + ActionGap;
            double detailLeft = rightEdge + _details.Width <= width ? rightEdge : Math.Max(0, left - _details.Width);
            _details.Margin = new Thickness(detailLeft, top + (Math.Max(ActionSize, _details.Height) - _details.Height) / 2, 0, 0);
        }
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
