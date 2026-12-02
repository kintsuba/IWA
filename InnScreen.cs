using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class InnScreen : Grid
{
    private const double CardGap = 14;
    private const double ArtWidth = 248;
    private const int PartyColumns = 6;

    public InnScreen(InnView? inn, Action openBook, Action<int> openParty, Action leave)
    {
        SetBackdrop(this);
        bool party = inn?.Members.Length > 0;
        var heading = Heading(inn?.Name ?? "冒険者の宿");
        var page = new StackPanel { Spacing = 18 };
        page.Children.Add(heading);

        var commands = CardGrid();
        commands.Children.Add(TitleScreen.Card("宿帳を開く", "COMMAND2", openBook));
        if (inn is not null)
        {
            commands.Children.Add(TitleScreen.Card("アルバム", "COMMAND3", null));
            commands.Children.Add(TitleScreen.Card("冒険の再開", "COMMAND4", null));
            if (party)
            {
                commands.Children.Add(TitleScreen.Card("仲間を外す", "COMMAND10", null));
                commands.Children.Add(TitleScreen.Card("貼紙を見る", "COMMAND6", null));
            }
            commands.Children.Add(TitleScreen.Card("カード置場", "COMMAND5", null));
            if (party)
            {
                commands.Children.Add(TitleScreen.Card("荷物袋", "COMMAND7", null));
                commands.Children.Add(TitleScreen.Card("パーティ情報", "FATHER", () => openParty(-1),
                    TitleScreen.HasPicture("FATHER") ? null : Icon(Symbol.People)));
            }
            commands.Children.Add(TitleScreen.Card("セーブ", "COMMAND11", null));
        }
        commands.Children.Add(TitleScreen.Card("宿を出る", "COMMAND1", leave));

        var room = new Grid { ColumnSpacing = 24, RowSpacing = 18 };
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
        page.Children.Add(room);

        if (inn is not null && party)
        {
            var members = new Grid { ColumnSpacing = CardGap, RowSpacing = CardGap };
            for (int column = 0; column < PartyColumns; column++)
                members.ColumnDefinitions.Add(new ColumnDefinition());

            foreach (var (name, slot) in inn.Members.Select((name, slot) => (name, slot)))
            {
                if (slot % PartyColumns == 0)
                    members.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                string? portrait = slot < inn.MemberPortraits.Length ? inn.MemberPortraits[slot] : null;
                var card = new Viewbox
                {
                    Child = TitleScreen.Card(name, "FATHER", () => openParty(slot),
                        RegistrationScreen.PortraitPicture(portrait, Stretch.UniformToFill)),
                    StretchDirection = StretchDirection.DownOnly,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                Grid.SetColumn(card, slot % PartyColumns);
                Grid.SetRow(card, slot / PartyColumns);
                members.Children.Add(card);
            }
            page.Children.Add(new Border { Height = 1, Background = Edge, Margin = new Thickness(0, 0, 0, 2) });
            page.Children.Add(members);
        }

        void Arrange(double width)
        {
            int preferredColumns = Math.Max(2, (commands.Children.Count + 1) / 2);
            double commandsWidth = preferredColumns * (TitleScreen.CardWidth + CardGap) - CardGap;
            bool beside = hasIllustration && width >= ArtWidth + 24 + commandsWidth;
            // A zero-width column still contributes ColumnSpacing.
            room.ColumnSpacing = beside ? 24 : 0;
            room.ColumnDefinitions[0].Width = beside ? new GridLength(ArtWidth) : new GridLength(1, GridUnitType.Star);
            room.ColumnDefinitions[1].Width = beside ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            Grid.SetColumn(commands, beside ? 1 : 0);
            Grid.SetRow(commands, hasIllustration && !beside ? 1 : 0);
            ArrangeCards(commands, beside ? width - ArtWidth - room.ColumnSpacing : width, preferredColumns);
        }

        page.SizeChanged += (_, args) => Arrange(args.NewSize.Width);
        Arrange(0);
        Children.Add(ScrollPage(Cover(Page(page), width: party ? 1100 : 820, height: double.PositiveInfinity)));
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
