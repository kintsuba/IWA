using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class PartyRow : Grid
{
    private const int Columns = 6;
    private readonly List<Border> _selectionFrames = [];

    internal PartyRow(InnView inn, Action<int>? openMember = null, bool selectMember = false)
    {
        ColumnSpacing = RowSpacing = 14;
        AutomationProperties.SetName(this, "パーティ");
        foreach (var (name, slot) in inn.Members.Select((name, slot) => (name, slot)))
        {
            string? portrait = slot < inn.MemberPortraits.Length ? inn.MemberPortraits[slot] : null;
            var face = TitleScreen.Card(name, "FATHER", openMember is null ? null : () =>
            {
                if (selectMember) SelectSlot(slot);
                openMember(slot);
            },
                RegistrationScreen.PortraitPicture(portrait, Stretch.UniformToFill), displayOnly: openMember is null,
                cardWidth: selectMember ? 102 : TitleScreen.CardWidth);
            if (selectMember)
            {
                var frame = new Border { BorderThickness = new Thickness(3), IsHitTestVisible = false };
                _selectionFrames.Add(frame);
                face.Children.Add(frame);
            }
            var card = new Viewbox
            {
                Child = face,
                StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            Children.Add(card);
        }
        ArrangeCards(Columns);
        if (selectMember)
            SizeChanged += (_, args) => ArrangeCards(args.NewSize.Width < 540 ? 3 : Columns);
    }

    internal IEnumerable<Button> MemberButtons => Children.OfType<Viewbox>()
        .SelectMany(viewbox => ((Grid)viewbox.Child).Children.OfType<Button>());

    internal void SelectSlot(int slot)
    {
        for (int i = 0; i < _selectionFrames.Count; i++)
            _selectionFrames[i].BorderBrush = i == slot ? AccentText : null;
    }

    private void ArrangeCards(int columns)
    {
        if (ColumnDefinitions.Count == columns) return;
        ColumnDefinitions.Clear();
        RowDefinitions.Clear();
        for (int column = 0; column < columns; column++) ColumnDefinitions.Add(new ColumnDefinition());
        foreach (var (card, slot) in Children.OfType<Viewbox>().Select((card, slot) => (card, slot)))
        {
            if (slot % columns == 0) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            SetColumn(card, slot % columns);
            SetRow(card, slot / columns);
        }
    }
}
