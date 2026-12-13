using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IWA;

internal sealed class PartyRow : Grid
{
    private const int Columns = 6;
    private const double SelectionCardWidth = 82;
    private const double ActionsWidth = 86;
    private readonly List<MemberCard> _cards = [];
    private readonly bool _selectMember;

    internal PartyRow(InnView inn, Action<int>? openMember = null, bool selectMember = false)
    {
        _selectMember = selectMember;
        ColumnSpacing = selectMember ? 8 : 14;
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
                button.Click += (_, _) =>
                {
                    int currentSlot = _cards.FindIndex(card => card.InitialSlot == slot);
                    if (selectMember) SelectSlot(currentSlot);
                    openMember(currentSlot);
                };
            }
            var frame = face.Frame(button, selectMember ? SelectionCardWidth : CardFace.DefaultWidth);
            var card = new Viewbox
            {
                Child = frame,
                StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            Children.Add(card);
            _cards.Add(new MemberCard(slot, card, button, face));
        }
        for (int column = 0; column < Columns; column++) ColumnDefinitions.Add(new ColumnDefinition());
        if (selectMember && _cards.Count > 0)
        {
            RowSpacing = 3;
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
            SetRow(Actions, 1);
            SetColumnSpan(Actions, Columns);
            Children.Add(Actions);
            SizeChanged += (_, args) => PositionActions(args.NewSize.Width);
        }
        PositionCards();
    }

    internal StackPanel Actions { get; } = new()
    {
        Orientation = Orientation.Horizontal, Spacing = 4, Width = ActionsWidth,
        HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed
    };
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
        _selected = slot;
        for (int i = 0; i < _cards.Count; i++)
            _cards[i].Face.SetState(selected: i == slot);
        Actions.Visibility = slot >= 0 ? Visibility.Visible : Visibility.Collapsed;
        PositionActions(ActualWidth);
    }

    private void PositionActions(double width)
    {
        if (_selected < 0 || width <= 0) return;
        double column = Math.Max(0, (width - (Columns - 1) * ColumnSpacing) / Columns);
        double center = _selected * (column + ColumnSpacing) + Math.Min(SelectionCardWidth, column) / 2;
        double left = Math.Clamp(center - ActionsWidth / 2, 0, Math.Max(0, width - ActionsWidth));
        Actions.Margin = new Thickness(left, 0, 0, 0);
    }

    private void PositionCards()
    {
        for (int slot = 0; slot < _cards.Count; slot++)
        {
            var view = _cards[slot].View;
            SetColumn(view, slot);
            if (_selectMember && _cards[slot].Button is { } button) button.TabIndex = slot;
        }
    }

    private sealed record MemberCard(int InitialSlot, Viewbox View, Button? Button, CardFace Face);
}
