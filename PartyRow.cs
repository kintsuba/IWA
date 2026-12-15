using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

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
    private const int TabStopsPerMember = 4;
    private readonly List<MemberCard> _cards = [];
    private readonly bool _selectMember;
    private readonly (Button Previous, Button Next, Button Remove)? _actions;
    private int _selected = -1;

    internal PartyRow(InnView inn, Action<int>? openMember = null,
        (Button Previous, Button Next, Button Remove)? actions = null)
    {
        _actions = actions;
        bool selectMember = actions.HasValue;
        _selectMember = selectMember;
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
                button.Click += (_, _) => Open();
                if (selectMember)
                    button.GotFocus += (_, _) =>
                    {
                        if (button.FocusState == FocusState.Keyboard) Open();
                    };
            }
            var frame = face.Frame(button, selectMember ? CompactCardWidth : CardFace.DefaultWidth);
            var card = new Viewbox
            {
                Child = frame,
                StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = selectMember ? HorizontalAlignment.Center : HorizontalAlignment.Left
            };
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
            Children.Add(overlay);
            SizeChanged += (_, args) => PositionActions(args.NewSize.Width);
        }
        PositionCards();
    }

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
            actions.Previous.TabIndex = TabStopsPerMember * slot + 1;
            actions.Next.TabIndex = TabStopsPerMember * slot + 2;
            actions.Remove.TabIndex = TabStopsPerMember * slot + 3;
        }
        PositionActions(ActualWidth);
    }

    private void PositionActions(double width)
    {
        if (_actions is not { } actions || _cards.Count == 0 || width <= 0) return;
        // Only the selected card uses the gutters, so adjacent cards can share one gutter.
        double column = width / Columns;
        bool placeAtSides = column >= CompactCardWidth + SideGutter;
        double cardWidth = placeAtSides
            ? Math.Min(WideCardWidth, column - SideGutter)
            : Math.Clamp(column - CompactColumnGap, 0, CompactCardWidth);
        const double topCornerInset = 2;
        for (int i = 0; i < _cards.Count; i++)
        {
            var card = _cards[i];
            CardFace.Resize(card.Frame, cardWidth);
            card.View.Margin = placeAtSides ? new Thickness(0, 0, SideGutter, 0) : new Thickness(0);
            card.Face.SetCaptionAction(
                i == _selected ? actions.Remove.Width + topCornerInset : 0,
                actions.Remove.Height + topCornerInset);
        }
        var reservedHeight = new GridLength(placeAtSides ? 0 : SideSpace);
        if (RowDefinitions[1].Height != reservedHeight) RowDefinitions[1].Height = reservedHeight;
        if (_selected < 0) return;

        double cardHeight = CardFace.HeightFor(cardWidth);
        double center = _selected * column + (column - (placeAtSides ? SideGutter : 0)) / 2;
        double right = center + cardWidth / 2;
        double removeLeft = right - actions.Remove.Width - topCornerInset;
        actions.Remove.Margin = new Thickness(
            Math.Clamp(removeLeft, 0, Math.Max(0, width - actions.Remove.Width)), topCornerInset, 0, 0);
        if (placeAtSides)
        {
            double arrowTop = (cardHeight - ActionSize) / 2;
            actions.Previous.Margin = new Thickness(center - cardWidth / 2 - SideSpace, arrowTop, 0, 0);
            actions.Next.Margin = new Thickness(right + ActionGap, arrowTop, 0, 0);
            return;
        }

        Button[] visible = [.. new[] { actions.Previous, actions.Next }
            .Where(button => button.Visibility == Visibility.Visible)];
        if (visible.Length == 0) return;
        double groupWidth = visible.Sum(button => button.Width) + (visible.Length - 1) * ActionGap;
        double left = Math.Clamp(center - groupWidth / 2, 0, Math.Max(0, width - groupWidth));
        foreach (var button in visible)
        {
            button.Margin = new Thickness(left, cardHeight + ActionGap + (ActionSize - button.Height) / 2, 0, 0);
            left += button.Width + ActionGap;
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
