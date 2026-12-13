using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class InnScreen : Grid
{
    private const double CardGap = 14;
    private const double ArtWidth = 248;
    private const double ArtGap = 24;
    private const double PageInset = CoverMargin + CoverContentInset + PageContentInset;
    private readonly Action<double> _arrangeCards;

    public InnScreen(InnView? inn, bool camping, Action<bool> changeMode,
        Action openFormation, Action<int> openParty, Action openBoard, Action openInventory, Action resume, Action leave,
        Func<Task> showSettings)
    {
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bool party = inn?.Members.Length > 0;
        camping &= party;
        var heading = Heading(inn?.Name ?? "冒険者の宿");
        var page = new StackPanel { Spacing = 18 };
        page.Children.Add(heading);

        var commands = CardGrid();
        var campCommands = CardGrid();
        commands.Children.Add(TitleScreen.Card("パーティ編成", "COMMAND2", openFormation));
        if (inn is not null)
        {
            commands.Children.Add(TitleScreen.Card("アルバム", "COMMAND3", null));
            commands.Children.Add(TitleScreen.Card("冒険の再開", "COMMAND4", inn.HasCheckpoint ? resume : null));
            commands.Children.Add(TitleScreen.Card("貼紙を見る", "COMMAND6", openBoard));
            commands.Children.Add(TitleScreen.Card("カード置場", "COMMAND5", null));
            if (party)
            {
                commands.Children.Add(TitleScreen.Card("荷物袋", "COMMAND7", openInventory));
                campCommands.Children.Add(TitleScreen.Card("荷物袋", "COMMAND7", openInventory));
                campCommands.Children.Add(TitleScreen.Card("パーティ情報", "FATHER", () => openParty(-1),
                    TitleScreen.HasPicture("FATHER") ? null : Icon(Symbol.People)));
            }
            commands.Children.Add(TitleScreen.Card("セーブ", "COMMAND11", null));
        }
        commands.Children.Add(TitleScreen.Card("宿を出る", "COMMAND1", leave));

        var room = new Grid { RowSpacing = 18 };
        room.ColumnDefinitions.Add(new ColumnDefinition());
        room.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        room.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        room.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bool hasIllustration = TitleScreen.HasPicture("AdventurersInn");
        if (hasIllustration)
        {
            var art = new Border
            {
                Child = TitleScreen.Picture("AdventurersInn", CompositionStretch.Uniform),
                Background = Brush(0x3E2B2E), BorderBrush = Edge, BorderThickness = new Thickness(2),
                Padding = new Thickness(4), MaxWidth = ArtWidth, Height = 164
            };
            var picture = WithShadow(art, blur: 10, depth: 4);
            picture.MaxWidth = ArtWidth;
            picture.VerticalAlignment = VerticalAlignment.Center;
            room.Children.Add(picture);
        }
        room.Children.Add(commands);
        room.Children.Add(campCommands);
        page.Children.Add(room);

        if (inn is not null && party)
        {
            page.Children.Add(new Border { Height = 1, Background = Edge, Margin = new Thickness(0, 0, 0, 2) });
            page.Children.Add(new PartyRow(inn, openParty));
        }

        int preferredColumns = Math.Max(2, (commands.Children.Count + 1) / 2);
        double commandsWidth = preferredColumns * TitleScreen.CardWidth + (preferredColumns - 1) * CardGap;
        double roomWidth = commandsWidth + (hasIllustration ? ArtWidth + ArtGap : 0);
        double coverWidth = party ? PartyCoverWidth : 820;
        CompactWidth = Math.Min(roomWidth + 2 * PageInset, coverWidth + 2 * CoverMargin);
        _arrangeCards = viewportWidth =>
        {
            double width = Math.Max(0, Math.Min(viewportWidth, coverWidth + 2 * CoverMargin) - 2 * PageInset);
            double besideWidth = campCommands.Visibility == Visibility.Visible
                ? ArtWidth + ArtGap + 2 * TitleScreen.CardWidth + CardGap : roomWidth;
            bool beside = hasIllustration && width >= besideWidth;
            // A zero-width column still contributes ColumnSpacing.
            room.ColumnSpacing = beside ? ArtGap : 0;
            room.ColumnDefinitions[0].Width = beside ? new GridLength(ArtWidth) : new GridLength(1, GridUnitType.Star);
            room.ColumnDefinitions[1].Width = beside ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            double availableWidth = beside ? width - ArtWidth - room.ColumnSpacing : width;
            foreach (var cards in new[] { commands, campCommands })
            {
                SetColumn(cards, beside ? 1 : 0);
                SetRow(cards, hasIllustration && !beside ? 1 : 0);
            }
            ArrangeCards(commands, availableWidth, preferredColumns);
            ArrangeCards(campCommands, availableWidth, 2);
        };

        void ShowMode(bool showCamp)
        {
            commands.Visibility = showCamp ? Visibility.Collapsed : Visibility.Visible;
            campCommands.Visibility = showCamp ? Visibility.Visible : Visibility.Collapsed;
        }
        ShowMode(camping);
        Border? status = null;
        if (inn is not null)
        {
            status = StatusBar.ForInn(inn, camping, showCamp =>
            {
                ShowMode(showCamp);
                changeMode(showCamp);
            }, showSettings);
            SetRow(status, 1);
            Children.Add(status);
        }
        var cover = Cover(Page(page), width: coverWidth, height: double.PositiveInfinity);
        cover.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(cover);
    }

    internal double CompactWidth { get; }

    protected override Size MeasureOverride(Size availableSize)
    {
        _arrangeCards(availableSize.Width);
        return base.MeasureOverride(availableSize);
    }

    private static Grid CardGrid() => new()
    {
        ColumnSpacing = CardGap, RowSpacing = CardGap, HorizontalAlignment = HorizontalAlignment.Center
    };

    private static void ArrangeCards(Grid cards, double width, int maxColumns)
    {
        int columns = Math.Clamp((int)((width + CardGap) / (TitleScreen.CardWidth + CardGap)), 1, maxColumns);
        if (cards.ColumnDefinitions.Count == columns) return;
        cards.ColumnDefinitions.Clear();
        cards.RowDefinitions.Clear();
        for (int column = 0; column < columns; column++)
            cards.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int i = 0; i < cards.Children.Count; i++)
        {
            if (i % columns == 0) cards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var card = (FrameworkElement)cards.Children[i];
            Grid.SetColumn(card, i % columns);
            Grid.SetRow(card, i / columns);
        }
    }
}
