using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class InnAlbumScreen : Grid
{
    internal InnAlbumScreen(AlbumEntry[] entries, Action back)
    {
        var bar = NavigationHeader(CompactIconButton(Symbol.Back, "宿へ戻る", back), Heading("アルバム", PageTitleSize), spacing: 10);
        var layout = new Grid { RowSpacing = 10 };
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition());
        layout.Children.Add(IndexHeader(bar));
        if (entries.Length == 0)
        {
            var empty = Text("まだ記録された冒険者はいません。", BodySize, Muted, role: FontRole.Status);
            empty.VerticalAlignment = VerticalAlignment.Center;
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.TextAlignment = TextAlignment.Center;
            empty.Margin = new Thickness(16);
            Grid.SetRow(empty, 1);
            layout.Children.Add(empty);
        }
        else
        {
            var records = new ListView();
            StyleList(records);
            records.ItemContainerStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            AutomationProperties.SetName(records, "記録された冒険者");
            records.ItemsSource = entries.Reverse().Select(entry => new ListViewItem
            {
                Tag = entry,
                Content = Text($"{entry.Name}　Lv. {entry.Level}", BodySize, role: FontRole.ListItem)
            }).ToArray();
            var detail = new ScrollViewer
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            const double gutter = 16;
            var spread = new Grid { ColumnSpacing = gutter, Padding = new Thickness(16, 4, 16, 12) };
            spread.ColumnDefinitions.Add(new ColumnDefinition());
            spread.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            spread.RowDefinitions.Add(new RowDefinition());
            spread.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0) });
            spread.Children.Add(records);
            spread.Children.Add(detail);
            void Layout(double width)
            {
                double contentWidth = ResponsiveLayout.Width(this, Math.Max(0, width - spread.Padding.Left - spread.Padding.Right));
                double listMinimum = Math.Max(220, ResponsiveLayout.TextWidth(FontRole.ListItem, 16) * 12);
                double detailMinimum = Math.Max(320, ResponsiveLayout.TextWidth(FontRole.Body, 16) * 18);
                bool narrow = !ResponsiveLayout.CanSplit(this, contentWidth, listMinimum, detailMinimum, gutter);
                // Keep the split threshold independent of the current layout's gap. A zero-width
                // second column still reserves ColumnSpacing, so remove the gap when stacked.
                spread.ColumnSpacing = narrow ? 0 : gutter;
                double usable = contentWidth - gutter;
                spread.ColumnDefinitions[0].Width = narrow ? new GridLength(1, GridUnitType.Star)
                    : new GridLength(Math.Clamp(usable / 3, listMinimum, Math.Max(listMinimum, usable - detailMinimum)));
                spread.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
                double rowHeight = Math.Max(50, UiFonts.Size(FontRole.ListItem,19)*1.65);
                double listHeight = Math.Max(rowHeight, Math.Min(entries.Length*rowHeight, Math.Max(rowHeight,spread.ActualHeight*.36)));
                spread.RowDefinitions[0].Height = narrow ? new GridLength(listHeight+4) : new GridLength(1, GridUnitType.Star);
                spread.RowDefinitions[1].Height = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
                spread.RowSpacing = narrow ? 10 : 0;
                Grid.SetColumn(detail, narrow ? 0 : 1);
                Grid.SetRow(detail, narrow ? 1 : 0);
            }
            spread.SizeChanged += (_, args) => Layout(args.NewSize.Width);
            records.SelectionChanged += (_, _) =>
            {
                if ((records.SelectedItem as ListViewItem)?.Tag is AlbumEntry entry)
                {
                    detail.Content = Detail(entry);
                    detail.ChangeView(null, 0, null, disableAnimation: true);
                }
            };
            records.SelectedIndex = 0;
            Grid.SetRow(spread, 1);
            layout.Children.Add(spread);
        }
        Children.Add(IndexPage(layout));
    }

    private static StackPanel Detail(AlbumEntry entry)
    {
        var portrait = RegistrationScreen.PortraitPicture(entry.Profile?.Portrait ?? entry.SourcePortrait);
        portrait.Width = 94;
        portrait.Height = 108;
        var identity = new StackPanel
        {
            Spacing = 4, VerticalAlignment = VerticalAlignment.Center,
            Children = { Heading(entry.Name, 23), Text($"Lv. {entry.Level}", BodySize, AccentText) }
        };
        if (entry.Profile is { } profile)
            identity.Children.Add(Text($"{profile.Sex}　{profile.Age}　{profile.Aptitude}{(profile.Race is { } race ? $"　{race}" : "")}", NoteSize, Muted));
        var summary = new Grid { ColumnSpacing = 14 };
        summary.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        summary.ColumnDefinitions.Add(new ColumnDefinition());
        summary.Children.Add(portrait);
        summary.Children.Add(identity);
        Grid.SetColumn(identity, 1);
        var facts = new StackPanel { Spacing = 8, Children = { summary, Heading("称号", BodySize) } };
        foreach (string title in entry.Coupons.Keys.Where(name => !name.StartsWith('＠') && !name.StartsWith('＿')))
            facts.Children.Add(Text(title, 16, Ink, role: FontRole.Body));
        if (facts.Children.Count == 2) facts.Children.Add(Text("称号はありません。", NoteSize, Muted));
        return facts;
    }
}