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

    public InnScreen(InnView? inn, bool camping, Action<bool> changeMode,
        Action openFormation, Action<int> openParty, Action openBoard, Action openGuild, Action openInventory, Action openStorage,
        Action resume, Action leave, Action save, Func<Task> showSettings, Func<Task> editFunds, Action? discardCheckpoint = null, Action? openAlbum = null, Func<Task<(InnView Inn, InventoryView Inventory)>>? loadInventory = null)
    {
        bool party = inn?.Members.Length > 0;
        camping &= party;
        var heading = Heading(inn?.Name ?? "冒険者の宿");
        var page = new StackPanel { Spacing = 18 };
        page.Children.Add(heading);

        var commands = CardGrid();
        var campCommands = CardGrid();
        commands.Children.Add(CardFace.Command("パーティ編成", "COMMAND2", openFormation));
        if (inn is not null)
        {
            commands.Children.Add(CardFace.Command("アルバム", "COMMAND3", inn.SupportsInnAlbum ? openAlbum : null));
            commands.Children.Add(CardFace.Command("冒険の再開", "COMMAND4", inn.HasCheckpoint ? resume : null));
            commands.Children.Add(CardFace.Command("冒険者のギルド", "GUILD", openGuild));
            commands.Children.Add(CardFace.Command("貼紙を見る", "COMMAND6", openBoard));
            commands.Children.Add(CardFace.Command("カード置場", "COMMAND5", inn.SupportsSharedStorage ? openStorage : null));
            if (party)
            {
                commands.Children.Add(CardFace.Command("荷物袋", "COMMAND7", openInventory));
                campCommands.Children.Add(CardFace.Command("荷物袋", "COMMAND7", openInventory));
                campCommands.Children.Add(CardFace.Command("パーティ情報", "FATHER", () => openParty(-1),
                    ClassicPictures.HasPicture("FATHER") ? null : Icon(Symbol.People)));
            }
            if (inn.SupportsInnSnapshots && !inn.HasCheckpoint)
                commands.Children.Add(CardFace.Command("セーブ", "COMMAND11", save));
        }
        commands.Children.Add(CardFace.Command("宿を出る", "COMMAND1", leave));

        var room = new Grid { RowSpacing = 18 };
        room.ColumnDefinitions.Add(new ColumnDefinition());
        room.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        room.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        room.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bool hasIllustration = ClassicPictures.HasPicture("AdventurersInn");
        if (hasIllustration)
        {
            var art = new Border
            {
                Child = ClassicPictures.Picture("AdventurersInn", CompositionStretch.Uniform),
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
        if (discardCheckpoint is not null && inn?.HasCheckpoint == true)
        {
            var discard = Button("中断した冒険を破棄…", ButtonRole.Subtle, discardCheckpoint);
            var checkpoint = new Grid();
            checkpoint.ColumnDefinitions.Add(new ColumnDefinition());
            checkpoint.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var hint = Text("「冒険の再開」で中断した冒険を続けられます。", 16, AccentText);
            hint.VerticalAlignment = VerticalAlignment.Center;
            checkpoint.Children.Add(hint);
            SetColumn(discard, 1);
            checkpoint.Children.Add(discard);
            page.Children.Add(checkpoint);
        }

        if (inn is not null && party)
        {
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var members = new PartyRow(inn, openParty, inspectMember: (anchor, slot) =>
                InspectorData.ShowInn(anchor, inn, slot, loadInventory));
            SetRow(members, 1);
            Children.Add(members);
        }

        int preferredColumns = Math.Max(2, (commands.Children.Count + 1) / 2);
        double commandsWidth = preferredColumns * CardFace.DefaultWidth + (preferredColumns - 1) * CardGap;
        double roomWidth = commandsWidth + (hasIllustration ? ArtWidth + ArtGap : 0);
        double coverWidth = party ? PartyCoverWidth : 820;
        double compactWidth = Math.Min(roomWidth + 2 * PageInset, coverWidth + 2 * CoverMargin);
        void ArrangeRoom(double viewportWidth)
        {
            double width = Math.Max(0, Math.Min(viewportWidth, coverWidth + 2 * CoverMargin) - 2 * PageInset);
            double besideWidth = campCommands.Visibility == Visibility.Visible
                ? ArtWidth + ArtGap + 2 * CardFace.DefaultWidth + CardGap : roomWidth;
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
        }

        void ShowMode(bool showCamp)
        {
            commands.Visibility = showCamp ? Visibility.Collapsed : Visibility.Visible;
            campCommands.Visibility = showCamp ? Visibility.Visible : Visibility.Collapsed;
        }
        ShowMode(camping);
        if (inn is not null)
        {
            BottomBar = StatusBar.ForInn(inn, camping, showCamp =>
            {
                ShowMode(showCamp);
                changeMode(showCamp);
            }, showSettings, editFunds);
        }
        var cover = Cover(Page(page), width: coverWidth, height: double.PositiveInfinity);
        cover.VerticalAlignment = VerticalAlignment.Center;
        var upper = new RoomLayout(ArrangeRoom) { Children = { cover } };
        Children.Insert(0, new HeightFitViewport(upper, compactWidth: compactWidth));
    }

    internal Border? BottomBar { get; }

    private sealed class RoomLayout(Action<double> arrangeCards) : Grid
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            arrangeCards(availableSize.Width);
            return base.MeasureOverride(availableSize);
        }
    }

    private static Grid CardGrid() => new()
    {
        ColumnSpacing = CardGap, RowSpacing = CardGap, HorizontalAlignment = HorizontalAlignment.Center
    };

    private static void ArrangeCards(Grid cards, double width, int maxColumns)
    {
        int columns = Math.Clamp((int)((width + CardGap) / (CardFace.DefaultWidth + CardGap)), 1, maxColumns);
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
