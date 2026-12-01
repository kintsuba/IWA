using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace IWA;

internal sealed class BookScreen : Grid
{
    private readonly ListView _roster = new() { MaxHeight = 390 };
    private readonly StackPanel _detail = new() { Spacing = 12 };
    private readonly TextBlock _message = Note("");
    private readonly Button _back = LedgerButton("宿に戻る");
    private readonly Button _new = LedgerButton("新規", primary: true);
    private bool _busy;

    public BookScreen(InnView inn, long? selectedId, Action back, Action<long?> create, Func<AdventurerView, Task> enlist, string? confirmation)
    {
        Background = Ink(52, 39, 28);
        Children.Add(TitleScreen.Picture("MapOfWirth", CompositionStretch.UniformToFill));
        Children.Add(new Grid { Background = new SolidColorBrush(Color.FromArgb(138, 36, 27, 19)) });
        RequestedTheme = ElementTheme.Light;

        var title = Heading("宿帳", 34);
        var heading = Columns(_back, title, _new);
        _back.Click += (_, _) => back();
        _new.Click += (_, _) => create(Selected?.Id);
        _new.IsEnabled = inn.SupportsRoster && !inn.HasCheckpoint;

        var paper = new StackPanel { Spacing = 14 };
        paper.Children.Add(heading);
        paper.Children.Add(Rule());
        if (confirmation is not null)
        {
            var status = Note(confirmation);
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
            paper.Children.Add(status);
        }

        if (inn.SupportsRoster && inn.HasCheckpoint)
            paper.Children.Add(Note("中断中の冒険があります。冒険の再開または終了後に登録や編入ができます。"));

        if (!inn.SupportsRoster)
        {
            paper.Children.Add(Note("宿帳を使うには、CardWirthRE を冒険者登録に対応した版に更新してください。"));
        }
        else if (inn.Adventurers.Length == 0)
        {
            _new.Visibility = Visibility.Collapsed;
            var empty = new StackPanel
            {
                Spacing = 14,
                Margin = new Thickness(0, 46, 0, 46),
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            var text = Heading("まだ待機中の冒険者がいません", 20);
            text.TextAlignment = TextAlignment.Center;
            empty.Children.Add(text);
            var start = LedgerButton("冒険者を登録", primary: true);
            start.IsEnabled = !inn.HasCheckpoint;
            start.HorizontalAlignment = HorizontalAlignment.Center;
            start.Click += (_, _) => create(null);
            empty.Children.Add(start);
            paper.Children.Add(empty);
            start.Loaded += (_, _) => start.Focus(FocusState.Programmatic);
        }
        else
        {
            AutomationProperties.SetName(_roster, "待機中の冒険者");
            var rosterPanel = new StackPanel { Spacing = 8 };
            rosterPanel.Children.Add(Heading("待機中の冒険者", 19));
            rosterPanel.Children.Add(_roster);
            var spread = new Grid { RowSpacing = 18, ColumnSpacing = 24 };
            spread.ColumnDefinitions.Add(new ColumnDefinition());
            spread.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
            spread.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            spread.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            spread.Children.Add(rosterPanel);
            Grid.SetRow(_detail, 1);
            spread.Children.Add(_detail);
            spread.SizeChanged += (_, args) =>
            {
                bool wide = args.NewSize.Width >= 550;
                spread.ColumnDefinitions[1].Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
                Grid.SetColumn(_detail, wide ? 1 : 0);
                Grid.SetRow(_detail, wide ? 0 : 1);
            };
            paper.Children.Add(spread);

            ListViewItem? selected = null;
            foreach (AdventurerView adventurer in inn.Adventurers)
            {
                var thumbnail = RegistrationScreen.PortraitPicture(adventurer.Profile.Portrait);
                thumbnail.Width = 32;
                thumbnail.Height = 38;
                var item = new ListViewItem
                {
                    Tag = adventurer,
                    Content = Columns(thumbnail, Note(adventurer.Name)),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                };
                AutomationProperties.SetName(item, adventurer.Name);
                _roster.Items.Add(item);
                if (adventurer.Id == selectedId) selected = item;
            }

            _roster.SelectionChanged += (_, _) => ShowDetail(inn, enlist);
            _roster.SelectedItem = selected ?? _roster.Items[0];
            _roster.Loaded += (_, _) => _roster.Focus(FocusState.Programmatic);
        }

        AutomationProperties.SetLiveSetting(_message, AutomationLiveSetting.Polite);
        _message.Foreground = Ink(130, 44, 29);
        _message.Visibility = Visibility.Collapsed;
        var leaf = new Border
        {
            Background = Ink(245, 235, 207),
            BorderBrush = Ink(169, 135, 83),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(20),
            Child = paper,
        };
        UIElement pages = leaf;
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, "ClassicTitle", "Book.png")))
        {
            var boundPages = new Grid();
            boundPages.Children.Add(TitleScreen.Picture("Book", CompositionStretch.Fill));
            leaf.Background = new SolidColorBrush(Color.FromArgb(218, 245, 235, 207));
            leaf.BorderThickness = new Thickness(0);
            leaf.Margin = new Thickness(24, 12, 12, 12);
            boundPages.Children.Add(leaf);
            boundPages.SizeChanged += (_, args) =>
                leaf.Margin = new Thickness(Math.Clamp(args.NewSize.Width * 0.08, 16, 60), 12, 12, 12);
            pages = boundPages;
        }
        var cover = new Border
        {
            Background = Ink(84, 57, 37),
            BorderBrush = Ink(58, 40, 28),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(14, 8, 8, 8),
            Margin = new Thickness(14),
            MaxWidth = 820,
            Child = pages,
        };
        Children.Add(new ScrollViewer
        {
            Content = cover,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        });
        var escape = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, args) =>
        {
            args.Handled = true;
            if (!_busy) back();
        };
        KeyboardAccelerators.Add(escape);
    }

    private AdventurerView? Selected => (_roster.SelectedItem as ListViewItem)?.Tag as AdventurerView;

    private void ShowDetail(InnView inn, Func<AdventurerView, Task> enlist)
    {
        _detail.Children.Clear();
        if (Selected is not { } adventurer) return;

        var profile = adventurer.Profile;
        var portrait = RegistrationScreen.PortraitPicture(profile.Portrait);
        portrait.Width = 72;
        portrait.Height = 88;
        var identity = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
        identity.Children.Add(Heading(adventurer.Name, 27));
        identity.Children.Add(Note($"レベル {adventurer.Level}　{profile.Sex}　{profile.Age}"));
        _detail.Children.Add(Columns(portrait, identity));
        _detail.Children.Add(Rule());
        _detail.Children.Add(Note(profile.Aptitude));
        if (profile.Traits.Length > 0) _detail.Children.Add(Note(string.Join("、", profile.Traits)));

        bool full = inn.Members.Length >= 6;
        var button = LedgerButton("編入", primary: true);
        button.IsEnabled = !_busy && !inn.HasCheckpoint && !full;
        button.Click += async (_, _) => await EnlistAsync(button, adventurer, enlist);
        _detail.Children.Add(button);
        if (full && !inn.HasCheckpoint) _detail.Children.Add(Note("隊列は6人でいっぱいです。"));
        _message.Visibility = Visibility.Collapsed;
        _detail.Children.Add(_message);
    }

    private async Task EnlistAsync(Button button, AdventurerView adventurer, Func<AdventurerView, Task> enlist)
    {
        if (_busy) return;

        _busy = true;
        _roster.IsEnabled = _back.IsEnabled = _new.IsEnabled = button.IsEnabled = false;
        _message.Visibility = Visibility.Collapsed;
        try
        {
            await enlist(adventurer);
        }
        catch (Exception error)
        {
            _message.Text = $"編入できませんでした。{error.Message}";
            _message.Visibility = Visibility.Visible;
        }
        finally
        {
            _busy = false;
            _roster.IsEnabled = _back.IsEnabled = _new.IsEnabled = button.IsEnabled = true;
        }
    }

    private static Grid Columns(FrameworkElement first, FrameworkElement body, FrameworkElement? last = null)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(first);
        grid.Children.Add(body);
        Grid.SetColumn(body, 1);
        if (last is not null)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(last, 2);
            grid.Children.Add(last);
        }
        return grid;
    }

    private sealed class HandButton : Button
    {
        public HandButton() => ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
    }

    private static Button LedgerButton(string label, bool primary = false) => new HandButton
    {
        Content = label,
        MinHeight = 36,
        VerticalAlignment = VerticalAlignment.Center,
        Background = primary ? Ink(75, 83, 53) : Ink(238, 224, 191),
        Foreground = primary ? Ink(255, 249, 232) : Ink(52, 40, 28),
        BorderBrush = primary ? Ink(63, 71, 43) : Ink(172, 148, 106),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(3),
        Padding = new Thickness(12, 5, 12, 5),
        UseSystemFocusVisuals = true,
    };

    private static Border Rule() => new() { Height = 1, Background = Ink(206, 184, 137) };

    private static TextBlock Heading(string text, double size)
    {
        var heading = Note(text);
        heading.FontSize = size;
        heading.FontFamily = new FontFamily("Yu Mincho");
        heading.FontWeight = FontWeights.SemiBold;
        return heading;
    }

    private static TextBlock Note(string text) => new()
    {
        Text = text,
        Foreground = Ink(52, 40, 28),
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static SolidColorBrush Ink(byte red, byte green, byte blue) =>
        new(Color.FromArgb(255, red, green, blue));
}
