using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class InnScreen : Grid
{
    public InnScreen(InnView? inn, Action openBook, Action<int> openParty, Action leave)
    {
        SetBackdrop(this);
        bool party = inn?.Members.Length > 0;
        const double width = 702;
        var scene = new Canvas { Width = width, Height = party ? 426 : 282 };
        void Place(FrameworkElement element, double x, double y, double width, double height)
        {
            element.Width = width;
            element.Height = height;
            Canvas.SetLeft(element, x);
            Canvas.SetTop(element, y);
            scene.Children.Add(element);
        }
        bool hasIllustration = TitleScreen.HasPicture("AdventurersInn");
        if (hasIllustration)
        {
            var art = new Border
            {
                Child = TitleScreen.Picture("AdventurersInn", CompositionStretch.Uniform),
                Background = Brush(0x3E2B2E), BorderBrush = Edge, BorderThickness = new Thickness(2),
                Padding = new Thickness(4)
            };
            Place(WithShadow(art, blur: 10, depth: 4), 0, 76, 248, 164);
        }
        var heading = Heading(inn?.Name ?? "冒険者の宿");
        heading.TextTrimming = TextTrimming.CharacterEllipsis;
        heading.TextWrapping = TextWrapping.NoWrap;
        Place(heading, 0, 0, width, 47);
        var commands = new List<(string Label, string Image, Action? Run)>();
        commands.Add(("宿帳を開く", "COMMAND2", openBook));
        if (inn is not null)
        {
            commands.Add(("アルバム", "COMMAND3", null));
            commands.Add(("冒険の再開", "COMMAND4", null));
            if (party)
            {
                commands.Add(("仲間を外す", "COMMAND10", null));
                commands.Add(("貼紙を見る", "COMMAND6", null));
            }
            commands.Add(("カード置場", "COMMAND5", null));
            if (party)
            {
                commands.Add(("荷物袋", "COMMAND7", null));
                commands.Add(("パーティ情報", "FATHER", () => openParty(-1)));
            }
            commands.Add(("セーブ", "COMMAND11", null));
        }
        if (party) commands.Add(("冒険の中断", "COMMAND9", null));
        else commands.Add(("宿を出る", "COMMAND1", leave));

        int columns = (commands.Count + 1) / 2;
        if (commands.Count == 2) columns = 2;
        double commandCenter = hasIllustration ? (248 + width) / 2 : width / 2;
        for (int i = 0; i < commands.Count; i++)
        {
            var command = commands[i];
            var card = TitleScreen.Card(command.Label, command.Image, command.Run, 1);
            Place(card, commandCenter - (columns * 91 - 7) / 2 + i % columns * 91,
                (commands.Count == 2 ? 105 : 52) + i / columns * 117, 84, 110);
        }
        if (inn is not null)
        {
            var divider = new Border { Background = Edge };
            if (party) Place(divider, 0, 286, width, 1);
            for (int i = 0; i < inn.Members.Length; i++)
            {
                int slot = i;
                string? portrait = i < inn.MemberPortraits.Length ? inn.MemberPortraits[i] : null;
                var portraitArt = portrait is null ? null : RegistrationScreen.PortraitPicture(portrait);
                var card = TitleScreen.Card(inn.Members[i], "FATHER", () => openParty(slot), 1.1, portraitArt);
                Place(card, (width - (inn.Members.Length * 104 - 11)) / 2 + i * 104, 298, 93, 128);
            }
        }
        Children.Add(new Viewbox { Child = Cover(Page(scene)), Stretch = Stretch.Uniform, MaxWidth = 850, MaxHeight = 590 });
    }
}
