using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Markup;
using Windows.Storage.Pickers;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class ScenarioBoard : Grid
{
    private readonly CenteredEntry _search = new()
    {
        PlaceholderText = "作品名・作者で検索"
    };
    private readonly ComboBox _sort = PaperSelector("並び順");
    private readonly ComboBox _collection = PaperSelector("表示する作品");
    private readonly ComboBox _level = PaperSelector("対象レベルで絞り込み");
    private readonly CenteredEntry _targetLevel = new() { PlaceholderText = "レベルを入力", MaxLength = 10,
        MinWidth = 0, Visibility = Visibility.Collapsed, InputScope = new InputScope
        { Names = { new InputScopeName { NameValue = InputScopeNameValue.Number } } } };
    private readonly ListView _entries = new();
    private readonly TextBlock _location = Line("", 17, FontRole.ListDetail);
    private readonly TextBlock _count = Text("", 16, Muted, role: FontRole.Status);
    private readonly TextBlock _filterSummary = Text("", 15, Muted, role: FontRole.Status);
    private readonly Button _filterButton = ToolbarIcon(Symbol.Filter, "絞り込み");
    private readonly StackPanel _filterDetails = new() { Spacing = 5, Visibility = Visibility.Collapsed };
    private readonly TextBlock _status = Text("", 17, Muted, role: FontRole.Status);
    private readonly ContentControl _startDetails = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _startStatus = Text("", 16, Muted, role: FontRole.Status);
    private readonly Button _up;
    private readonly Button _chooseDirectory = ToolbarIcon(Symbol.Folder, "シナリオフォルダーを選択");
    private readonly Button _entryAction = Button("詳細", ButtonRole.Standard);
    private readonly Button _partyCheckButton = Button("パーティー確認", ButtonRole.Standard);
    private readonly ScenarioPartyCheck _partyCheck;
    private readonly Border _detail = new();
    private readonly CancellationTokenSource _lifetime = new();
    private ScenarioFolder? _folder;
    private Dictionary<string, ScenarioView> _knownWorks = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _missingWorks = new(StringComparer.OrdinalIgnoreCase);
    private ScenarioLibrary _library = new();
    private string? _libraryProblem;
    private string _directory = "";
    private CancellationTokenSource? _detailRequest;
    private object? _shownEntry;
    private bool _updatingList;
    private bool _compact;
    private bool _readingCompact;
    private bool _starting;
    private readonly string? _startProblem;
    private readonly string _innPath;
    private readonly string? _editId;

    private readonly Action<string> _saveDirectory;

    internal ScenarioBoard(Action<string> saveDirectory, Action back, Func<ScenarioView, CancellationToken, Task> start, string? startProblem, FrameworkElement statusBar, string innPath, string? editId, InnView inn)
    {
        _innPath = innPath;
        _editId = editId;
        _saveDirectory = saveDirectory;
        _startProblem = startProblem;
        _partyCheck = new ScenarioPartyCheck(inn, () => TogglePartyCheck(false));
        _partyCheckButton.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetAutomationId(_partyCheckButton, "ScenarioPartyCheckToggle");
        AutomationProperties.SetName(_partyCheckButton, "パーティー確認");
        _partyCheckButton.Click += (_, _) => TogglePartyCheck(!_partyCheck.IsOpen);
        UpdatePartyCheckButton();
        ConfigureImport();
        StyleEntry(_search, 19);
        // Equal top and bottom insets for the Gothic input role; the left inset is for the search icon.
        _search.Padding = new Thickness(36, 4, 8, 4);
        _search.Background = CaptionPaper;
        _search.BorderThickness = new Thickness(1);
        _search.Resources["TextControlBackgroundPointerOver"] = CaptionPaper;
        _search.Resources["TextControlBackgroundFocused"] = CaptionPaper;
        StyleList(_entries);
        _entries.ItemContainerStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        _entries.ItemTemplate = (DataTemplate)XamlReader.Load("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ContentPresenter HorizontalContentAlignment="Stretch"/>
            </DataTemplate>
            """);
        _entries.ContainerContentChanging += (_, args) =>
        {
            if (args.InRecycleQueue) return;
            var entry = (BoardEntry)args.Item;
            ((ContentPresenter)args.ItemContainer.ContentTemplateRoot).Content = BuildRow(entry);
            AutomationProperties.SetName(args.ItemContainer, entry.Name);
        };
        AutomationProperties.SetName(_search, "シナリオを検索");
        AutomationProperties.SetName(_entries, "フォルダーとシナリオ");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_startStatus, AutomationLiveSetting.Polite);
        _sort.Items.Add("作品名順");
        _sort.Items.Add("対象レベル順");
        _sort.Items.Add("手動順");
        _sort.Items.Add("最近遊んだ順");
        ReserveCompactSelectorWidth(_sort);
        _sort.SelectedIndex = 0;
        _collection.ItemsSource = new[] { "フォルダー", "お気に入り", "最近遊んだ作品" };
        _collection.SelectedIndex = 0;
        _level.ItemsSource = new[] { "すべての対象レベル", "対象レベル未設定", "レベルを指定" };
        _level.SelectedIndex = 0;
        StyleEntry(_targetLevel, 16);
        AutomationProperties.SetName(_targetLevel, "対象レベル");
        _up = CompactIconButton(Symbol.Up, "上のフォルダーへ", () =>
        {
            if (_folder?.Parent is { } parent) OpenFolder(parent, _folder);
        });
        _search.TextChanged += (_, _) => RefreshRows();
        _sort.SelectionChanged += (_, _) => RefreshRows();
        _collection.SelectionChanged += (_, _) =>
        {
            int sort = _collection.SelectedIndex == 2 ? 3 : _sort.SelectedIndex == 3 ? 0 : _sort.SelectedIndex;
            if (sort == _sort.SelectedIndex) RefreshRows();
            else _sort.SelectedIndex = sort;
        };
        _level.SelectionChanged += (_, _) =>
        {
            _targetLevel.Visibility = _level.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
            RefreshRows();
        };
        _targetLevel.TextChanged += (_, _) => RefreshRows();
        _entries.SelectionChanged += (_, _) => { if (!_updatingList) ShowSelectedEntry(); };

        var searchIcon = Icon(Symbol.Find);
        searchIcon.Foreground = Muted;
        searchIcon.HorizontalAlignment = HorizontalAlignment.Left;
        searchIcon.Margin = new Thickness(8, 0, 0, 0);
        searchIcon.VerticalAlignment = VerticalAlignment.Center;
        var searchField = new Grid();
        searchField.Children.Add(_search);
        searchField.Children.Add(searchIcon);
        _collection.HorizontalAlignment = _level.HorizontalAlignment = _sort.HorizontalAlignment = HorizontalAlignment.Stretch;
        _collection.Background = _level.Background = _sort.Background = CaptionPaper;
        var clear = Button("絞り込みを解除", ButtonRole.Subtle);
        clear.Click += (_, _) =>
        {
            if (_starting) return;
            _search.Text = "";
            _collection.SelectedIndex = 0;
            _level.SelectedIndex = 0;
            _targetLevel.Text = "";
            RefreshRows();
        };
        foreach (var input in new UIElement[] { _collection, _level, _targetLevel, clear })
            _filterDetails.Children.Add(input);

        _filterButton.Click += (_, _) =>
        {
            _filterDetails.Visibility = _filterDetails.Visibility == Visibility.Visible
                ? Visibility.Collapsed : Visibility.Visible;
            UpdateFilterIndicator();
        };
        AutomationProperties.SetLiveSetting(_count, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_filterSummary, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(this, "貼紙");
        _count.VerticalAlignment = VerticalAlignment.Center;
        var sortAndCount = Stack(8, _sort, _count);
        sortAndCount.Orientation = Orientation.Horizontal;
        var location = Row(_up, _location, sortAndCount);
        var toolbar = new Grid { ColumnSpacing = 5 };
        toolbar.ColumnDefinitions.Add(new());
        toolbar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Put(toolbar, searchField, 0);
        Put(toolbar, _filterButton, 0, 1);
        Put(toolbar, _chooseDirectory, 0, 2);
        UpdateFilterIndicator();
        var index = new Grid { RowSpacing = 5 };
        index.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        index.RowDefinitions.Add(new RowDefinition());
        index.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Put(index, Stack(4, toolbar, location, _filterSummary, _filterDetails), 0);
        Put(index, _entries, 1);
        Put(index, _status, 2);
        _status.Visibility = Visibility.Collapsed;
        _status.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
            _status.Visibility = _status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible);

        var spread = new Grid();
        spread.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star) });
        spread.ColumnDefinitions.Add(new ColumnDefinition());
        spread.RowDefinitions.Add(new RowDefinition());
        spread.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var indexPage = new Border { Background = PlainSurface, Padding = new Thickness(20, 16, 20, 12), Child = index };
        var backToList = CompactIconButton(Symbol.Back, "一覧に戻る");
        backToList.HorizontalAlignment = HorizontalAlignment.Left;
        var compactDetail = new Grid { RowSpacing = 8 };
        compactDetail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        compactDetail.RowDefinitions.Add(new RowDefinition());
        Put(compactDetail, backToList, 0);
        Put(compactDetail, _detail, 1);
        var detailPage = new Border { Background = PlainSurface, BorderBrush = Edge, BorderThickness = new Thickness(1, 0, 0, 0), Padding = new Thickness(12, 10, 12, 10), Child = compactDetail };
        Put(spread, indexPage, 0);
        Put(spread, detailPage, 0, 1);
        Put(spread, _partyCheck, 1, 0);
        void ArrangePanes()
        {
            _compact = spread.ActualWidth < 760;
            spread.ColumnDefinitions[1].Width = _compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            Grid.SetColumn(detailPage, _compact ? 0 : 1);
            // The existing list/detail navigation is unchanged. The drawer takes
            // space from the list at wide widths, and from the current viewport
            // at narrow widths, without changing which entry or tab is open.
            // Use the full width for the drawer before the board itself needs
            // to switch to its existing single-pane navigation.
            bool compactDrawer = _compact || spread.ActualWidth < 960;
            Grid.SetRowSpan(detailPage, compactDrawer ? 1 : 2);
            Grid.SetColumnSpan(_partyCheck, compactDrawer ? 2 : 1);
            _partyCheck.Fit(spread.ActualHeight, compactDrawer, _compact);
            indexPage.Visibility = _compact && _readingCompact ? Visibility.Collapsed : Visibility.Visible;
            detailPage.Visibility = !_compact || _readingCompact ? Visibility.Visible : Visibility.Collapsed;
            backToList.Visibility = _compact ? Visibility.Visible : Visibility.Collapsed;
            compactDetail.RowSpacing = _compact ? 8 : 0;
            UpdateEntryAction();
        }
        void OpenEntry(object? entry)
        {
            if (entry is ScenarioFolder folder)
            {
                OpenFolder(folder);
                if (_entries.SelectedItem is not null) _entries.Focus(FocusState.Programmatic);
                else _search.Focus(FocusState.Programmatic);
            }
            else if (entry is ScenarioView && _compact)
            {
                _readingCompact = true;
                ArrangePanes();
                backToList.Focus(FocusState.Programmatic);
            }
        }
        _entries.AddHandler(DoubleTappedEvent, new DoubleTappedEventHandler((_, args) =>
        {
            for (var element = args.OriginalSource as DependencyObject;
                element is not null && element != _entries; element = VisualTreeHelper.GetParent(element))
            {
                if (element is not ListViewItem item) continue;
                args.Handled = true;
                var entry = (BoardEntry)_entries.ItemFromContainer(item);
                _entries.SelectedItem = entry;
                OpenEntry(entry.Value);
                break;
            }
        }), handledEventsToo: true);
        _entries.AddHandler(KeyDownEvent, new KeyEventHandler((_, args) =>
        {
            if (args.Key != Windows.System.VirtualKey.Enter || _entries.SelectedItem is not BoardEntry entry) return;
            args.Handled = true;
            OpenEntry(entry.Value);
        }), handledEventsToo: true);
        _entryAction.Click += async (_, _) =>
        {
            if (_starting || _importing) return;
            if (_shownEntry is not ScenarioView work || (_compact && !_readingCompact))
            {
                OpenEntry(_shownEntry);
                return;
            }
            if (StartProblem(work) is not null) return;
            var cancellation = _lifetime.Token;
            _starting = true;
            _entries.IsEnabled = _search.IsEnabled = _sort.IsEnabled = _collection.IsEnabled = _level.IsEnabled =
                _targetLevel.IsEnabled = _filterButton.IsEnabled = _chooseDirectory.IsEnabled = backToList.IsEnabled = false;
            _up.IsEnabled = false;
            UpdateEntryAction();
            _startStatus.Text = "依頼を受けています…";
            try { await start(work, cancellation); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception error)
            {
                _startStatus.Text = L.Format("Error.Start", ErrorMessages.Describe(error));
                _startDetails.Content = ErrorMessages.Details(error);
                _startDetails.Visibility = Visibility.Visible;
            }
            finally
            {
                _starting = false;
                _entries.IsEnabled = _search.IsEnabled = _sort.IsEnabled = _collection.IsEnabled = _level.IsEnabled =
                    _targetLevel.IsEnabled = _filterButton.IsEnabled = _chooseDirectory.IsEnabled = backToList.IsEnabled = true;
                _up.IsEnabled = _collection.SelectedIndex == 0 && _folder?.Parent is not null;
                _entryAction.IsEnabled = StartProblem(work) is null;
                _partyCheckButton.IsEnabled = _partyCheck.HasMembers && !_importing;
            }
        };
        void ReturnToList()
        {
            _readingCompact = false;
            ArrangePanes();
            _entries.Focus(FocusState.Programmatic);
        }
        backToList.Click += (_, _) => ReturnToList();
        spread.SizeChanged += (_, _) => ArrangePanes();
        _partyCheck.SizeChanged += (_, _) => _partyCheck.RevealSelection();
        _chooseDirectory.Click += async (_, _) =>
        {
            if (_importing) return;
            _readingCompact = false;
            ArrangePanes();
            await ChooseDirectoryAsync();
        };

        var title = Text("貼紙", 23, Ink, role: FontRole.Heading);
        var backButton = CompactIconButton(Symbol.Back, "宿へ戻る", () => { if (!_importing) back(); });
        _entryAction.HorizontalAlignment = HorizontalAlignment.Right;
        _startStatus.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
        {
            _startDetails.Visibility = Visibility.Collapsed;
            _startDetails.Content = null;
            _startStatus.Visibility = _startStatus.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        });
        var footer = Footer(Stack(5, _startStatus, _startDetails, _importStatus,
            Row(_partyCheckButton, new Grid(), _entryAction)));
        footer.Background = FooterPaper;
        var board = new Grid();
        board.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        board.RowDefinitions.Add(new RowDefinition());
        board.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Put(board, new Border { Background = PlainSurface, BorderBrush = Edge, BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(20, 10, 20, 10), Child = NavigationHeader(backButton, title, _importButton) }, 0);
        Put(board, spread, 1);
        Put(board, footer, 2);
        Children.Add(new PageViewport(new Border { Background = PlainSurface, BorderBrush = Edge,
            BorderThickness = new Thickness(1), MaxWidth = 1440, MaxHeight = 1120,
            Margin = new Thickness(12), Child = board }, statusBar));

        var escape = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, args) =>
        {
            args.Handled = true;
            if (_importing) return;
            if (_partyCheck.IsOpen) { TogglePartyCheck(false); return; }
            if (!_starting && _compact && _readingCompact) ReturnToList();
            else back();
        };
        KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        KeyboardAccelerators.Add(escape);
        Loaded += async (_, _) => await LoadAsync();
        Unloaded += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
            CancelDetail();
        };
    }

    private void TogglePartyCheck(bool open)
    {
        if (open && (!_partyCheck.HasMembers || _starting || _importing)) return;
        _partyCheck.SetOpen(open);
        UpdatePartyCheckButton();
        if (!open) _partyCheckButton.Focus(FocusState.Programmatic);
    }

    private void UpdatePartyCheckButton()
    {
        _partyCheckButton.IsEnabled = _partyCheck.HasMembers && !_starting && !_importing;
        var label = Text("パーティー確認", 15, Ink, role: FontRole.Button);
        label.TextWrapping = TextWrapping.NoWrap;
        var arrow = new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"),
            Glyph = _partyCheck.IsOpen ? "\uE70D" : "\uE70E", FontSize = 12, Foreground = Ink,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
            // The chevron glyph sits low inside its font metrics; align its ink with the label.
            RenderTransform = new TranslateTransform { Y = -2 } };
        _partyCheckButton.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            Opacity = _partyCheck.HasMembers ? 1 : .50, Children = { label, arrow } };
        AutomationProperties.SetItemStatus(_partyCheckButton, _partyCheck.IsOpen ? "表示中" : "非表示");
        ToolTipService.SetToolTip(_partyCheckButton, _partyCheck.HasMembers ? "パーティー確認" : "パーティーに冒険者がいません");
    }

    private async Task ChooseDirectoryAsync()
    {
        _chooseDirectory.IsEnabled = false;
        var cancellation = _lifetime.Token;
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker,
                Microsoft.UI.Win32Interop.GetWindowFromWindowId(XamlRoot.ContentIslandEnvironment.AppWindowId));
            var directory = await picker.PickSingleFolderAsync();
            if (directory is null || cancellation.IsCancellationRequested) return;
            _directory = directory.Path;
            await LoadAsync();
            if (cancellation.IsCancellationRequested) return;
            try { _saveDirectory(_directory); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _status.Text = "次回起動用にフォルダーの場所を保存できませんでした。";
            }
        }
        catch (Exception error)
        {
            if (!cancellation.IsCancellationRequested) _status.Text = L.Format("Error.ChooseFolder", ErrorMessages.Describe(error));
        }
        finally { _chooseDirectory.IsEnabled = true; }
    }

    private async Task LoadAsync(bool preserveFolder = false)
    {
        var cancellation = _lifetime.Token;
        string? folderPath = preserveFolder ? _folder?.DirectoryPath : null;
        string? previous = preserveFolder ? ((_entries.SelectedItem as BoardEntry)?.Value as ScenarioView)?.Path : null;
        _importButton.IsEnabled = false;
        _chooseDirectory.IsEnabled = _search.IsEnabled = _sort.IsEnabled = _collection.IsEnabled = _level.IsEnabled = false;
        _folder = null;
        _knownWorks.Clear();
        RefreshRows();
        _status.Text = "シナリオを探しています…";
        try
        {
            string currentDirectory = _directory;
            var (directory, exists, library) = await Task.Run(() =>
            {
                string path = currentDirectory.Length == 0 ? DataFolders.Current.Scenarios : currentDirectory;
                ScenarioLibrary? loaded = null;
                try { loaded = ScenarioLibrary.Load(); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    System.Diagnostics.Trace.TraceWarning("Could not read scenario library: {0}", error.Message);
                }
                return (path, Directory.Exists(path), loaded);
            }, cancellation);
            cancellation.ThrowIfCancellationRequested();
            _directory = directory;
            _library = library ?? _library;
            _libraryProblem = library is null ? "お気に入りと履歴を読み込めませんでした。" : null;
            _location.Text = new DirectoryInfo(directory).Name;
            var bookmarks = _library.Entries.ToArray();
            var (knownWorks, folder, missingWorks) = await Task.Run(async () =>
            {
                var scenarios = await EngineClient.ListScenariosAsync(exists ? directory : null, _innPath, _editId,
                    bookmarks.Select(bookmark => bookmark.Path).Where(File.Exists), cancellation);
                var known = scenarios.DistinctBy(work => work.Path, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(work => work.Path, StringComparer.OrdinalIgnoreCase);
                var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var bookmark in bookmarks)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (!known.ContainsKey(bookmark.Path) && !File.Exists(bookmark.Path)) missing.Add(bookmark.Path);
                }
                return (known, ScenarioFolder.FromListing(directory, scenarios.Where(work => work.RequirementsMet == true || work.Unreadable)), missing);
            }, cancellation);
            cancellation.ThrowIfCancellationRequested();
            _knownWorks = knownWorks;
            _missingWorks = missingWorks;
            if (preserveFolder)
            {
                _folder = FindFolder(folder, folderPath) ?? folder;
                RefreshRows(previous is not null ? _knownWorks.GetValueOrDefault(previous) : null);
            }
            else OpenFolder(folder);
            if (!exists)
                _status.Text = "検索欄の右にあるフォルダーアイコンから、シナリオの保存場所を選んでください。";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            _status.Text = L.Format("Error.BoardLoad", ErrorMessages.Describe(error));
        }
        finally { UpdateImportControls(); }
    }

    private static ScenarioFolder? FindFolder(ScenarioFolder folder, string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        string relative = Path.GetRelativePath(folder.DirectoryPath, path);
        if (relative == ".") return folder;
        if (Path.IsPathRooted(relative)) return null;
        foreach (string part in relative.Split(Path.DirectorySeparatorChar))
        {
            if (!folder.Folders.TryGetValue(part, out var next)) return null;
            folder = next;
        }
        return folder;
    }

    private void OpenFolder(ScenarioFolder folder, object? preferred = null)
    {
        _folder = folder;
        if (_search.Text.Length > 0) _search.Text = "";
        RefreshRows(preferred);
    }

    private void RefreshRows(object? preferred = null)
    {
        var selected = preferred ?? (_entries.SelectedItem as BoardEntry)?.Value;
        bool folderView = _collection.SelectedIndex == 0;
        _up.IsEnabled = folderView && _folder?.Parent is not null;
        _updatingList = true;
        var rows = new List<BoardEntry>();
        if (_folder is { } folder)
        {
            string relative = Path.GetRelativePath(_directory, folder.DirectoryPath);
            _location.Text = folderView
                ? new DirectoryInfo(_directory).Name + (relative == "." ? "" : " / " + relative.Replace("\\", " / "))
                : (string)_collection.SelectedItem;
            string query = _search.Text.Trim();
            bool filtered = query.Length > 0 || _level.SelectedIndex > 0;
            IEnumerable<ScenarioView> works = folderView
                ? filtered ? folder.AllScenarios() : folder.Scenarios
                : _library.Entries.Where(entry => _collection.SelectedIndex == 1 ? entry.Favorite : entry.LastPlayed.HasValue)
                    .Select(entry => _knownWorks.TryGetValue(entry.Path, out var current) ? current :
                        entry.Work with { Missing = _missingWorks.Contains(entry.Path), RequirementsMet = null })
                    .Where(work => work.RequirementsMet == true || (work.Missing && work.RequiresCoupons == false) || (work.Unreadable && !work.Missing));
            if (query.Length > 0)
                works = works.Where(work => work.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                    || work.Author?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true
                    || _library.Get(work).Tags?.Any(tag => tag.Contains(query, StringComparison.CurrentCultureIgnoreCase)) == true);
            bool invalidLevel = false;
            if (_level.SelectedIndex == 1)
                works = works.Where(work => work.Level is null);
            else if (_level.SelectedIndex == 2)
            {
                invalidLevel = !uint.TryParse(_targetLevel.Text, out uint level) || level == 0;
                works = invalidLevel ? [] : works.Where(work =>
                    work.LevelMin is uint min && work.LevelMax is uint max && min <= level && level <= max);
            }
            if (folderView && !filtered)
                foreach (var subfolder in folder.Folders.Values.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
                    rows.Add(new(subfolder, Symbol.Folder, subfolder.Name, $"{subfolder.Count}件"));
            var primaryOrder = _sort.SelectedIndex switch
            {
                1 => works.OrderBy(work => work.LevelMin ?? uint.MaxValue).ThenBy(work => work.LevelMax ?? uint.MaxValue),
                2 => works.OrderBy(work => _library.Get(work).Position ?? int.MaxValue),
                3 => works.OrderByDescending(work => _library.Get(work).LastPlayed),
                _ => null
            };
            var order = primaryOrder?.ThenBy(work => work.Name, StringComparer.CurrentCultureIgnoreCase)
                ?? works.OrderBy(work => work.Name, StringComparer.CurrentCultureIgnoreCase);
            foreach (var work in order)
            {
                var entry = _library.Get(work);
                rows.Add(new(work, entry.Favorite ? Symbol.Favorite : Symbol.Mail, work.Name,
                    work.Missing ? "移動・削除済み" : work.Unreadable ? "読み込み不可" : work.Level ?? "レベル未設定"));
            }

            _count.Text = $"{rows.Count}件";
            var conditions = new List<string>();
            if (!folderView) conditions.Add((string)_collection.SelectedItem);
            if (_level.SelectedIndex == 1) conditions.Add("レベル未設定");
            if (_level.SelectedIndex == 2) conditions.Add(invalidLevel ? "レベル指定" : $"Lv. {_targetLevel.Text}");
            _filterSummary.Text = conditions.Count == 0 ? "" : "絞り込み： " + string.Join("／", conditions);
            UpdateFilterIndicator();
            _status.Text = invalidLevel ? "1以上の対象レベルを入力してください。" : rows.Count == 0
                ? filtered ? "条件に一致するシナリオがありません。" : "表示するシナリオがありません。"
                : "";
        }
        _entries.ItemsSource = rows;
        _entries.SelectedItem = rows.Find(item => item.Value is ScenarioView work && selected is ScenarioView previous
            ? StringComparer.OrdinalIgnoreCase.Equals(work.Path, previous.Path)
            : ReferenceEquals(item.Value, selected)) ?? rows.FirstOrDefault();
        _updatingList = false;
        ShowSelectedEntry(redraw: true);
    }

    private static Button ToolbarIcon(Symbol symbol, string label)
    {
        var button = SquareIconButton(label, ButtonRole.Standard);
        button.MinWidth = button.Width = button.MinHeight = button.Height = 44;
        button.Content = Icon(symbol);
        button.Background = CaptionPaper;
        return button;
    }

    private void UpdateFilterIndicator()
    {
        bool applied = _filterSummary.Text.Length > 0;
        bool open = _filterDetails.Visibility == Visibility.Visible;
        _filterSummary.Visibility = applied ? Visibility.Visible : Visibility.Collapsed;
        _filterButton.Background = open ? PaperPressed : CaptionPaper;
        _filterButton.BorderBrush = open ? AccentText : Edge;
        AutomationProperties.SetItemStatus(_filterButton,
            (open ? "展開" : "折りたたみ") + (applied ? "、" + _filterSummary.Text : ""));
        ToolTipService.SetToolTip(_filterButton,
            (open ? "絞り込みを閉じる" : "絞り込みを開く") + (applied ? "（条件を適用中）" : ""));
    }

    private sealed record BoardEntry(object Value, Symbol Symbol, string Name, string Metadata);

    private static Grid BuildRow(BoardEntry entry)
    {
        var icon = Icon(entry.Symbol);
        icon.Foreground = AccentText;
        var title = Line(entry.Name, 19, FontRole.ListItem, Ink);
        var detail = Line(entry.Metadata, 15, FontRole.ListDetail);
        // The visible Mincho glyphs sit above the middle of the line box.
        title.Margin = detail.Margin = new Thickness(0, 4, 0, 0);
        return Row(icon, title, detail);
    }

    private void CancelDetail()
    {
        _detailRequest?.Cancel();
        _detailRequest?.Dispose();
        _detailRequest = null;
    }

    private void ShowSelectedEntry(bool redraw = false)
    {
        object? selected = (_entries.SelectedItem as BoardEntry)?.Value;
        if (!redraw && ReferenceEquals(_shownEntry, selected)) return;
        if (!_compact) _readingCompact = false;
        if (!ReferenceEquals(_shownEntry, selected)) _startStatus.Text = "";
        _shownEntry = selected;
        CancelDetail();
        _detail.Child = selected switch
        {
            ScenarioFolder folder => BuildFolder(folder),
            ScenarioView work => BuildQuest(work),
            _ => null
        };
        UpdateEntryAction();
    }

    private void UpdateEntryAction()
    {
        // Keep the drawer toggle in sync with the board's busy state without
        // changing its content every time a scenario is selected.
        _partyCheckButton.IsEnabled = _partyCheck.HasMembers && !_starting && !_importing;
        bool isFolder = _shownEntry is ScenarioFolder;
        var work = _shownEntry as ScenarioView;
        bool canRead = _compact && !_readingCompact;
        bool isStart = work is not null && !canRead;
        string? problem = isStart ? StartProblem(work!) : null;
        _entryAction.Content = isFolder ? "開く" : isStart ? "依頼を受ける" : "詳細";
        StyleButton(_entryAction, isStart ? ButtonRole.Primary : ButtonRole.Standard);
        _entryAction.Visibility = isFolder || work is not null ? Visibility.Visible : Visibility.Collapsed;
        _entryAction.IsEnabled = !_starting && !_importing && problem is null;
        // Showing the detail button resizes the panes. Keep this entry's error across that layout pass.
        if (!_starting && isStart && problem is null && _startDetails.Content is not null) return;
        _startStatus.Text = _starting ? "依頼を受けています…" : problem ?? "";
        _startStatus.Visibility = _startStatus.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private string? StartProblem(ScenarioView work) => work.Missing ? "シナリオが移動または削除されています。"
        : work.Unreadable ? "このシナリオは読み込めません。" : _startProblem;

    private static StackPanel BuildFolder(ScenarioFolder folder)
    {
        var title = Heading(folder.Name, 28);
        var count = Text($"シナリオ {folder.Count}件", 17, Muted, role: FontRole.ListDetail);
        title.TextAlignment = count.TextAlignment = TextAlignment.Center;
        return Stack(5, title, count);
    }

    private Grid BuildQuest(ScenarioView work)
    {
        _detailRequest = new CancellationTokenSource();
        var cancellation = _detailRequest.Token;
        var title = Heading(work.Name, 29);
        title.Foreground = QuestInk;
        title.MaxLines = 2;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.TextAlignment = TextAlignment.Center;
        var metadata = new[] { work.Author, work.Level, work.Format }.Where(value => !string.IsNullOrWhiteSpace(value));
        var byline = Text(string.Join("　・　", metadata), 16, QuestMuted, role: FontRole.ListDetail);
        byline.TextAlignment = TextAlignment.Center;
        var details = new Grid { RowSpacing = 7 };
        details.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        details.RowDefinitions.Add(new RowDefinition());
        var organization = Organization(work, out var actions);
        var tabHost = new Grid();
        Put(details, Stack(3, Row(tabHost, new Grid(), actions), organization), 0);

        var illustration = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            BorderBrush = Brush(0xC4AC89),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6),
            Visibility = Visibility.Collapsed
        };
        var description = Text(work.Missing ? "保存されている場所にシナリオがありません。" :
            work.Unreadable ? "このシナリオの貼紙を読み込めませんでした。" :
            string.IsNullOrWhiteSpace(work.Description) ? "概要はありません。" : work.Description, 19, QuestInk);
        description.HorizontalAlignment = HorizontalAlignment.Center;
        description.MaxWidth = 680;
        description.IsTextSelectionEnabled = true;
        AutomationProperties.SetAutomationId(description, "ScenarioOverview");
        description.TextAlignment = TextAlignment.Left;
        var rule = new Border { Width = 84, Height = 1, Background = QuestMuted,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 6) };
        var overview = Stack(12, title, byline, rule, illustration, description);
        var reader = new ScrollViewer { Content = overview, Background = NoticeSheet(),
            Padding = new Thickness(32, 28, 32, 24), MaxWidth = 710,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetAutomationId(reader, "ScenarioOverviewReader");
        AutomationProperties.SetName(reader, "貼紙の概要");
        var body = new Grid { Background = BoardBack, Padding = new Thickness(18, 16, 18, 16) };
        body.Children.Add(reader);
        Put(details, body, 1);
        if (work.HasImage && !work.Missing && !work.Unreadable)
        {
            var loading = Text("概要を読み込んでいます…", 17, QuestMuted, role: FontRole.Status);
            loading.TextAlignment = TextAlignment.Center;
            AutomationProperties.SetLiveSetting(loading, AutomationLiveSetting.Polite);
            reader.Content = loading;
            _ = LoadOverviewAsync(work, reader, overview, illustration, cancellation);
        }
        _ = LoadAttachmentsAsync(work, tabHost, body, reader, cancellation);
        return details;
    }

    private static async Task LoadAttachmentsAsync(ScenarioView work, Grid tabHost, Grid body, ScrollViewer reader,
        CancellationToken cancellation)
    {
        string[] files;
        try { files = await Task.Run(() => ScenarioFiles.Attachments(work), cancellation); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return; }
        if (files.Length == 0 || cancellation.IsCancellationRequested) return;

        var document = new ScenarioAttachmentReader(files, cancellation) { Visibility = Visibility.Collapsed, Background = PlainSurface, Padding = new Thickness(10) };
        body.Children.Add(document);
        Button Tab(string label, string id)
        {
            var button = Button(label, ButtonRole.Subtle);
            button.FontFamily = UiFonts.For(FontRole.Tab);
            button.FontSize = UiFonts.Size(FontRole.Tab, 15);
            button.Padding = new Thickness(7, 3, 7, 2);
            button.MinHeight = 36;
            button.CornerRadius = new CornerRadius(0);
            button.BorderThickness = new Thickness(0, 0, 0, 2);
            AutomationProperties.SetAutomationId(button, id);
            return button;
        }
        var summaryTab = Tab("概要", "ScenarioOverviewTab");
        var documentTab = Tab("添付文書", "ScenarioAttachmentTab");
        var tabs = Stack(2, summaryTab, documentTab);
        tabs.Orientation = Orientation.Horizontal;
        tabs.HorizontalAlignment = HorizontalAlignment.Left;
        tabs.VerticalAlignment = VerticalAlignment.Center;
        void MarkTab(Button tab, bool active)
        {
            ApplySelectionPalette(tab, active, tab: true);
            AutomationProperties.SetItemStatus(tab, active ? "表示中" : "");
        }
        void ShowDocument(bool show)
        {
            MarkTab(summaryTab, !show);
            MarkTab(documentTab, show);
            reader.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            document.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }
        summaryTab.Click += (_, _) => ShowDocument(false);
        documentTab.Click += (_, _) => ShowDocument(true);
        ShowDocument(false);
        // Tabs stay at the left edge of the detail pane; favorite and tag actions
        // remain on the right, with the flexible middle column between them.
        tabHost.Children.Add(tabs);
    }

    private FrameworkElement Organization(ScenarioView work, out FrameworkElement actions)
    {
        var entry = _library.Get(work);
        string favoriteLabel = entry.Favorite ? "お気に入りを解除" : "お気に入りに追加";
        var favorite = Button(entry.Favorite ? "★" : "☆", ButtonRole.Subtle, accessibleName: favoriteLabel);
        favorite.FontSize = 23;
        favorite.Padding = new Thickness(0);
        favorite.Width = 44;
        favorite.Height = 40;
        var edit = SquareIconButton("タグを編集", ButtonRole.Subtle);
        edit.Content = Icon(Symbol.Tag);
        edit.Width = 44;
        edit.Height = 40;
        var buttons = Stack(0, favorite, edit);
        buttons.Orientation = Orientation.Horizontal;
        actions = buttons;
        var earlier = CompactIconButton(Symbol.Up, "手動順で前へ");
        var later = CompactIconButton(Symbol.Up, "手動順で後ろへ");
        if (later.Content is FrameworkElement downGlyph)
        {
            downGlyph.RenderTransformOrigin = new(.5, .5);
            downGlyph.RenderTransform = new RotateTransform { Angle = 180 };
        }
        var tags = new CenteredEntry { Text = string.Join("、", entry.Tags ?? []), PlaceholderText = "タグ（読点で区切る）", MinWidth = 0 };
        StyleEntry(tags, 16);
        AutomationProperties.SetName(tags, "作品のタグ");
        var saveTags = Button("タグを保存", ButtonRole.Standard);
        var cancelTags = Button("キャンセル", ButtonRole.Subtle);
        var tagActions = Stack(5, saveTags, cancelTags);
        tagActions.Orientation = Orientation.Horizontal;
        var tagPanel = Stack(4, tags, tagActions);
        tagPanel.Visibility = Visibility.Collapsed;
        void ToggleTags(bool show)
        {
            tagPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show) tags.Focus(FocusState.Programmatic);
            else edit.Focus(FocusState.Programmatic);
        }
        edit.Click += (_, _) => ToggleTags(tagPanel.Visibility != Visibility.Visible);
        cancelTags.Click += (_, _) =>
        {
            tags.Text = string.Join("、", entry.Tags ?? []);
            ToggleTags(false);
        };
        var notice = Text(_libraryProblem ?? "", 15, Muted, role: FontRole.Status);
        AutomationProperties.SetLiveSetting(notice, AutomationLiveSetting.Polite);
        notice.Visibility = _libraryProblem is null ? Visibility.Collapsed : Visibility.Visible;
        bool available = _libraryProblem is null;
        favorite.IsEnabled = edit.IsEnabled = saveTags.IsEnabled = tags.IsEnabled = available;
        bool manual = _sort.SelectedIndex == 2;
        ScenarioView[] visible = available && manual
            ? _entries.Items.Cast<BoardEntry>().Select(item => item.Value).OfType<ScenarioView>().ToArray()
            : [];
        int current = Array.FindIndex(visible, item => StringComparer.OrdinalIgnoreCase.Equals(item.Path, work.Path));
        earlier.IsEnabled = current > 0;
        later.IsEnabled = current >= 0 && current < visible.Length - 1;
        void Save(params ScenarioBookmark[] updates)
        {
            try
            {
                _library.Save(updates);
                RefreshRows(work);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                notice.Text = "作品の整理情報を保存できませんでした。";
                notice.Visibility = Visibility.Visible;
            }
        }
        favorite.Click += (_, _) => Save(_library.Get(work) with { Favorite = !entry.Favorite });
        saveTags.Click += (_, _) => Save(_library.Get(work) with
        {
            Tags = tags.Text.Split(['、', ',', '，'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray()
        });
        void Move(int direction)
        {
            var fullOrder = _knownWorks.Values.Concat(_library.Entries.Select(item => item.Work))
                .DistinctBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
                .OrderBy(item => _library.Get(item).Position ?? int.MaxValue)
                .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            string neighbor = visible[current + direction].Path;
            int from = fullOrder.FindIndex(item => StringComparer.OrdinalIgnoreCase.Equals(item.Path, work.Path));
            fullOrder.RemoveAt(from);
            int adjacent = fullOrder.FindIndex(item => StringComparer.OrdinalIgnoreCase.Equals(item.Path, neighbor));
            fullOrder.Insert(adjacent + (direction > 0 ? 1 : 0), work);
            Save(fullOrder.Select((item, position) => _library.Get(item) with { Position = position }).ToArray());
        }
        earlier.Click += (_, _) => Move(-1);
        later.Click += (_, _) => Move(1);
        var reorder = Stack(2, earlier, later);
        reorder.Orientation = Orientation.Horizontal;
        reorder.HorizontalAlignment = HorizontalAlignment.Right;
        reorder.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
        return Stack(4, tagPanel, reorder, notice);
    }

    private static async Task LoadOverviewAsync(ScenarioView work, ScrollViewer reader, StackPanel overview,
        Border illustration, CancellationToken cancellation)
    {
        try
        {
            var (bytes, variants) = await EngineClient.GetScenarioImageAsync(work.Path, cancellation);
            cancellation.ThrowIfCancellationRequested();
            var bitmap = await ScenarioDensityArt.NoticeAsync(bytes, variants);
            if (cancellation.IsCancellationRequested) return;
            if (bitmap is not null)
            {
                if (ScenarioArtViewport.Notice(bitmap) is { } legacy)
                    illustration.Child = legacy;
                else
                {
                    var image = new Image { MaxHeight = 116, MaxWidth = 164, Stretch = Stretch.Uniform };
                    ScenarioDensityArt.SetSource(image, bitmap);
                    illustration.Child = image;
                }
                illustration.Visibility = Visibility.Visible;
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
        catch (Exception error) { System.Diagnostics.Trace.TraceWarning("Could not show scenario image: {0}", error.Message); }

        if (!cancellation.IsCancellationRequested) reader.Content = overview;
    }

    private static TextBlock Line(string value, double size, FontRole role, SolidColorBrush? color = null)
    {
        var line = Text(value, size, color ?? Muted, role: role);
        line.TextWrapping = TextWrapping.NoWrap;
        line.TextTrimming = TextTrimming.CharacterEllipsis;
        return line;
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
