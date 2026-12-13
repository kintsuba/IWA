using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class PartyRow : Grid
{
    private const int Columns = 6;
    private readonly List<MemberCard> _cards = [];

    internal PartyRow(InnView inn, Action<int>? openMember = null, bool selectMember = false)
    {
        ColumnSpacing = selectMember ? 8 : 14;
        AutomationProperties.SetName(this, "パーティ");
        foreach (var (name, slot) in inn.Members.Select((name, slot) => (name, slot)))
        {
            string? portrait = slot < inn.MemberPortraits.Length ? inn.MemberPortraits[slot] : null;
            var face = TitleScreen.Card(name, "FATHER", openMember is null ? null : () =>
            {
                int currentSlot = _cards.FindIndex(card => card.InitialSlot == slot);
                if (selectMember) SelectSlot(currentSlot);
                openMember(currentSlot);
            },
                RegistrationScreen.PortraitPicture(portrait, Stretch.UniformToFill), displayOnly: openMember is null,
                cardWidth: selectMember ? 82 : TitleScreen.CardWidth);
            Border? frame = null;
            if (selectMember)
            {
                frame = new Border { BorderThickness = new Thickness(3), IsHitTestVisible = false };
                face.Children.Add(frame);
                var member = face.Children.OfType<Button>().Single();
                face.PointerEntered += (_, _) => { if (SlotOf(member) != _selected) frame.BorderBrush = Brush(0xCB963E); };
                face.PointerExited += (_, _) => { if (SlotOf(member) != _selected) frame.BorderBrush = null; };
            }
            var card = new Viewbox
            {
                Child = face,
                StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            Children.Add(card);
            _cards.Add(new MemberCard(slot, card, face.Children.OfType<Button>().SingleOrDefault(), frame));
        }
        for (int column = 0; column < Columns; column++) ColumnDefinitions.Add(new ColumnDefinition());
        PositionCards();
    }

    internal Grid Actions { get; } = new();
    private int _selected = -1;

    internal IEnumerable<Button> MemberButtons => _cards.Select(card => card.Button).OfType<Button>();

    internal int SlotOf(Button button) => _cards.FindIndex(card => card.Button == button);

    internal void MoveMember(int from, int to)
    {
        var card = _cards[from];
        _cards.RemoveAt(from);
        _cards.Insert(to, card);
        PositionCards();
    }

    internal void SelectSlot(int slot)
    {
        if (_selected == slot && (slot < 0 || Actions.Parent == _cards[slot].View.Child)) return;
        if (Actions.Parent is Grid previous) previous.Children.Remove(Actions);
        _selected = slot;
        if (slot >= 0) ((Grid)_cards[slot].View.Child).Children.Add(Actions);
        for (int i = 0; i < _cards.Count; i++)
            if (_cards[i].Frame is { } frame)
                frame.BorderBrush = i == slot ? AccentText : null;
    }

    private void PositionCards()
    {
        for (int slot = 0; slot < _cards.Count; slot++)
        {
            var view = _cards[slot].View;
            SetColumn(view, slot);
            if (_cards[slot] is { Frame: not null, Button: { } button }) button.TabIndex = slot;
        }
    }

    private sealed record MemberCard(int InitialSlot, Viewbox View, Button? Button, Border? Frame);
}
