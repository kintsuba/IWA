using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace IWA;

internal sealed class InnScreen : Grid
{
    public InnScreen(InnView? inn, Action openBook, Action<int> openParty, Action leave)
    {
        Background = new SolidColorBrush(Color.FromArgb(255, 60, 50, 43));
        Children.Add(TitleScreen.Picture("MapOfWirth", CompositionStretch.UniformToFill));
        var scene = new Canvas { Width = 632, Height = 420 };
        void Place(FrameworkElement element, double x, double y, double width, double height)
        {
            element.Width = width;
            element.Height = height;
            Canvas.SetLeft(element, x);
            Canvas.SetTop(element, y);
            scene.Children.Add(element);
        }
        Place(TitleScreen.Picture("AdventurersInn", CompositionStretch.Fill), 116, 15, 400, 260);
        var commands = new List<(string Label, string Image, Action? Run)>();
        commands.Add(("宿帳を開く", "COMMAND2", openBook));
        bool party = inn?.Members.Length > 0;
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
        for (int i = 0; i < commands.Count; i++)
        {
            var command = commands[i];
            var card = TitleScreen.Card(command.Label, command.Image, command.Run, 1);
            Place(card, (632 - (columns * 85 - 5)) / 2 + i % columns * 85,
                (commands.Count == 2 ? 88 : 27) + i / columns * 115, 80, 110);
        }
        if (inn is not null)
        {
            for (int i = 0; i < inn.Members.Length; i++)
            {
                int slot = i;
                string? portrait = i < inn.MemberPortraits.Length ? inn.MemberPortraits[i] : null;
                var art = portrait is null ? null : RegistrationScreen.PortraitPicture(portrait);
                var card = TitleScreen.Card(inn.Members[i], "FATHER", () => openParty(slot), 1.16, art);
                Place(card, 10 + i * 104, 286, 93, 128);
            }
        }
        Children.Add(new Viewbox { Child = scene, Stretch = Stretch.Uniform, MaxWidth = 790, MaxHeight = 525 });
    }
}
