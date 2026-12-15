using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

using static IWA.LedgerTheme;

namespace IWA;

internal sealed class TitleScreen : Grid
{
    internal LoadingIndicator LastInnLoading { get; } = new();
    private readonly TextBlock _midiNotice = Text("", NoteSize, Muted, role: FontRole.Status);

    public TitleScreen(Action start, Action exit, FrameworkElement footer, string? midiNotice = null)
    {
        var title = new StackPanel { Spacing = 24, HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 16, 0, 16) };
        var logo = ClassicPictures.Picture("TITLE", CompositionStretch.Uniform);
        logo.Height = 104;
        if (ClassicPictures.HasPicture("TITLE"))
            title.Children.Add(logo);
        else
        {
            var heading = Heading("CardWirth REIWA", 42);
            heading.TextAlignment = TextAlignment.Center;
            title.Children.Add(heading);
        }

        var cards = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 19,
            HorizontalAlignment = HorizontalAlignment.Center };
        cards.Children.Add(CardFace.Command("スタート", "COMMAND0", start));
        cards.Children.Add(CardFace.Command("終了", "COMMAND1", exit));
        title.Children.Add(cards);
        title.Children.Add(LastInnLoading);
        _midiNotice.TextAlignment = TextAlignment.Center;
        title.Children.Add(_midiNotice);
        SetMidiNotice(midiNotice);
        title.SizeChanged += (_, e) => cards.Orientation = e.NewSize.Width < 2 * CardFace.DefaultWidth + 19
            ? Orientation.Vertical : Orientation.Horizontal;
        Children.Add(new PageViewport(Cover(Page(title), width: 560, height: double.PositiveInfinity), footer, scroll: true));
    }

    internal void SetMidiNotice(string? notice)
    {
        _midiNotice.Text = notice ?? "";
        _midiNotice.Visibility = notice is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
