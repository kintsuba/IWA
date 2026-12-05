using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

using static IWA.LedgerTheme;

namespace IWA;

internal sealed class BookScreen : Grid
{
    private readonly ListView _roster = new();
    private readonly ScrollViewer _detail = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly TextBlock _message = Text("", 17, Muted, role: FontRole.Status);
    private readonly Button _back = Button("戻る");
    private readonly Button _new = Button("新規登録");
    private bool _busy;

    public BookScreen(InnView inn, long? selectedId, Action back, Action<long?> create, Func<AdventurerView, Task> enlist,
        string? confirmation, FrameworkElement statusBar)
    {
        SetBackdrop(this);
        StyleList(_roster);

        bool hasEntries = inn.SupportsRoster && inn.Adventurers.Length > 0;
        var index = new Grid { RowSpacing = 14 };
        index.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        index.RowDefinitions.Add(new RowDefinition());
        index.Children.Add(Heading("宿帳"));

        var spread = new Grid();
        spread.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.24, GridUnitType.Star) });
        spread.ColumnDefinitions.Add(new ColumnDefinition());
        spread.RowDefinitions.Add(new RowDefinition());
        spread.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0) });
        spread.Children.Add(Page(index));
        var detailPage = Page(_detail, right: true);
        if (hasEntries) spread.Children.Add(detailPage);
        Grid.SetColumn(detailPage, 1);

        var actions = new Grid { ColumnSpacing = 8 };
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition());
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.Children.Add(_back);
        var footer = new StackPanel { Spacing = 6 };
        footer.Children.Add(_message);
        footer.Children.Add(actions);
        var book = new Grid();
        book.RowDefinitions.Add(new RowDefinition());
        book.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        book.Children.Add(spread);
        var bookFooter = Footer(footer);
        book.Children.Add(bookFooter);
        Grid.SetRow(bookFooter, 1);
        var cover = hasEntries ? Cover(book, height: 690) : Cover(book, width: 750, height: double.PositiveInfinity);
        Children.Add(new PageViewport(cover, statusBar, scroll: !hasEntries));
        if (!hasEntries) book.RowDefinitions[0].Height = GridLength.Auto;

        double indexWeight = Math.Max(1, Math.Max(UiFonts.Size(FontRole.Heading, 1),
            Math.Max(UiFonts.Size(FontRole.RosterName, 1), UiFonts.Size(FontRole.ListDetail, 1))));
        void ArrangeDetails(double width)
        {
            bool stacked = hasEntries && width < 660;
            detailPage.SetGutter(stacked);
            spread.ColumnDefinitions[1].Width = stacked || !hasEntries ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            spread.RowDefinitions[0].Height = stacked || !hasEntries ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
            spread.RowDefinitions[1].Height = stacked ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            _roster.MaxHeight = stacked ? Math.Clamp(spread.ActualHeight * 0.28 * indexWeight, 64, 170) : double.PositiveInfinity;
            Grid.SetColumn(detailPage, stacked ? 0 : 1);
            Grid.SetRow(detailPage, stacked ? 1 : 0);
        }
        spread.SizeChanged += (_, e) => ArrangeDetails(e.NewSize.Width);

        _back.Click += (_, _) => back();
        _new.Click += (_, _) => create(Selected?.Id);
        _new.IsEnabled = inn.SupportsRoster && !inn.HasCheckpoint;
        if (inn.SupportsRoster)
        {
            actions.Children.Add(_new);
            Grid.SetColumn(_new, 3);
        }

        string? status = !inn.SupportsRoster ? "宿帳を使うには、CardWirthRE を冒険者登録に対応した版に更新してください。" :
            inn.HasCheckpoint ? "中断中の冒険があります。帰宿後に登録や編入ができます。" :
            inn.Adventurers.Length > 0 && inn.Members.Length >= 6 ? "隊列は6人でいっぱいです。" : null;
        _message.Text = string.Join("　", new[] { confirmation, status }.Where(x => !string.IsNullOrEmpty(x)));
        AutomationProperties.SetLiveSetting(_message, AutomationLiveSetting.Polite);
        _message.Visibility = _message.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (!hasEntries)
        {
            var empty = Text("待機中の冒険者はいません。", 18, Muted, role: FontRole.Status);
            empty.Margin = new Thickness(0, 0, 0, 18);
            empty.VerticalAlignment = VerticalAlignment.Top;
            index.Children.Add(empty);
            Grid.SetRow(empty, 1);
            var firstAction = _new.IsEnabled ? _new : _back;
            Loaded += (_, _) => firstAction.Focus(FocusState.Programmatic);
        }
        else
        {
            AutomationProperties.SetName(_roster, "待機中の冒険者");
            var result = new Grid();
            result.Children.Add(_roster);
            var noMatches = Text("一致する冒険者がいません。", 17, Muted, role: FontRole.Status);
            AutomationProperties.SetLiveSetting(noMatches, AutomationLiveSetting.Polite);
            result.Children.Add(noMatches);
            index.RowDefinitions.Insert(1, new RowDefinition { Height = GridLength.Auto });
            index.Children.Add(result);
            Grid.SetRow(result, 2);

            var search = new TextBox { PlaceholderText = "冒険者名で検索", MinWidth = 0 };
            StyleEntry(search, 16);
            AutomationProperties.SetName(search, "冒険者名で検索");
            var levelOptions = inn.Adventurers.Select(adventurer => adventurer.Level).Distinct().Order().ToArray();
            var levelFilter = Menu("レベルで絞り込み", ["すべてのレベル", .. levelOptions.Select(level => $"レベル {level}")]);
            var sort = Menu("宿帳の並べ替え", ["登録順", "名前順", "レベルが低い順", "レベルが高い順"]);
            var filters = new Grid { ColumnSpacing = 7 };
            filters.ColumnDefinitions.Add(new ColumnDefinition());
            filters.ColumnDefinitions.Add(new ColumnDefinition());
            filters.Children.Add(levelFilter);
            filters.Children.Add(sort);
            Grid.SetColumn(sort, 1);
            var toolbar = new StackPanel { Spacing = 7, Children = { search, filters } };
            index.Children.Add(toolbar);
            Grid.SetRow(toolbar, 1);

            var join = Button("編入", primary: true);
            bool canEnlist = !inn.HasCheckpoint && inn.Members.Length < 6;
            join.Click += async (_, _) =>
            {
                if (Selected is not { } adventurer) return;
                search.IsEnabled = levelFilter.IsEnabled = sort.IsEnabled = false;
                try { await EnlistAsync(join, adventurer, enlist); }
                finally { search.IsEnabled = levelFilter.IsEnabled = sort.IsEnabled = true; }
            };
            actions.Children.Add(join);
            Grid.SetColumn(join, 2);

            var entries = inn.Adventurers.ToDictionary(adventurer => adventurer.Id, adventurer =>
            {
                var thumbnail = RegistrationScreen.PortraitPicture(adventurer.Profile.Portrait);
                thumbnail.Width = 40;
                thumbnail.Height = 46;
                var name = Text(adventurer.Name, 21, display: true, role: FontRole.RosterName);
                name.TextWrapping = TextWrapping.NoWrap;
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                var row = Columns(thumbnail, name);
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var level = Text($"Lv. {adventurer.Level}", 17, Muted, role: FontRole.ListDetail);
                level.TextWrapping = TextWrapping.NoWrap;
                row.Children.Add(level);
                Grid.SetColumn(level, 2);
                var item = new ListViewItem
                {
                    Tag = adventurer,
                    Content = row,
                    MinHeight = 64,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                };
                AutomationProperties.SetName(item, adventurer.Name);
                AutomationProperties.SetAutomationId(item, $"roster-adventurer-{adventurer.Id}");
                return item;
            });

            void RefreshRoster(long? preferred)
            {
                string query = search.Text.Trim();
                IEnumerable<AdventurerView> matches = inn.Adventurers;
                if (query.Length > 0)
                    matches = matches.Where(adventurer => adventurer.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase));
                if (levelFilter.SelectedIndex > 0)
                {
                    int wanted = levelOptions[levelFilter.SelectedIndex - 1];
                    matches = matches.Where(adventurer => adventurer.Level == wanted);
                }
                matches = sort.SelectedIndex switch
                {
                    1 => matches.OrderBy(adventurer => adventurer.Name, StringComparer.CurrentCulture),
                    2 => matches.OrderBy(adventurer => adventurer.Level),
                    3 => matches.OrderByDescending(adventurer => adventurer.Level),
                    _ => matches
                };
                _roster.Items.Clear();
                foreach (var adventurer in matches)
                    _roster.Items.Add(entries[adventurer.Id]);
                noMatches.Visibility = _roster.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                var selection = preferred is long id && entries.TryGetValue(id, out var item) && _roster.Items.Contains(item)
                    ? item : _roster.Items.FirstOrDefault();
                _roster.SelectedItem = selection;
                if (selection is not null) _roster.ScrollIntoView(selection);
            }

            _roster.SelectionChanged += (_, _) =>
            {
                join.IsEnabled = canEnlist && !_busy && Selected is not null;
                ShowDetail();
            };
            search.TextChanged += (_, _) => RefreshRoster(Selected?.Id);
            levelFilter.SelectionChanged += (_, _) => RefreshRoster(Selected?.Id);
            sort.SelectionChanged += (_, _) => RefreshRoster(Selected?.Id);
            RefreshRoster(selectedId);
            _roster.Loaded += (_, _) => _roster.Focus(FocusState.Programmatic);
        }

        var escape = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, args) =>
        {
            args.Handled = true;
            if (!_busy) back();
        };
        KeyboardAcceleratorPlacementMode = Microsoft.UI.Xaml.Input.KeyboardAcceleratorPlacementMode.Hidden;
        KeyboardAccelerators.Add(escape);
    }

    private AdventurerView? Selected => (_roster.SelectedItem as ListViewItem)?.Tag as AdventurerView;

    private static ComboBox Menu(string name, string[] options)
    {
        var menu = new ComboBox { ItemsSource = options, SelectedIndex = 0, MinWidth = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch };
        StylePaperComboBox(menu);
        AutomationProperties.SetName(menu, name);
        return menu;
    }

    private void ShowDetail()
    {
        if (Selected is not { } adventurer)
        {
            _detail.Content = null;
            return;
        }

        var profile = adventurer.Profile;
        var portrait = RegistrationScreen.PortraitPicture(profile.Portrait);
        portrait.Width = 98;
        portrait.Height = 110;
        _detail.Content = ProfileCard(Text(adventurer.Name, 28, display: true, role: FontRole.ProfileName), portrait,
            Text($"レベル {adventurer.Level}　・　{profile.Sex}　・　{profile.Age}", 17, Muted, role: FontRole.ProfileDetail),
            Text(profile.Aptitude, 21, AccentText, display: true, role: FontRole.ProfileAptitude),
            Text(profile.Traits.Length == 0 ? "なし" : string.Join("、", profile.Traits), 18, role: FontRole.ProfileDetail));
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

    private static Grid Columns(FrameworkElement first, FrameworkElement body)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(first);
        grid.Children.Add(body);
        Grid.SetColumn(body, 1);
        return grid;
    }
}
