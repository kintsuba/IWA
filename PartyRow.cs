using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IWA;

internal sealed class PartyRow : Grid
{
    private const int Columns = 6;

    internal PartyRow(InnView inn, Action<int>? openMember = null)
    {
        ColumnSpacing = RowSpacing = 14;
        AutomationProperties.SetName(this, "隊列");
        for (int column = 0; column < Columns; column++) ColumnDefinitions.Add(new ColumnDefinition());
        foreach (var (name, slot) in inn.Members.Select((name, slot) => (name, slot)))
        {
            if (slot % Columns == 0) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            string? portrait = slot < inn.MemberPortraits.Length ? inn.MemberPortraits[slot] : null;
            var card = new Viewbox
            {
                Child = TitleScreen.Card(name, "FATHER", openMember is null ? null : () => openMember(slot),
                    RegistrationScreen.PortraitPicture(portrait, Stretch.UniformToFill), displayOnly: openMember is null),
                StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            SetColumn(card, slot % Columns);
            SetRow(card, slot / Columns);
            Children.Add(card);
        }
    }
}
