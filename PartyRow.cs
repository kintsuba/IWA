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
        ColumnSpacing = RowSpacing = 14;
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
                cardWidth: selectMember ? 102 : TitleScreen.CardWidth);
            Border? frame = null;
            if (selectMember)
            {
                frame = new Border { BorderThickness = new Thickness(3), IsHitTestVisible = false };
                face.Children.Add(frame);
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
        ArrangeCards(Columns);
        if (selectMember)
            SizeChanged += (_, args) => ArrangeCards(args.NewSize.Width < 540 ? 3 : Columns);
    }

    internal IEnumerable<Button> MemberButtons => _cards.Select(card => card.Button).OfType<Button>();

    internal int SlotOf(Button button) => _cards.FindIndex(card => card.Button == button);

    internal void MoveMember(int from, int to)
    {
        var card = _cards[from];
        _cards.RemoveAt(from);
        _cards.Insert(to, card);
        PositionCards(ColumnDefinitions.Count);
    }

    internal void SelectSlot(int slot)
    {
        for (int i = 0; i < _cards.Count; i++)
            if (_cards[i].Frame is { } frame)
                frame.BorderBrush = i == slot ? AccentText : null;
    }

    private void ArrangeCards(int columns)
    {
        if (ColumnDefinitions.Count == columns) return;
        ColumnDefinitions.Clear();
        RowDefinitions.Clear();
        for (int column = 0; column < columns; column++) ColumnDefinitions.Add(new ColumnDefinition());
        for (int slot = 0; slot < _cards.Count; slot += columns)
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        PositionCards(columns);
    }

    private void PositionCards(int columns)
    {
        for (int slot = 0; slot < _cards.Count; slot++)
        {
            var view = _cards[slot].View;
            SetColumn(view, slot % columns);
            SetRow(view, slot / columns);
            if (_cards[slot] is { Frame: not null, Button: { } button }) button.TabIndex = slot;
        }
    }

    private sealed record MemberCard(int InitialSlot, Viewbox View, Button? Button, Border? Frame);
}
