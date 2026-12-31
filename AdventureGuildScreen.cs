using System.Net.Http;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Windows.System;
using static IWA.LedgerTheme;

namespace IWA;

/// <summary>A native, read-only view of the Adventurer's GUILD listing.</summary>
internal sealed class AdventureGuildScreen : Grid
{
    private readonly ListView _results = new();
    private readonly Button _refresh = CompactIconButton(Symbol.Refresh, "一覧を更新");
    private GuildSearch? _pendingQuery;
    private readonly TextBlock _status = Text("", 15, Muted, role: FontRole.Status);
    private readonly TextBlock _noticeHeading = Wrap("", 19, prominent: true);
    private readonly TextBlock _noticeBody = Wrap("", 15);
    private readonly Button _retry = Button("再試行", ButtonRole.Primary);
    private readonly ScrollViewer _resultNotice = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed
    };
    private (GuildSearch Query, bool Refresh)? _failedSearch;
    private readonly Grid _workHeader = new() { ColumnSpacing = 12, Visibility = Visibility.Collapsed };
    private readonly ScrollViewer _detail = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Button _returnToList = Button("一覧に戻る", ButtonRole.Subtle);
    private readonly Grid _spread = new() { ColumnSpacing = 8 };
    private Border? _listPage;
    private FrameworkElement? _pagination;
    private Border? _detailPage;
    private bool _reading;
    private bool _compact;
    private readonly Action _back;
    private CancellationTokenSource? _pending;

    internal AdventureGuildScreen(Action back, FrameworkElement statusBar)
    {
        _back = back;
        AutomationProperties.SetName(this, "冒険者のギルド");
        AutomationProperties.SetName(_results, "ギルドのシナリオ");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        AutomationProperties.SetHeadingLevel(_noticeHeading, AutomationHeadingLevel.Level2);
        AutomationProperties.SetAutomationId(_noticeHeading, "GuildResultNotice");
        AutomationProperties.SetAutomationId(_noticeBody, "GuildResultReason");
        AutomationProperties.SetAutomationId(_retry, "GuildRetry");
        AutomationProperties.SetLiveSetting(_noticeHeading, AutomationLiveSetting.Polite);
        _retry.HorizontalAlignment = HorizontalAlignment.Center;
        _retry.Click += async (_, _) =>
        {
            if (_pending is null && _failedSearch is { } failed)
                await LoadAsync(failed.Query, refresh: failed.Refresh);
        };
        StyleList(_results);
        _results.ItemContainerStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        _results.ItemTemplate = (DataTemplate)XamlReader.Load("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ContentPresenter HorizontalContentAlignment="Stretch"/>
            </DataTemplate>
            """);
        _results.ContainerContentChanging += (_, args) =>
        {
            if (args.InRecycleQueue || args.Item is not GuildEntry listing) return;
            ((ContentPresenter)args.ItemContainer.ContentTemplateRoot).Content = BuildResult(listing);
            AutomationProperties.SetName(args.ItemContainer, listing.Title);
        };
        _results.SelectionChanged += (_, _) => ShowSelectedEntry();
        _results.ItemClick += (_, args) =>
        {
            _results.SelectedItem = args.ClickedItem;
            OpenSelectedEntry();
        };
        _results.IsItemClickEnabled = true;
        _results.KeyDown += (_, args) =>
        {
            if (args.Key != VirtualKey.Enter) return;
            args.Handled = true;
            OpenSelectedEntry();
        };
        _returnToList.HorizontalAlignment = HorizontalAlignment.Left;
        _returnToList.Click += (_, _) => ReturnToList();
        _spread.ColumnDefinitions.Add(new() { Width = new GridLength(0.9, GridUnitType.Star) });
        _spread.ColumnDefinitions.Add(new());

        var list = new Grid { RowSpacing = 6 };
        list.RowDefinitions.Add(new() { Height = GridLength.Auto });
        list.RowDefinitions.Add(new());
        list.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var caption = Text("検索結果", 15, AccentText, display: true, role: FontRole.Status);
        AutomationProperties.SetHelpText(_refresh, "表示中の検索結果を読み直す");
        _refresh.IsEnabled = false;
        _refresh.Click += async (_, _) =>
        {
            if (_pending is null && _activeQuery is { } query && _activePage is { } page)
                await LoadAsync(query with { Page = page.Page }, refresh: true);
        };
        Put(list, Stack(5, BuildSearch(), Row(caption, _status, _refresh)), 0);
        var resultArea = new Grid { RowSpacing = 6 };
        resultArea.RowDefinitions.Add(new() { Height = GridLength.Auto });
        resultArea.RowDefinitions.Add(new());
        var notice = Stack(10, _noticeHeading, _noticeBody, _retry);
        notice.MaxWidth = 380;
        notice.Margin = new Thickness(10, 14, 10, 14);
        notice.HorizontalAlignment = HorizontalAlignment.Center;
        _noticeHeading.TextAlignment = _noticeBody.TextAlignment = TextAlignment.Center;
        _resultNotice.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        _resultNotice.VerticalContentAlignment = VerticalAlignment.Center;
        _resultNotice.Content = notice;
        Put(resultArea, _results, 1);
        Put(resultArea, _resultNotice, 1);
        Put(list, resultArea, 1);
        _pagination = BuildPagination();
        Put(list, _pagination, 2);
        _listPage = new Border { Child = list, Padding = new Thickness(16, 12, 16, 12) };
        var detail = new Grid { RowSpacing = 6 };
        detail.RowDefinitions.Add(new() { Height = GridLength.Auto });
        detail.RowDefinitions.Add(new());
        detail.RowDefinitions.Insert(1, new() { Height = GridLength.Auto });
        _workHeader.ColumnDefinitions.Add(new());
        _workHeader.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Put(detail, _returnToList, 0);
        Put(detail, _workHeader, 1);
        Put(detail, _detail, 2);
        ShowDetailPlaceholder();
        _detailPage = new Border { Child = detail, Padding = new Thickness(12, 10, 12, 10), BorderBrush = Edge };
        Put(_spread, _listPage, 0);
        Put(_spread, _detailPage, 0, 1);
        _spread.SizeChanged += (_, _) => Arrange();

        var backButton = CompactIconButton(Symbol.Back, "宿へ戻る", _back);
        var originalSite = Button("公式サイト ↗", ButtonRole.Subtle,
            () => OpenLink(new Uri("https://cardwirth.net/AdvGuild/")));
        var board = new Grid();
        board.RowDefinitions.Add(new() { Height = GridLength.Auto });
        board.RowDefinitions.Add(new());
        AutomationProperties.SetName(originalSite, "ギルドの公式サイトを開く");
        var title = Heading("冒険者のギルド", PageTitleSize);
        Put(board, IndexHeader(NavigationHeader(backButton, title, originalSite)), 0);
        Put(board, _spread, 1);
        Children.Add(new PageViewport(IndexPage(board), statusBar));

        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += (_, args) =>
        {
            args.Handled = true;
            if (_compact && _reading) ReturnToList();
            else _back();
        };
        KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        KeyboardAccelerators.Add(escape);
        Loaded += async (_, _) =>
        {
            if (_loaded) return;
            _loaded = true;
            await SearchAsync();
        };
        Unloaded += (_, _) => { _pending?.Cancel(); _details.Cancel(); };
    }

    private void Arrange()
    {
        if (_listPage is null || _detailPage is null) return;
        bool wasCompact = _compact;
        double listMinimum = Math.Max(350, ResponsiveLayout.TextWidth(FontRole.Input,16)*21);
        double detailMinimum = Math.Max(340, ResponsiveLayout.TextWidth(FontRole.Body,16)*20);
        _compact = !ResponsiveLayout.CanSplit(this, _spread.ActualWidth, listMinimum, detailMinimum, _spread.ColumnSpacing);
        if (!wasCompact && _compact && XamlRoot is { } root)
        {
            var focus = FocusManager.GetFocusedElement(root) as DependencyObject;
            if (focus is not null && PadNavigation.Within(focus, _detailPage)) _reading = true;
            else if (focus is not null && PadNavigation.Within(focus, _listPage)) _reading = false;
        }
        _spread.ColumnDefinitions[0].Width = _compact ? new GridLength(1, GridUnitType.Star)
            : new GridLength(Math.Clamp(_spread.ActualWidth*.46, listMinimum, Math.Max(listMinimum,1100)));
        _spread.ColumnDefinitions[1].Width = _compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        SetColumn(_detailPage, _compact ? 0 : 1);
        _detailPage.BorderThickness = _compact ? new Thickness(0) : new Thickness(1, 0, 0, 0);
        _listPage.Visibility = _compact && _reading ? Visibility.Collapsed : Visibility.Visible;
        _detailPage.Visibility = !_compact || _reading ? Visibility.Visible : Visibility.Collapsed;
        _returnToList.Visibility = _compact ? Visibility.Visible : Visibility.Collapsed;
        if (_options is not null)
            _options.MaxHeight = Math.Clamp(_spread.ActualHeight * .40, 72, 270);
        // Selection can change while the detail pane is hidden in compact mode.
        // On returning to two panes, display the selected entry rather than the previous detail.
        if (wasCompact && !_compact) ShowSelectedEntry();
    }

    private void ReturnToList()
    {
        _reading = false;
        Arrange();
        _results.Focus(FocusState.Programmatic);
    }

    private void OpenSelectedEntry()
    {
        if (_results.SelectedItem is not GuildEntry) return;
        _reading = true;
        Arrange();
        if (_compact)
        {
            _returnToList.Focus(FocusState.Programmatic);
            if (_results.SelectedItem is GuildEntry entry) LoadDetail(entry);
        }
    }

    private static TextBlock Wrap(string value, double size, bool prominent = false)
    {
        var text = Text(value, size, prominent ? Ink : Muted, display: prominent, role: prominent ? FontRole.Heading : FontRole.ListDetail);
        text.TextWrapping = TextWrapping.Wrap;
        return text;
    }

    private async void OpenLink(Uri? url)
    {
        if (url?.Scheme is not ("https" or "http")) return;
        try
        {
            if (!await Launcher.LaunchUriAsync(url)) NotificationHost.Report(this, "ブラウザーを開けませんでした。", InfoBarSeverity.Error);
        }
        catch (Exception) { NotificationHost.Report(this, "ブラウザーを開けませんでした。", InfoBarSeverity.Error); }
    }

    private readonly CenteredEntry _title = new() { PlaceholderText = "作品名", MaxLength = 120 };
    private readonly CenteredEntry _author = new() { PlaceholderText = "作者名", MaxLength = 120 };
    private readonly ComboBox _join = new();
    private readonly ComboBox _duration = new();
    private readonly ComboBox _level = new();
    private readonly ComboBox _sort = new();
    private readonly ComboBox _pageSize = new();
    private readonly Button _search = Button("検索", ButtonRole.Primary);
    private readonly Button _previous = Button("前へ", ButtonRole.Standard);
    private readonly Button _next = Button("次へ", ButtonRole.Standard);

    private FrameworkElement BuildSearch()
    {
        StyleEntry(_title, 16);
        StyleEntry(_author, 16);
        FormSizing.Entry(_title,"長いシナリオの作品名で検索する");
        FormSizing.Entry(_author,"サークル名や作者名で検索");
        foreach (var entry in new[] { _tags, _excludedTags, _keywords })
        { StyleEntry(entry, 16); FormSizing.Entry(entry,"複数のタグや紹介文のキーワード"); }
        AutomationProperties.SetName(_tags, "含めるタグ");
        AutomationProperties.SetName(_excludedTags, "除外するタグ");
        AutomationProperties.SetName(_keywords, "紹介文のキーワード");
        Options(_join, "すべて", "いずれか");
        Options(_keywordJoin, "すべて", "いずれか");
        Options(_duration, "指定なし", "不定", "10分以下", "30分程度", "1時間未満", "1時間以上");
        Options(_level, ["指定なし", "レベルなし", ..Enumerable.Range(1, 9).Select(n => $"Lv {n}〜"), "Lv 10"]);
        Options(_sort, "新しい順", "古い順");
        _pageSize.ItemsSource = new[] { 10, 20, 30 };
        _pageSize.SelectedIndex = 0;
        AutomationProperties.SetName(_title, "ギルドの作品名");
        AutomationProperties.SetName(_author, "ギルドの作者名");
        var fields = new Grid { ColumnSpacing = 8 };
        fields.ColumnDefinitions.Add(new() { MaxWidth=_title.MaxWidth });
        fields.ColumnDefinitions.Add(new() { MaxWidth=_author.MaxWidth });
        fields.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Put(fields, _title, 0);
        Put(fields, _author, 0, 1);
        Put(fields, _search, 0, 2);
        _search.Click += async (_, _) => await SearchAsync();
        foreach (var field in new[] { _title, _author, _tags, _excludedTags, _keywords }) field.KeyDown += async (_, args) =>
        {
            if (args.Key != VirtualKey.Enter) return;
            args.Handled = true;
            await SearchAsync();
        };

        var detail = new StackPanel { Spacing = 6 };
        detail.Children.Add(_excludedTags);
        detail.Children.Add(Pair(_tags, Choice(_join, "タグの一致")));
        detail.Children.Add(Pair(_keywords, Choice(_keywordJoin, "紹介文の一致")));
        detail.Children.Add(Pair(Choice(_duration, "所要時間"), Choice(_level, "対象レベル")));
        detail.Children.Add(Pair(Choice(_sort, "並び順"), Choice(_pageSize, "表示件数")));
        var apply = Button("条件で検索", ButtonRole.Primary);
        apply.Click += async (_, _) => await SearchAsync();
        detail.Children.Add(Row(_hideBroken, new Grid(), apply));
        _options = new ScrollViewer
        {
            MaxHeight = 270, Content = detail, Visibility = Visibility.Collapsed,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        _optionsButton.HorizontalAlignment = HorizontalAlignment.Left;
        _optionsButton.Click += (_, _) => ShowOptions(_options.Visibility != Visibility.Visible);
        ShowOptions(false);
        return Stack(4, fields, _optionsButton, _options);
    }

    private void ShowOptions(bool open)
    {
        if (_options is null) return;
        _options.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        _optionsButton.Content = open ? "詳しい条件 ▴" : "詳しい条件 ▾";
        AutomationProperties.SetName(_optionsButton, "詳しい条件");
        AutomationProperties.SetHelpText(_optionsButton, open ? "条件を閉じる" : "条件を開く");
    }

    private static void Options(ComboBox combo, params string[] options)
    {
        combo.ItemsSource = options;
        combo.SelectedIndex = 0;
    }

    private static Grid Pair(FrameworkElement first, FrameworkElement second)
    {
        var pair = new Grid { ColumnSpacing = 8 };
        pair.ColumnDefinitions.Add(new());
        pair.ColumnDefinitions.Add(new());
        Put(pair, first, 0);
        Put(pair, second, 0, 1);
        return pair;
    }

    private static FrameworkElement Choice(ComboBox combo, string name)
    {
        StylePaperComboBox(combo);
        FormSizing.Selector(combo,combo.Items.Select(i=>i?.ToString()??""));
        AutomationProperties.SetName(combo, name);
        combo.HorizontalAlignment = HorizontalAlignment.Stretch;
        combo.MinWidth = 0;
        return Stack(3, Wrap(name, 14), combo);
    }

    private FrameworkElement BuildPagination()
    {
        _refresh.IsEnabled = _previous.IsEnabled = _next.IsEnabled = false;
        _previous.Click += async (_, _) => await SearchPageAsync(previous: true);
        _next.Click += async (_, _) => await SearchPageAsync(previous: false);
        return Row(_previous, new Grid(), _next);
    }


    private readonly CenteredEntry _tags = new() { PlaceholderText = "含めるタグ", MaxLength = 160 };
    private readonly CenteredEntry _excludedTags = new() { PlaceholderText = "除外するタグ", MaxLength = 160 };
    private readonly CenteredEntry _keywords = new() { PlaceholderText = "紹介文のキーワード", MaxLength = 160 };
    private readonly ComboBox _keywordJoin = new();
    private readonly CheckBox _hideBroken = new() { FontFamily = UiFonts.For(FontRole.Body), Content = "リンク切れを除く" };
    private readonly Button _optionsButton = Button("詳しい条件", ButtonRole.Subtle);
    private ScrollViewer? _options;
    private GuildSearch? _activeQuery;
    private GuildPage? _activePage;
    private GuildEntry? _detailEntry;
    private readonly GuildDetailCache _details = new();
    private bool _loaded;

    private GuildSearch CurrentQuery() => new(
        Title: _title.Text.Trim(), Author: _author.Text.Trim(),
        Tags: _tags.Text.Trim(), ExcludedTags: _excludedTags.Text.Trim(), Keywords: _keywords.Text.Trim(),
        TagsAny: _join.SelectedIndex == 1, KeywordsAny: _keywordJoin.SelectedIndex == 1,
        Duration: _duration.SelectedIndex > 0 ? _duration.SelectedIndex - 1 : null,
        Level: _level.SelectedIndex > 0 ? _level.SelectedIndex - 1 : null,
        NewestFirst: _sort.SelectedIndex != 1, HideBroken: _hideBroken.IsChecked == true,
        PageSize: (int)(_pageSize.SelectedItem ?? 10));

    private Task SearchAsync() => LoadAsync(CurrentQuery(), collapseOptions: true);

    private Task SearchPageAsync(bool previous) =>
        _activeQuery is { } query && _activePage is { } page
            ? LoadAsync(query with { Page = page.Page + (previous ? -1 : 1) })
            : Task.CompletedTask;

    private async Task LoadAsync(GuildSearch query, bool collapseOptions = false, bool refresh = false)
    {
        if (_pendingQuery == query) return;
        _pending?.Cancel();
        _pendingQuery = query;
        var source = new CancellationTokenSource();
        _pending = source;
        _refresh.IsEnabled = _previous.IsEnabled = _next.IsEnabled = false;
        _failedSearch = null;
        ClearResultNotice();
        _status.Text = "読み込み中…";
        try
        {
            GuildPage page = await AdventureGuildClient.SearchAsync(query, source.Token, refresh);
            if (source.IsCancellationRequested) return;
            _activeQuery = query;
            // Keep the good details on failure, but never reuse them after a successful refresh.
            if (refresh) _details.Invalidate();
            if (!ReferenceEquals(_activePage, page))
            {
                _activePage = page;
                _reading = false;
                ClearDetail();
                _results.ItemsSource = page.Entries;
                _results.SelectedItem = null;
                Arrange();
            }
            else if (refresh)
            {
                // The listing cache may return the same page during the refresh cooldown.
                // A selected, visible detail still needs to be refreshed.
                ClearDetail();
                ShowSelectedEntry();
            }
            if (collapseOptions) ShowOptions(false);
            _status.Text = page.Entries.Count == 0 ? "0件"
                : $"{page.Page:N0} / {Math.Max(page.PageCount, page.Page):N0} ページ";
            if (page.Entries.Count == 0)
                ShowResultNotice("該当するシナリオがありません", "検索条件を変えて、もう一度検索してください。", failed: false);
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        catch (ArgumentException error)
        {
            if (!source.IsCancellationRequested)
            {
                _status.Text = "検索条件を確認してください。";
                ShowResultNotice(L.Get(error is GuildQueryException invalid ? invalid.ResourceKey : "Error.GuildQuery"),
                    _activePage?.Entries.Count > 0 ? "前の検索結果を表示しています。" : "", failed: false);
            }
        }
        catch (Exception error)
        {
            if (!source.IsCancellationRequested)
            {
                _failedSearch = (query, refresh);
                if (collapseOptions) ShowOptions(false);
                _status.Text = "読み込み失敗";
                string title = error switch
                {
                    InvalidDataException => "一覧を読み込めません",
                    HttpRequestException { StatusCode: not null } => "一覧を読み込めません",
                    _ => "ギルドに接続できません"
                };
                string reason = error switch
                {
                    TimeoutException => "ギルドからの応答が時間内にありませんでした。",
                    HttpRequestException { StatusCode: not null } => "通信エラーが発生しました。時間をおいて再試行してください。",
                    InvalidDataException => "ギルドから受け取った情報を表示できませんでした。",
                    _ => "通信状況を確認し、時間をおいて再試行してください。"
                };
                if (_activePage?.Entries.Count > 0) reason += "\n前の検索結果を表示しています。";
                ShowResultNotice(title, reason, failed: true);
            }
        }
        finally
        {
            if (ReferenceEquals(_pending, source))
            {
                _pending = null;
                _pendingQuery = null;
                _refresh.IsEnabled = _activeQuery is not null;
                _previous.IsEnabled = _activePage is { Page: > 1 };
                _next.IsEnabled = _activePage is { } page && page.Page < page.PageCount;
            }
            source.Dispose();
        }
    }

    private void ClearResultNotice()
    {
        _resultNotice.Visibility = Visibility.Collapsed;
        _results.Visibility = Visibility.Visible;
        if (_pagination is not null) _pagination.Visibility = Visibility.Visible;
    }

    private void ShowResultNotice(string heading, string body, bool failed)
    {
        bool hasResults = _activePage?.Entries.Count > 0;
        _noticeHeading.Text = heading;
        _noticeHeading.Foreground = failed ? ErrorText : Ink;
        _noticeBody.Text = body;
        _noticeBody.Visibility = body.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _retry.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
        _results.Visibility = hasResults ? Visibility.Visible : Visibility.Collapsed;
        if (_pagination is not null) _pagination.Visibility = _results.Visibility;
        // Keep successful results usable if a later search or refresh fails.
        SetRow(_resultNotice, hasResults ? 0 : 1);
        _resultNotice.VerticalContentAlignment = hasResults ? VerticalAlignment.Top : VerticalAlignment.Center;
        _resultNotice.MaxHeight = hasResults ? 200 : double.PositiveInfinity;
        _resultNotice.Visibility = Visibility.Visible;
        if (!hasResults) ShowDetailPlaceholder();
    }

    private void ShowDetailPlaceholder()
    {
        var placeholder = Wrap("シナリオを選ぶと詳細が表示されます。", 15);
        placeholder.TextAlignment = TextAlignment.Center;
        placeholder.Margin = new Thickness(8, 18, 8, 0);
        _detail.Content = placeholder;
    }

    private static FrameworkElement BuildResult(GuildEntry entry)
    {
        var title = Wrap(entry.Title, 17, prominent: true);
        var metadata = Wrap(Metadata(entry.Author, entry.Date, entry.Size, entry.IsBroken ? "リンク切れ" : ""), 13);
        return Stack(2, title, metadata);
    }

    private static string Metadata(params string[] fields) =>
        string.Join("  ·  ", fields.Where(value => !string.IsNullOrWhiteSpace(value)));

    private void ClearDetail()
    {
        _details.Cancel();
        _detailEntry = null;
        _workHeader.Visibility = Visibility.Collapsed;
        _workHeader.Children.Clear();
        ShowDetailPlaceholder();
    }

    private void ShowSelectedEntry()
    {
        if (_results.SelectedItem is not GuildEntry entry)
        {
            if (_detailEntry is not null) ClearDetail();
            return;
        }

        if (ReferenceEquals(_detailEntry, entry)) return;
        if (!_compact || _reading) LoadDetail(entry);
        else if (_detailEntry is not null) ClearDetail();
    }

    private async void LoadDetail(GuildEntry entry)
    {
        // A retry callback from an older detail must not change the current selection.
        if (!ReferenceEquals(_results.SelectedItem, entry)) return;
        _details.Cancel();
        _detailEntry = entry;
        _detail.ChangeView(null, 0, null, disableAnimation: true);
        _workHeader.Children.Clear();
        var heading = Wrap(entry.Title, 22, prominent: true);
        heading.Foreground = AccentText;
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        AutomationProperties.SetAutomationId(heading, "GuildDetailTitle");
        Put(_workHeader, heading, 0);
        var openWork = Button("ギルドで作品を開く", ButtonRole.Primary, () => OpenLink(entry.DetailUrl));
        openWork.VerticalAlignment = VerticalAlignment.Top;
        Put(_workHeader, openWork, 0, 1);
        _workHeader.Visibility = Visibility.Visible;
        if (_details.Get(entry.DetailUrl) is { } cached)
        {
            _detail.Content = DetailContent(cached);
            return;
        }
        using var source = _details.Begin();
        _detail.Content = DetailContent(entry, "紹介を読み込んでいます…");
        try
        {
            GuildEntry loaded = await AdventureGuildClient.DetailAsync(entry.DetailUrl, source.Token);
            loaded = loaded with { AuthorUrl = loaded.AuthorUrl ?? entry.AuthorUrl };
            if (!_details.TryStore(source, entry.DetailUrl, loaded)) return;
            _detail.Content = DetailContent(loaded);
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        catch (Exception)
        {
            if (_details.IsCurrent(source))
                _detail.Content = DetailContent(entry, "紹介を読み込めませんでした。", () => LoadDetail(entry));
        }
        finally { _details.End(source); }
    }

    private FrameworkElement DetailContent(GuildEntry entry, string? notice = null, Action? retry = null)
    {
        var body = Stack(9, Wrap(Metadata(entry.Author, entry.Date, entry.Size), 15));
        body.Margin = new Thickness(0, 0, 12, 12);
        if (entry.IsBroken) body.Children.Add(Wrap("ギルドではリンク切れとされています。", 15));
        string facts = Metadata(
            string.IsNullOrWhiteSpace(entry.Level) ? "" : $"対象レベル {entry.Level}",
            string.IsNullOrWhiteSpace(entry.Duration) ? "" : $"所要時間 {entry.Duration}");
        if (facts.Length > 0)
        {
            var summary = Wrap(facts, 15);
            summary.Foreground = Ink;
            summary.FontWeight = FontWeights.SemiBold;
            body.Children.Add(summary);
        }
        if (!string.IsNullOrWhiteSpace(entry.Requirements)) body.Children.Add(Wrap($"前提条件　{entry.Requirements}", 15));
        if (entry.Tags is { Count: > 0 }) body.Children.Add(Wrap(string.Join("　", entry.Tags), 14));
        if (!string.IsNullOrWhiteSpace(entry.Note)) body.Children.Add(Wrap(entry.Note, 15));
        if (!string.IsNullOrWhiteSpace(entry.Description))
        {
            var description = Wrap(entry.Description, 16);
            description.MaxWidth = 680;
            description.HorizontalAlignment = HorizontalAlignment.Left;
            description.Foreground = Ink;
            description.IsTextSelectionEnabled = true;
            body.Children.Add(description);
        }
        else if (notice is null) body.Children.Add(Wrap("紹介文はありません。", 15));
        if (notice is not null) body.Children.Add(Wrap(notice, 15));
        if (retry is not null) body.Children.Add(Button("再読み込み", ButtonRole.Standard, retry));

        if (entry.AuthorUrl is { } author) body.Children.Add(Button("作者のサイトを開く", ButtonRole.Subtle, () => OpenLink(author)));
        return body;
    }

    private static Grid Row(FrameworkElement left, FrameworkElement center, FrameworkElement right)
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Put(row, left, 0, 0);
        Put(row, center, 0, 1);
        Put(row, right, 0, 2);
        return row;
    }

    private static void Put(Grid grid, FrameworkElement element, int row, int column = 0)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }
}
