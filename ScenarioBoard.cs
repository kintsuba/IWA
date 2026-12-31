using CommunityToolkit.WinUI;
using System.Text.Json.Nodes;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Markup;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class ScenarioBoard : Grid
{
    internal FrameworkElement NotificationFooter { get; }
    private readonly CenteredEntry _search = new()
    {
        PlaceholderText = "作品を検索"
    };
    private readonly ComboBox _sort = PaperSelector("並び順");
    private readonly ListView _entries = new();
    private readonly ScanProgress _catalogLoadingBar = new("ScenarioScanProgress");
    private readonly StackPanel _catalogLoading = new() { VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed, Spacing = 4 };
    private readonly TextBlock _loadingProgress = Text("0件確認済み", 15, Muted, role: FontRole.Status);
    private readonly ScanProgress _detailCatalogLoadingBar = new("ScenarioDetailScanProgress");
    private readonly StackPanel _detailCatalogLoading = new() { VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed, Spacing = 4 };
    private readonly TextBlock _detailLoadingProgress = Text("0件確認済み", 15, Muted, role: FontRole.Status);
    private ViewportAnchor? _loadingAnchor;
    private readonly TextBlock _count = Text("", 16, Muted, role: FontRole.Status);
    private readonly TextBlock _status = Text("", 17, Muted, role: FontRole.Status);
    private readonly TextBlock _startStatus = Text("", 16, Muted, role: FontRole.Status);
    private readonly Button _up;
    private readonly Button _refreshCatalog = Button("シナリオを再確認", ButtonRole.Standard, accessibleName: "シナリオを再確認");
    private CancellationTokenSource? _scanRequest;
    private bool _catalogSupported;
    private bool _cachePagesSupported, _cacheScanActive;
    private int _scanProcessed;
    private string? _scanWarning;
    private readonly Button _entryAction = Button("詳細", ButtonRole.Standard);
    private readonly Button _partyCheckButton = Button("パーティー確認", ButtonRole.Standard);
    private readonly ScenarioPartyCheck _partyCheck;
    private readonly Border _detail = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly PreparedCatalogueConnection _preparedCatalogue;
    private bool _deferOpeningDetail;
    private Action? _deferredOpeningDetail;
    private ScenarioFolder? _folder;
    private Dictionary<string, ScenarioView> _knownWorks = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _missingWorks = new(StringComparer.OrdinalIgnoreCase);
    private ScenarioLibrary _library = new();
    private string? _libraryProblem;
    private string _directory = "";
    private readonly ScenarioNoticeCache _overviewCache = new();
    private readonly ScenarioArchiveDetails _archiveDetails = new();
    private CancellationTokenSource? _detailRequest;
    private object? _shownEntry;
    private bool _updatingList;
    private bool _compact;
    private bool _readingCompact;
    private bool _starting;
    private Action? _padBack;
    private readonly string? _startProblem;
    private readonly string _innPath;
    private readonly string? _editId;
    internal sealed record ReturnState(string Folder, int Scope, int Sort, string Query, string? Selected,
        double Offset, uint? Min, uint? Max, bool Unspecified);
    private ReturnState? _returnState;
    private readonly Action<InformantScreen.State, ReturnState>? _openInformant;
    private readonly Button _informantButton = Button("情報屋", ButtonRole.Standard, accessibleName: "情報屋");
    private ScenarioView? _initialWork;
    private readonly ScenarioView? _informantEvidence;
    private string? _staleEvidenceIdentity;
    private Action? _arrangePanes;


    private readonly ListFirstPerf _listPerf = new("board");

    internal ScenarioBoard(Action back, Func<ScenarioView, CancellationToken, Task> start, string? startProblem, FrameworkElement statusBar, string innPath, string? editId, InnView inn, ScenarioView? initialWork = null, ReturnState? returnState = null, Action<InformantScreen.State, ReturnState>? openInformant = null)
    {
        _listPerf.Mark("construct","poster",0,false); _preparedCatalogue = new(_lifetime.Token); _initialWork = initialWork; _informantEvidence = initialWork; _returnState = returnState; _openInformant = openInformant;
        _innPath = innPath;
        _editId = editId;
        _startProblem = startProblem;
        _partyCheck = new ScenarioPartyCheck(inn, () => TogglePartyCheck(false));
        _partyCheckButton.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetAutomationId(_partyCheckButton, "ScenarioPartyCheckToggle");
        AutomationProperties.SetName(_partyCheckButton, "パーティー確認");
        PadNavigation.Bind(_partyCheckButton, () => TogglePartyCheck(!_partyCheck.IsOpen));
        UpdatePartyCheckButton();
        _partyPrompt = new BoardPadPrompt(_partyCheckButton, PadAction.Log);
        ConfigureImport();
        StyleEntry(_search, 19);
        // Equal top and bottom insets for the input role; the left inset is for the search icon.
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
        AutomationProperties.SetHelpText(_search, "作品名・作者・タグで検索");
        AutomationProperties.SetName(_entries, "フォルダーとシナリオ");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_startStatus, AutomationLiveSetting.Polite);
        _sort.Items.Add("作品名順");
        _sort.Items.Add("対象レベル順");
        _sort.Items.Add("最近遊んだ順");
        ReserveCompactSelectorWidth(_sort);
        _sort.SelectedIndex = 0;
        _up = CompactIconButton(Symbol.Up, "上のフォルダーへ", () =>
        {
            if (_folder?.Parent is { } parent) OpenFolder(parent, _folder);
        });
        ConfigureSearch();
        _sort.SelectionChanged += (_, _) => { if (!_syncScope) RefreshRows(); };
        _entries.SelectionChanged += (_, _) => { if (!_updatingList) ShowSelectedEntry(); };
        _entries.LayoutUpdated += (_, _) => TryInitialPadFocus();
        _entries.ContextRequested += (_, args) =>
        {
            if (args.Handled || args.TryGetPosition(_entries, out var _) ||
                !BoardControlsEnabled || _libraryProblem is not null ||
                _entries.SelectedItem is not BoardEntry { Value: ScenarioView work } entry ||
                _entries.ContainerFromItem(entry) is not ListViewItem row) return;
            args.Handled = true;
            ShowMarkEditor(work, row);
        };

        var searchIcon = Icon(Symbol.Find);
        searchIcon.Foreground = Muted;
        searchIcon.HorizontalAlignment = HorizontalAlignment.Left;
        searchIcon.Margin = new Thickness(8, 0, 0, 0);
        searchIcon.VerticalAlignment = VerticalAlignment.Center;
        _searchGlyph = searchIcon;
        var searchField = new Grid();
        searchField.Children.Add(_search);
        searchField.Children.Add(searchIcon);
        _searchPadHint.HorizontalAlignment = HorizontalAlignment.Left;
        _searchPadHint.Margin = new Thickness(4, 0, 0, 0);
        searchField.Children.Add(_searchPadHint);
        SetupLevelFilter();
        AutomationProperties.SetLiveSetting(_count, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(this, "貼紙");
        var location = SetupScopeToolbar();
        var toolbar = new Grid { ColumnSpacing = 8 };
        toolbar.ColumnDefinitions.Add(new());
        toolbar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Put(toolbar, searchField, 0);
        Put(toolbar, _filterButton, 0, 1);
        if (_openInformant is not null) {
            toolbar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            SetHeaderActionContent(_informantButton, Symbol.Contact, "情報屋");
            _informantButton.Background = CaptionPaper;
            _informantButton.VerticalAlignment = VerticalAlignment.Stretch;
            PadNavigation.Bind(_informantButton, () => SwitchScope(Advanced));
            Put(toolbar, _informantButton, 0, 2);
        }
        var index = new Grid { RowSpacing = 4 };
        index.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        index.RowDefinitions.Add(new RowDefinition());
        index.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Put(index, Stack(8, toolbar, location, _catalogLoadingBar), 0);
        AutomationProperties.SetAutomationId(_loadingProgress, "ScenarioLoadProgress");
        _catalogLoading.Children.Add(LoadingCaption(_loadingProgress));
        var listing = new Grid();
        listing.Children.Add(_entries);
        listing.Children.Add(_catalogLoading);
        Put(index, listing, 1);
        Put(index, _status, 2);
        _status.Visibility = Visibility.Collapsed;
        _status.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
            _status.Visibility = _status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible);

        var spread = new Grid();
        spread.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star) });
        spread.ColumnDefinitions.Add(new ColumnDefinition());
        spread.RowDefinitions.Add(new RowDefinition());
        spread.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var indexPage = new Border { Padding = new Thickness(16, 12, 16, 12), Child = index };
        var backToList = CompactIconButton(Symbol.Back, "一覧に戻る");
        backToList.HorizontalAlignment = HorizontalAlignment.Left;
        _detailBackPrompt = new BoardPadPrompt(backToList, PadAction.Back);
        var compactDetail = new Grid { RowSpacing = 8 };
        compactDetail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        compactDetail.RowDefinitions.Add(new RowDefinition());
        Put(compactDetail, backToList, 0);
        AutomationProperties.SetAutomationId(_detailLoadingProgress, "ScenarioDetailLoadProgress");
        _detailCatalogLoading.Children.Add(_detailCatalogLoadingBar);
        _detailCatalogLoading.Children.Add(LoadingCaption(_detailLoadingProgress));
        var detailContent = new Grid { Children = { _detail, _detailCatalogLoading } };
        Put(compactDetail, detailContent, 1);
        var detailPage = new Border { BorderBrush = Edge, BorderThickness = new Thickness(1, 0, 0, 0), Padding = indexPage.Padding, Child = compactDetail };
        Put(spread, indexPage, 0);
        Put(spread, detailPage, 0, 1);
        Put(spread, _partyCheck, 1, 0);
        void ArrangePanes()
        {
            bool wasCompact = _compact;
            double minList = Math.Max(350, ResponsiveLayout.TextWidth(FontRole.Input, 16) * 20);
            double minDetail = Math.Max(360, ResponsiveLayout.TextWidth(FontRole.Body, 16) * 20);
            _compact = !ResponsiveLayout.CanSplit(this, spread.ActualWidth, minList, minDetail, 32);
            if (!wasCompact && _compact && XamlRoot is { } root)
            {
                var focus = FocusManager.GetFocusedElement(root) as DependencyObject;
                if (focus is not null && PadNavigation.Within(focus, detailPage)) _readingCompact = true;
                else if (focus is not null && PadNavigation.Within(focus, indexPage)) _readingCompact = false;
            }
            // Extra width belongs primarily to the document; the list retains enough room for long titles.
            spread.ColumnDefinitions[0].Width = _compact ? new GridLength(1, GridUnitType.Star)
                : new GridLength(Math.Clamp(spread.ActualWidth * .46, minList, Math.Max(minList, 1100)));
            spread.ColumnDefinitions[1].Width = _compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            Grid.SetColumn(detailPage, _compact ? 0 : 1);
            // The existing list/detail navigation is unchanged. The drawer takes
            // space from the list at wide widths, and from the current viewport
            // at narrow widths, without changing which entry or tab is open.
            // Use the full width for the drawer before the board itself needs
            // to switch to its existing single-pane navigation.
            bool compactDrawer = _compact || ResponsiveLayout.Width(this, spread.ActualWidth) < ResponsiveLayout.LargeWidth;
            Grid.SetRowSpan(detailPage, compactDrawer ? 1 : 2);
            Grid.SetColumnSpan(_partyCheck, compactDrawer ? 2 : 1);
            _partyCheck.Fit(spread.ActualHeight, compactDrawer, _compact);
            indexPage.Visibility = _compact && _readingCompact ? Visibility.Collapsed : Visibility.Visible;
            detailPage.Visibility = !_compact || _readingCompact ? Visibility.Visible : Visibility.Collapsed;
            backToList.Visibility = _compact ? Visibility.Visible : Visibility.Collapsed;
            compactDetail.RowSpacing = _compact ? 8 : 0;
            UpdateDetailLoading();
            UpdateEntryAction();
            UpdateBoardBackPrompts();
        }
        _arrangePanes = ArrangePanes;
        void OpenEntry(object? entry)
        {
            if (_searchPending || _utilityRecordBusy) return;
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
            if ((args.OriginalSource as DependencyObject)?.FindAscendantOrSelf<ListViewItem>() is not { } item ||
                _entries.ItemFromContainer(item) is not BoardEntry entry) return;
            args.Handled = true;
            _entries.SelectedItem = entry;
            OpenEntry(entry.Value);
        }), handledEventsToo: true);
        _entries.AddHandler(KeyDownEvent, new KeyEventHandler((_, args) =>
        {
            if (args.Key != Windows.System.VirtualKey.Enter || _entries.SelectedItem is not BoardEntry entry) return;
            args.Handled = true;
            OpenEntry(entry.Value);
        }), handledEventsToo: true);
        PadNavigation.Bind(_entryAction, async () =>
        {
            if (_starting || _importing || _loading || _searchPending || _utilityRecordBusy) return;
            if (_shownEntry is not ScenarioView work || (_compact && !_readingCompact))
            {
                OpenEntry(_shownEntry);
                return;
            }
            if (StartProblem(work) is not null) return;
            var cancellation = _lifetime.Token;
            _starting = true;
            bool recheck = false;
            UpdateBoardControls();
            backToList.IsEnabled = false;
            UpdateEntryAction();
            try { await start(EvidenceVersion(work), cancellation); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception error)
            {
                if (!cancellation.IsCancellationRequested)
                    NotificationHost.Report(this, L.Format("Error.Start", ErrorMessages.Describe(error)), InfoBarSeverity.Error, error: error);
                recheck = error is EngineFailure { Code: "scenario.source_changed" };
                if (recheck && !cancellation.IsCancellationRequested) SourceChanged(work);
            }
            finally
            {
                _starting = false;
                UpdateBoardControls();
                backToList.IsEnabled = true;
                UpdateEntryAction();
            }
            if (recheck && !cancellation.IsCancellationRequested)
                await LoadAsync(preserveFolder: true, changedPaths: [work.Path]);
        });
        void ReturnToList()
        {
            if (_utilityRecordBusy) return;
            _readingCompact = false;
            ArrangePanes();
            _entries.Focus(FocusState.Programmatic);
        }
        _returnToList = ReturnToList;
        PadNavigation.Bind(backToList, ReturnToList);
        _entries.IsTabStop = true;
        PadNavigation.Register(_entries, () =>
        {
            if (_starting || _importing || _loading || _searchPending || _utilityRecordBusy ||
                _entries.SelectedItem is not BoardEntry entry) return;
            if (entry.Value is ScenarioFolder || _compact)
            {
                OpenEntry(entry.Value);
                return;
            }
            PadNavigation.Activate(_entryAction);
        }, "scenario-list");
        _padBack = () =>
        {
            if (_starting || _importing || _utilityRecordBusy) return;
            if (_padSortMenu?.IsOpen == true) { _sortMenu.Hide(); return; }
            if (_moreActions.Flyout.IsOpen) { _moreActions.Flyout.Hide(); return; }
            if (_filterOpen) { _levelFlyout.Hide(); return; }
            if (_markFlyout is { } mark) { mark.Hide(); return; }
            if (_partyCheck.IsOpen) { TogglePartyCheck(false); return; }
            if (_compact && _readingCompact) ReturnToList();
            else back();
        };
        spread.SizeChanged += (_, _) => ArrangePanes();
        _partyCheck.SizeChanged += (_, _) => _partyCheck.RevealSelection();
        var backButton = CompactIconButton(Symbol.Back, initialWork is null ? "宿へ戻る" : "情報屋へ戻る", () => { if (!_starting && !_importing && !_utilityRecordBusy) back(); });
        _backPrompt = new BoardPadPrompt(backButton, PadAction.Back);
        _entryAction.HorizontalAlignment = HorizontalAlignment.Right;
        _entryPrompt = new BoardPadPrompt(_entryAction, PadAction.Accept);
        _startStatus.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
        {
            _startStatus.Visibility = _startStatus.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        });
        var footer = Footer(Stack(5, _startStatus,
            Row(_partyCheckButton, new Grid(), _entryAction)));
        footer.Background = FooterPaper;
        NotificationFooter = footer;
        var board = new Grid();
        board.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        board.RowDefinitions.Add(new RowDefinition());
        board.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        PadNavigation.Bind(_refreshCatalog, async () => await LoadAsync(preserveFolder: true, force: true));
        var headerActions = Stack(8, _refreshCatalog, _importButton);
        headerActions.Orientation = Orientation.Horizontal;
        SetHeaderActionContent(_refreshCatalog, Symbol.Refresh, "シナリオを再確認");
        SetHeaderActionContent(_importButton, Symbol.Add, "シナリオを追加");
        var header = SetupBoardHeader(backButton, headerActions);
        Put(board, IndexHeader(header), 0);
        Put(board, spread, 1);
        Put(board, footer, 2);
        Children.Add(new PageViewport(IndexPage(board), statusBar));

        var escape = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, args) =>
        {
            args.Handled = true;
            if (_importing || _utilityRecordBusy) return;
            if (_padSortMenu?.IsOpen == true) { _sortMenu.Hide(); return; }
            if (_moreActions.Flyout.IsOpen) { _moreActions.Flyout.Hide(); return; }
            if (_filterOpen) { _levelFlyout.Hide(); return; }
            if (_markFlyout is { } mark) { mark.Hide(); return; }
            if (_partyCheck.IsOpen) { TogglePartyCheck(false); return; }
            if (!_starting && _compact && _readingCompact) ReturnToList();
            else back();
        };
        KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        KeyboardAccelerators.Add(escape);
        SetCatalogLoading(true);
        UpdateImportControls();
        Loaded += async (_, _) =>
        {
            NumericDisplay.OperationModeChanged += UpdateScenarioEditorMode;
            await LoadAsync();
        };
        Unloaded += (_, _) =>
        {
            NumericDisplay.OperationModeChanged -= UpdateScenarioEditorMode;
            if (_editorMenu?.IsOpen == true) _editorMenu.Hide();
            _markFlyout?.Hide();
            StopCatalogWatcher();
            _scanRequest?.Cancel();
            _searchTimer?.Stop();
            InvalidateRowCandidates();
            _overviewCache.Clear();
            _lifetime.Cancel();
            _ = _preparedCatalogue.DisposeUnusedAsync();
            _deferredOpeningDetail=null;
            _lifetime.Dispose();
            CancelDetail();
            _ = _archiveDetails.DisposeAsync();
        };
    }

    private void TogglePartyCheck(bool open)
    {
        if (open && (!_partyCheck.HasMembers || _starting || _importing)) return;
        _partyCheck.SetOpen(open);
        UpdatePartyCheckButton();
        UpdateBoardBackPrompts();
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
            // The visible Mincho caption and chevron sit slightly above the controller icon.
            RenderTransform = new TranslateTransform { Y = 1 },
            Opacity = _partyCheck.HasMembers ? 1 : .50, Children = { label, arrow } };
        _partyPrompt?.ReplaceContent(_partyCheckButton.Content);
        AutomationProperties.SetItemStatus(_partyCheckButton, _partyCheck.IsOpen ? "表示中" : "非表示");
    }

    private async Task LoadAsync(bool preserveFolder = false, bool force = false, string[]? changedPaths = null)
    {
        _scanRequest?.Cancel();
        var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _scanRequest = request;
        var cancellation = request.Token;
        EngineConnection? connection = null;
        bool handedOff = false;
        Dictionary<string, ScenarioView>? cachedFallback = null;
        // A negotiated cache scan leaves the current view usable; older engines
        // retain their verified-before-display loading behaviour.
        if (!preserveFolder)
        {
            StopContentSearch();
            _termCache = new();
        }
        else if (force || changedPaths is { Length: > 0 })
            InvalidateContentSearch(force, changedPaths);
        _cacheScanActive = preserveFolder && _cachePagesSupported && _folder is not null;
        SetCatalogLoading(!_cacheScanActive);
        _searchTimer?.Stop();
        _scanProcessed = 0;
        _scanWarning = null;
        UpdateImportControls();
        if (!preserveFolder) { _folder = null; _knownWorks.Clear(); _missingWorks.Clear(); RefreshRows(); }
        else if (_cacheScanActive && _restartContent && _contentQuery is not null) RefreshRows(useAppliedQuery: true);
        _count.Text = "";
        UpdateScanStatus();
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
            if (!preserveFolder || _folder is null || _libraryProblem is not null)
                _library = library ?? _library;
            InvalidateRowCandidates();
            if (force || changedPaths is { Length: > 0 }) _overviewCache.Clear();
            _libraryProblem = library is null ? "お気に入りと履歴を読み込めませんでした。" : null;
            var bookmarks = _library.Entries.ToArray();
            var additional = bookmarks.Select(b => b.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            _listPerf.Mark("load_start","poster",0,false);
            connection = await _preparedCatalogue.TakeAsync(cancellation);
            _listPerf.Mark("engine_ready","poster",0,false);
            bool incremental = _catalogSupported = connection.HasCapability("scenario_catalog");
            _cachePagesSupported = connection.HasCapability(ScenarioCachePages.Capability);
            if (_cachePagesSupported)
            {
                if (!exists) _scanWarning = "設定画面でシナリオの保存先を確認してください。";
                if (exists) StartCatalogWatcher(directory);
                await PollCachePagesAsync(connection, request, exists ? directory : null, additional, force, changedPaths);
                return;
            }
            if (!incremental) additional = await Task.Run(() => additional.Where(File.Exists).ToArray(), cancellation);
            var args = new JsonObject { ["command"] = incremental ? "scenario_scan_begin" : "list", ["inn_path"] = _innPath,
                ["additional_paths"] = System.Text.Json.JsonSerializer.SerializeToNode(additional) };
            if (exists) args["directory"] = directory;
            if (_editId is not null) args["edit_id"] = _editId;
            if (incremental)
            {
                args["force"] = force;
                if (changedPaths is { Length: > 0 }) args["changed_paths"] = System.Text.Json.JsonSerializer.SerializeToNode(changedPaths);
            }
            // Do not cancel a JSON-line exchange that has already been sent.
            var reply = await connection.RequestAsync(args, CancellationToken.None);
            cancellation.ThrowIfCancellationRequested();
            var rows = await Task.Run(() => EngineClient.ReadScenarioRows(reply["scenarios"]), cancellation);
            cancellation.ThrowIfCancellationRequested();
            var pending = rows.DistinctBy(w => w.Identity, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(w => w.Identity, StringComparer.OrdinalIgnoreCase);
            if (!exists) _scanWarning = "設定画面でシナリオの保存先を確認してください。";
            if (!incremental)
            {
                PublishCatalog(pending, new(_missingWorks, StringComparer.OrdinalIgnoreCase), force, changedPaths);
                return;
            }

            // The first response is cached metadata, not a verified listing.
            // Hold a copy only on first open, so a failed scan can still show
            // the cached list rather than the incomplete incoming batch.
            if (_folder is null && pending.Count > 0)
                cachedFallback = new(pending, StringComparer.OrdinalIgnoreCase);
            if (exists) StartCatalogWatcher(directory);
            ulong id = reply["scan_id"]!.GetValue<ulong>();
            handedOff = true;
            await PollCatalogAsync(connection, request, id, pending, force, changedPaths, cachedFallback);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) { ReportScanFailure(error, cancellation, cachedFallback); }
        finally
        {
            if (!handedOff)
            {
                if (connection is not null) await connection.DisposeAsync();
                if (ReferenceEquals(_scanRequest, request)) _scanRequest = null;
                request.Dispose();
            }
        }
    }

    private async Task PollCachePagesAsync(EngineConnection connection, CancellationTokenSource request,
        string? directory, string[] additional, bool force, string[]? changedPaths)
    {
        var cancellation = request.Token;
        var pending = new Dictionary<string, ScenarioView>(_knownWorks, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var missing = new HashSet<string>(_missingWorks, StringComparer.OrdinalIgnoreCase);
        var redrawn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool changed = false, failed = false, snapshotReady = false;
        long lastPublish = 0;
        _cacheScanActive = true;
        if (!_loading) UpdateScanStatus();
        var begin = ScenarioCachePages.Begin(directory, additional, _innPath, _editId, ["poster"], "poster", force, changedPaths);
        bool listFirst = connection.HasCapability(ScenarioCachePages.ListCapability);
        if(listFirst)begin["list_first"]=true;
        bool listComplete=false;
        await foreach (var page in ScenarioCachePages.ReadAsync(connection, begin, cancellation))
        {
            cancellation.ThrowIfCancellationRequested();
            while ((_starting || _importing) && !cancellation.IsCancellationRequested) await Task.Delay(50, cancellation);
            foreach (var key in page.Removed)
            {
                changed |= pending.Remove(key);
                missing.Add(key); seen.Remove(key);
            }
            foreach (var record in page.Records)
            {
                var work = record.Work;
                seen.Add(work.Identity);
                if (!pending.TryGetValue(work.Identity, out var old) || old != work)
                {
                    pending[work.Identity] = work;
                    changed = true;
                }
                missing.Remove(work.Identity);
            }
            _scanProcessed = page.Processed;
            failed |= page.Errors || page.Complete && page.Unconfirmed > 0;
            if (failed) _scanWarning = "確認できなかったシナリオがあります。";
            else if (!page.Persistent) _scanWarning = "シナリオ一覧の保存済みデータを更新できませんでした。";
            if (page.Complete && !failed)
            {
                foreach (var key in pending.Keys.Where(key => !seen.Contains(key)).ToArray())
                {
                    pending.Remove(key); missing.Add(key); changed = true;
                }
            }
            long now = Environment.TickCount64;
            bool snapshotFinished = page.SnapshotDone && !snapshotReady;
            snapshotReady |= page.SnapshotDone;
            if(listFirst && snapshotFinished)
            {
                int delivered=pending.Values.Count(w=>seen.Contains(w.Identity)&&w.RequirementsMet==true&&!w.Unreadable);
                listComplete=page.ListDone&&page.ListComplete&&page.ListMissing==0&&delivered==page.ListWorks;
                _listPerf.Mark("snapshot_end","poster",delivered,listComplete);
            }
            bool publish=listFirst ? snapshotFinished || snapshotReady && changed && (page.Complete || now-lastPublish>=350) || page.Complete && (_folder is null || _initialWork is not null || _returnState is not null || changedPaths is { Length: > 0 })
                : page.Complete || snapshotFinished && (_initialWork is not null || _returnState is not null) || changed && (_loading || now-lastPublish>=150);
            if (publish)
            {
                bool initial = _folder is null;
                bool selectedChanged = (_shownEntry is ScenarioView selected &&
                    (!pending.TryGetValue(selected.Identity, out var current) || selected != current));
                // A loose work can replace artwork or a document without
                // changing Summary metadata. Redraw its current detail once,
                // after the watcher-triggered scan verifies that source.
                bool redraw = selectedChanged || page.Complete && _shownEntry is ScenarioView active &&
                    !redrawn.Contains(active.Identity) && changedPaths?.Contains(active.Path, StringComparer.OrdinalIgnoreCase) == true;
                if (redraw && _shownEntry is ScenarioView shown) redrawn.Add(shown.Identity);
                _knownWorks = new(pending, StringComparer.OrdinalIgnoreCase);
                _missingWorks = new(missing, StringComparer.OrdinalIgnoreCase);
                if (page.Complete) _cacheScanActive = false;
                if (_loading && (pending.Count > 0 || page.Complete || listFirst && listComplete))
                {
                    SetCatalogLoading(false);
                    UpdateImportControls();
                }
                _deferOpeningDetail=listFirst&&initial&&_initialWork is null&&_returnState is null;
                try
                {
                    ApplyCatalogRows(initial, page.Complete || listFirst && listComplete, initial || _visibleRows.Count == 0 || selectedChanged,
                        redraw: redraw, snapshotReady: snapshotReady);
                }
                finally { _deferOpeningDetail=false; }
                if(listFirst)_listPerf.Ready(DispatcherQueue,"poster",pending.Count,listComplete||page.Complete&&!failed);
                if(_deferredOpeningDetail is { } show)
                {
                    _deferredOpeningDetail=null;
                    DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>show());
                }
                _loadingAnchor = null;
                lastPublish = now; changed = false;
            }
            UpdateScanStatus();
            if (page.Complete)
            {
                if(listFirst)
                {
                    _listPerf.Mark("validation_end","poster",pending.Count,!failed);
                    if (!publish && !listComplete && !failed)
                        _listPerf.Ready(DispatcherQueue,"poster",pending.Count,true, applied:false);
                }
                FinishCatalogLoading(); return;
            }
        }
    }

    private void ReportScanFailure(Exception error, CancellationToken cancellation, Dictionary<string, ScenarioView>? cachedFallback)
    {
        if (cancellation.IsCancellationRequested) return;
        _cacheScanActive = false;
        _scanWarning = L.Format("Error.BoardLoad", ErrorMessages.Describe(error));
        if (_folder is null && cachedFallback is not null)
        {
            _knownWorks = cachedFallback;
            ApplyCatalogRows(initial: true, complete: false, allowFirst: true);
        }
        else RefreshRows(useAppliedQuery: false);
        FinishCatalogLoading();
    }

    private async Task PollCatalogAsync(EngineConnection connection, CancellationTokenSource request, ulong id,
        Dictionary<string, ScenarioView> pending, bool force, string[]? changedPaths, Dictionary<string, ScenarioView>? cachedFallback)
    {
        var cancellation = request.Token;
        var missing = new HashSet<string>(_missingWorks, StringComparer.OrdinalIgnoreCase);
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                await Task.Delay(100, cancellation);
                while (_starting && !cancellation.IsCancellationRequested) await Task.Delay(100, cancellation);
                var reply = await connection.RequestAsync(new() { ["command"] = "scenario_scan_poll", ["scan_id"] = id }, CancellationToken.None);
                cancellation.ThrowIfCancellationRequested();
                var delta = await Task.Run(() => EngineClient.ReadScenarioRows(reply["upsert"]), cancellation);
                cancellation.ThrowIfCancellationRequested();
                var removed = reply["remove"]!.AsArray();
                foreach (var item in removed)
                {
                    string path = item!["path"]!.GetValue<string>();
                    string key = ScenarioView.IdentityFor(path, item["archive_member"]?.GetValue<string>());
                    pending.Remove(key);
                    missing.Add(key);
                }
                foreach (var work in delta) pending[work.Identity] = work;
                _scanProcessed = reply["processed"]!.GetValue<int>();
                if (reply["errors"] is JsonArray errors && errors.Count > 0)
                {
                    _scanWarning = "確認できなかったシナリオがあります。";
                    foreach (var error in errors) System.Diagnostics.Trace.TraceWarning("Scenario scan: {0}", error);
                }
                bool complete = reply["complete"]!.GetValue<bool>();
                if (!complete)
                {
                    UpdateScanStatus();
                    continue;
                }
                PublishCatalog(pending, missing, force, changedPaths);
                return;
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) { ReportScanFailure(error, cancellation, cachedFallback); }
        finally
        {
            try { await connection.RequestAsync(new() { ["command"] = "scenario_scan_cancel", ["scan_id"] = id }, CancellationToken.None); }
            catch (Exception error) { System.Diagnostics.Trace.TraceWarning("Scenario scan close: {0}", error.Message); }
            await connection.DisposeAsync();
            if (ReferenceEquals(_scanRequest, request)) _scanRequest = null;
            request.Dispose();
        }
    }

    private void PublishCatalog(Dictionary<string, ScenarioView> pending, HashSet<string> missing, bool force, string[]? changedPaths)
    {
        bool initial = _folder is null;
        bool allowFirst = initial || _visibleRows.Count == 0;
        bool redraw = (_entries.SelectedItem as BoardEntry)?.Value is ScenarioView selected &&
            (force || changedPaths?.Contains(selected.Path, StringComparer.OrdinalIgnoreCase) == true);
        _knownWorks = pending;
        _missingWorks = missing;
        ApplyCatalogRows(initial, complete: true, allowFirst, redraw);
        FinishCatalogLoading();
    }

    private void ApplyCatalogRows(bool initial, bool complete, bool allowFirst, bool redraw = false, bool snapshotReady = false)
    {
        var selected = (_entries.SelectedItem as BoardEntry)?.Value;
        string? folderPath = _folder?.DirectoryPath;
        var folder = ScenarioFolder.FromListing(_directory, _knownWorks.Values.Where(w => w.RequirementsMet == true || w.Unreadable));
        // Do not stat every bookmark on the UI thread for each incoming batch.
        _missingWorks.RemoveWhere(key => _knownWorks.ContainsKey(key));
        if (complete && _catalogSupported && _scanWarning is null)
            _missingWorks = _library.Entries.Where(b => !_knownWorks.ContainsKey(b.Identity)).Select(b => b.Identity).ToHashSet(StringComparer.OrdinalIgnoreCase);
        else if (complete && !_catalogSupported)
            _missingWorks = _library.Entries.Where(b => !_knownWorks.ContainsKey(b.Identity) && !File.Exists(b.Path)).Select(b => b.Identity).ToHashSet(StringComparer.OrdinalIgnoreCase);
        InvalidateRowCandidates();
        _folder = initial ? folder : FindFolder(folder, folderPath) ?? folder;
        if ((complete || snapshotReady) && _returnState is { } saved && (complete || saved.Selected is null ||
            saved.Selected.StartsWith("folder:", StringComparison.Ordinal) && FindFolder(folder, saved.Selected[7..]) is not null ||
            _knownWorks.Values.Any(w => "work:" + w.Identity == saved.Selected)))
        {
            _returnState = null;
            _folder = FindFolder(folder, saved.Folder) ?? folder;
            _scope = Math.Clamp(saved.Scope,0,2);
            _appliedLevel = new(saved.Unspecified ? LevelMode.Unspecified :
                saved.Min.HasValue || saved.Max.HasValue ? LevelMode.Range : LevelMode.Any, saved.Min,saved.Max);
            _syncScope = true;
            _scopeTabs.SelectedItem = _scopeTabs.Items[_scope]; _collection.SelectedIndex = _scope;
            _sort.SelectedIndex = Math.Clamp(saved.Sort,0,2); _search.Text = saved.Query;
            _syncScope = false;
            object? preferred = saved.Selected is null ? null :
                saved.Selected.StartsWith("folder:",StringComparison.Ordinal) ? FindFolder(folder,saved.Selected[7..]) :
                _knownWorks.Values.FirstOrDefault(w => "work:" + w.Identity == saved.Selected);
            RefreshRows(preferred,preserveViewport:false);
            UpdateFilterIndicator();
            DispatcherQueue.TryEnqueue(()=>EntriesScroll()?.ChangeView(null,saved.Offset,null,true));
        }
        else if ((complete || snapshotReady) && _initialWork is { } requested)
        {
            ScenarioFolder? FindContaining(ScenarioFolder candidate)
            {
                if (candidate.Scenarios.Any(w => w.Identity == requested.Identity && w.ArchiveRevision == requested.ArchiveRevision &&
                    (requested.PosterVersion is null || w.PosterVersion == requested.PosterVersion))) return candidate;
                return candidate.Folders.Values.Select(FindContaining).FirstOrDefault(f => f is not null);
            }
            var containing = FindContaining(folder);
            if (containing is not null)
            {
                _initialWork = null;
                var work = containing.Scenarios.First(w => w.Identity == requested.Identity);
                OpenFolder(containing, work);
                _readingCompact = true;
                _arrangePanes?.Invoke();
            }
            else if (complete)
            {
                _initialWork = null;
                _folder = folder;
                RefreshRows(selectFirstWhenMissing: false);
                NotificationHost.Report(this, "収録作品の移動・更新、または閲覧条件を確認してください。", InfoBarSeverity.Warning);
            }
            else RefreshRows(selected, preserveViewport: true, selectFirstWhenMissing: allowFirst);
        }
        else if (initial) OpenFolder(folder);
        else RefreshRows(selected, redraw: redraw, preserveViewport: true, selectFirstWhenMissing: allowFirst);
        UpdateScanStatus();
    }

    private void UpdateScanStatus()
    {
        if (_loading)
        {
            _loadingProgress.Text = _detailLoadingProgress.Text = $"{_scanProcessed}件確認済み";
            _status.Visibility = Visibility.Collapsed;
            return;
        }
        if (_cacheScanActive)
        {
            const string operation = "シナリオの変更を確認中…";
            _catalogLoadingBar.Show(operation);
            if (_compact && _readingCompact) _detailCatalogLoadingBar.Show(operation);
            _count.Text = $"{_visibleRows.Count}件・確認中";
            if (_visibleRows.Count == 0 && _contentStatus.Length == 0) _status.Text = "";
            return;
        }
        // A verification-only final page may intentionally leave the virtual
        // collection untouched. Its temporary count suffix must still end.
        _count.Text = $"{_visibleRows.Count}件";
        if (_scanWarning is { } warning)
        {
            _status.Text = "";
            NotificationHost.Report(this, warning, InfoBarSeverity.Warning, onceKey: "catalog:" + warning);
        }
        _status.Visibility = _status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private const string LoadingMessage = "シナリオを読み込んでいます…";

    private static Grid LoadingCaption(TextBlock progress)
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new());
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var message = Text(LoadingMessage, 15, Muted, role: FontRole.Status);
        message.TextWrapping = TextWrapping.NoWrap;
        message.TextTrimming = TextTrimming.CharacterEllipsis;
        Put(row, message, 0);
        Put(row, progress, 0, 1);
        return row;
    }

    private void SetCatalogLoading(bool loading)
    {
        if (loading && !_loading) _loadingAnchor = CaptureViewport();
        _loading = loading;
        _entries.Visibility = loading ? Visibility.Collapsed : Visibility.Visible;
        _catalogLoading.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        if (loading) _catalogLoadingBar.Show(LoadingMessage);
        else _catalogLoadingBar.Finish();
        UpdateDetailLoading();
    }

    private void UpdateDetailLoading()
    {
        _detail.Visibility = _loading ? Visibility.Collapsed : Visibility.Visible;
        bool show = _loading && _compact && _readingCompact;
        _detailCatalogLoading.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) _detailCatalogLoadingBar.Show(LoadingMessage);
        else if (_cacheScanActive && _compact && _readingCompact) _detailCatalogLoadingBar.Show("シナリオの変更を確認中…");
        else _detailCatalogLoadingBar.Finish();
    }

    private void FinishCatalogLoading()
    {
        _cacheScanActive = false;
        SetCatalogLoading(false);
        _loadingAnchor = null;
        UpdateImportControls();
        UpdateScanStatus();
        if (PadInitialFocus) DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, TryInitialPadFocus);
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
        _composingSearch = false;
        if (_search.Text.Length > 0) _search.Text = "";
        RefreshRows(preferred, preserveViewport: false);
    }

    private void RefreshRows(object? preferred = null, bool redraw = false, bool preserveViewport = true,
        bool selectFirstWhenMissing = true, bool useAppliedQuery = false)
    {
        long perfStarted = _boardPerfLog is null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
        int generation = ++_viewportGeneration;
        var selected = preferred ?? (_entries.SelectedItem as BoardEntry)?.Value;
        var anchor = preserveViewport ? _loadingAnchor ?? CaptureViewport() : default;
        string query = useAppliedQuery && _searchPending ? _appliedQuery : CurrentQuery();
        bool folderView = _scope == 0;
        int target = _searchTarget.SelectedIndex;
        bool searchContents = _scope == Advanced && query.Length > 0 && (target == 0 || target >= 5);
        if (!searchContents || _folder is null) StopContentSearch();
        UpdateScopeIndicatorIfChanged();
        var rows = new List<BoardEntry>();
        if (_folder is { } folder)
        {
            bool filtered = query.Length > 0 || _appliedLevel.Mode != LevelMode.Any;
            if (folderView && !filtered)
                foreach (var subfolder in folder.Folders.Values.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
                    rows.Add(new(subfolder, Symbol.Folder, subfolder.Name, $"{subfolder.Count}件"));
            var candidates = GetCandidates(folder, filtered);
            if (_scope == Advanced)
            {
                var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (searchContents) EnsureContentSearch(candidates, query, words, target);
                foreach (var item in candidates)
                    if (item.MatchesAll(words, target, _appliedLevel) ||
                        (searchContents && _contentMatches.Contains(item.Work.Identity))) rows.Add(item.Row);
            }
            else rows.AddRange(candidates.Where(item => item.Matches(query, _appliedLevel)).Select(item => item.Row));
            _count.Text = $"{rows.Count}件";
            _status.Text = rows.Count == 0
                ? filtered ? "条件に一致するシナリオがありません。" : "表示するシナリオがありません。"
                : "";
            if (searchContents && _contentStatus.Length > 0) _status.Text = _contentStatus;
            else if (_scope == Advanced && (target is >= 5 and <= 7 || (target == 0 && _contentMatches.Count > 0)) &&
                (rows.Count > 0 || !filtered))
                _status.Text = "作品内のカードは入手できない場合があります。";
        }
        else
        {
            _count.Text = "0件";
            InvalidateCatalogViews();
        }
        long perfPrepared = perfStarted == 0 ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
        _updatingList = true;
        bool changed;
        BoardEntry? next;
        try
        {
            changed = ApplyVisibleRows(rows);
            next = _visibleRows.FirstOrDefault(item => SameRow(item.Value, selected)) ??
                (selectFirstWhenMissing ? _visibleRows.FirstOrDefault() : null);
            if (!ReferenceEquals(_entries.SelectedItem, next)) _entries.SelectedItem = next;
        }
        finally { _updatingList = false; }
        ShowSelectedEntry(redraw);
        // A no-op result still ends the pending query and reenables the action.
        // Avoid restyling the unchanged footer just to update its enabled state.
        _entryAction.IsEnabled = !_starting && !_importing && !_loading && !_searchPending &&
            (_shownEntry is not ScenarioView work || (_compact && !_readingCompact) || StartProblem(work) is null);
        UpdateScanStatus();
        if ((changed || _loadingAnchor is not null) && preserveViewport) RestoreViewport(anchor, next, generation);
        else if (changed)
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_viewportGeneration != generation || _lifetime.IsCancellationRequested) return;
                if (preferred is not null && next is not null) _entries.ScrollIntoView(next, ScrollIntoViewAlignment.Leading);
                else EntriesScroll()?.ChangeView(null, 0, null, true);
            });
        LogBoardPerformance(perfStarted, perfPrepared, rows.Count, changed);
    }

    private static Button ToolbarIcon(Symbol symbol, string label)
    {
        var button = SquareIconButton(label, ButtonRole.Standard);
        button.MinWidth = button.Width = button.MinHeight = button.Height = 44;
        button.Content = Icon(symbol);
        button.Background = CaptionPaper;
        return button;
    }

    private sealed record BoardEntry(object Value, Symbol Symbol, string Name, string Metadata);

    private Grid BuildRow(BoardEntry entry)
    {
        FrameworkElement icon;
        if (entry.Value is ScenarioView work) icon = RowMark(work);
        else
        {
            var folder = Icon(entry.Symbol);
            folder.Foreground = AccentText;
            icon = folder;
        }
        var title = Line(entry.Name, 19, FontRole.ListItem, Ink);
        var detail = Line(entry.Metadata, 15, FontRole.ListDetail);
        if (entry.Value is ScenarioView duplicate && duplicate.ArchiveLocation is { } archiveName && entry.Metadata.Contains(archiveName, StringComparison.Ordinal))
            detail.MaxWidth = 180;
        title.Margin = new Thickness(0, 2, 0, 2);
        CenterScenarioRowLabel(title);
        CenterScenarioRowLabel(detail);
        var row = Row(icon, title, detail);
        return row;
    }

    // Keep both the list and its mark-editor preview aligned by visible ink,
    // including when the list-item font size is increased.
    private static void CenterScenarioRowLabel(TextBlock title) =>
        title.RenderTransform = new TranslateTransform { Y = title.FontSize * (title.FontFamily.Source == "Yu Mincho" ? .215 : -.10) };

    private void CancelDetail()
    {
        _detailRequest?.Cancel();
        _detailRequest?.Dispose();
        _detailRequest = null;
    }

    private void ShowSelectedEntry(bool redraw = false)
    {
        object? selected = (_entries.SelectedItem as BoardEntry)?.Value;
        if (!redraw && (ReferenceEquals(_shownEntry, selected) ||
            _shownEntry is ScenarioView before && selected is ScenarioView after && before == after)) return;
        if (!_compact) _readingCompact = false;
        if (!ReferenceEquals(_shownEntry, selected)) _startStatus.Text = "";
        _shownEntry = selected;
        CancelDetail();
        if (_deferOpeningDetail && selected is ScenarioView first)
        {
            // The initial selection is valid immediately; build its richer
            // overview after the virtual list has had its first input turn.
            _detail.Child = Stack(6,Heading(first.Name,29),Text(first.Description??"",19,QuestInk));
            UpdateEntryAction();
            _deferredOpeningDetail=()=>
            {
                if(_lifetime.IsCancellationRequested||!ReferenceEquals(_shownEntry,first)||_detailRequest is not null)return;
                _detail.Child=BuildQuest(first);
            };
            return;
        }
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
        _partyCheckButton.IsEnabled = _partyCheck.HasMembers && !_starting && !_importing && !_utilityRecordBusy;
        bool isFolder = _shownEntry is ScenarioFolder;
        var work = _shownEntry as ScenarioView;
        bool canRead = _compact && !_readingCompact;
        bool isStart = work is not null && !canRead;
        string? problem = isStart ? StartProblem(work!) : null;
        _entryAction.Content = isFolder ? "開く" : isStart ? "依頼を受ける" : "詳細";
        StyleButton(_entryAction, isStart ? ButtonRole.Primary : ButtonRole.Standard);
        AutomationProperties.SetName(_entryAction, (string)_entryAction.Content);
        _entryPrompt?.ReplaceContent(_entryAction.Content, styleChanged: true);
        _entryAction.Visibility = isFolder || work is not null ? Visibility.Visible : Visibility.Collapsed;
        _entryAction.IsEnabled = !_starting && !_importing && !_loading && !_searchPending && !_utilityRecordBusy && problem is null;
        _startStatus.Text = _starting ? "依頼を受けています…" : problem ?? "";
        _startStatus.Visibility = _startStatus.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private ScenarioView EvidenceVersion(ScenarioView work) => _informantEvidence is { CacheVersion: not null } evidence &&
        evidence.Identity == work.Identity ? work with { CacheVersion = evidence.CacheVersion } : work;

    private void SourceChanged(ScenarioView work)
    {
        if (_informantEvidence?.Identity == work.Identity && _informantEvidence.CacheVersion is not null)
        {
            _staleEvidenceIdentity = work.Identity;
            NotificationHost.Report(this, "作品の内容が更新されています。情報屋に戻って再確認してください。", InfoBarSeverity.Warning, onceKey: "source-evidence-changed");
            UpdateEntryAction();
        }
        QueueCatalogChange(work.Path);
    }

    private string? StartProblem(ScenarioView work) => _staleEvidenceIdentity == work.Identity ? "情報屋で収録情報を再確認してください。"
        : work.Missing ? "シナリオが移動または削除されています。"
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
        var overview = Stack(12, title, byline);
        if (work.ArchiveLocation is { } location)
        {
            var origin = Text(location, 14, QuestMuted, role: FontRole.ListDetail);
            origin.TextAlignment = TextAlignment.Center;
            origin.TextTrimming = TextTrimming.CharacterEllipsis;
            origin.MaxLines = 2;
            AutomationProperties.SetHelpText(origin, work.Path + (work.IsArchive ? " / " + work.ArchiveMember : ""));
            overview.Children.Add(origin);
        }
        overview.Children.Add(rule);
        overview.Children.Add(illustration);
        overview.Children.Add(description);
        var reader = new ScrollViewer { Content = overview, Background = NoticeSheet(),
            Padding = new Thickness(32, 28, 32, 24), MaxWidth = 920,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetAutomationId(reader, "ScenarioOverviewReader");
        AutomationProperties.SetName(reader, "貼紙の概要");
        var body = new Grid { Background = BoardBack, Padding = new Thickness(18, 16, 18, 16) };
        body.Children.Add(reader);
        Put(details, body, 1);
        var detailWork = EvidenceVersion(work);
        if (work.HasImage && !work.Missing && !work.Unreadable &&
            _overviewCache.TryGet(detailWork, out var cached) && cached is not null)
            ShowOverviewImage(cached, illustration);
        else if (work.HasImage && !work.Missing && !work.Unreadable)
        {
            var loading = Text("概要を読み込んでいます…", 17, QuestMuted, role: FontRole.Status);
            loading.TextAlignment = TextAlignment.Center;
            AutomationProperties.SetLiveSetting(loading, AutomationLiveSetting.Polite);
            reader.Content = loading;
            _ = LoadOverviewAsync(detailWork, reader, overview, illustration, cancellation);
        }
        _ = LoadAttachmentsAsync(detailWork, tabHost, body, reader, cancellation);
        return details;
    }

    private async Task LoadAttachmentsAsync(ScenarioView work, Grid tabHost, Grid body, ScrollViewer reader,
        CancellationToken cancellation)
    {
        string[] files;
        try { files = await ScenarioFiles.AttachmentsAsync(work, cancellation, _archiveDetails); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
        catch (EngineFailure error) when (error.Code == "scenario.source_changed")
        { if (!cancellation.IsCancellationRequested) SourceChanged(work); return; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or EngineFailure or EngineDisconnectedException or LocalizedException) { return; }
        if (files.Length == 0 || cancellation.IsCancellationRequested) return;

        var document = new ScenarioAttachmentReader(work, files, cancellation, _archiveDetails) { Visibility = Visibility.Collapsed, Background = PlainSurface, Padding = new Thickness(10) };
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
        PadNavigation.Bind(summaryTab, () => ShowDocument(false));
        PadNavigation.Bind(documentTab, () => ShowDocument(true));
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
        var edit = SquareIconButton("マーク・タグを編集", ButtonRole.Subtle);
        edit.Content = Icon(Symbol.Tag);
        edit.Width = 44;
        edit.Height = 40;
        AutomationProperties.SetAutomationId(edit, "ScenarioOrganizeMenu");
        var buttons = Stack(0, favorite, edit);
        buttons.Orientation = Orientation.Horizontal;
        actions = buttons;
        var tags = new CenteredEntry { Text = string.Join("、", entry.Tags ?? []), PlaceholderText = "タグ（読点で区切る）", MinWidth = 0 };
        StyleEntry(tags, 16);
        AutomationProperties.SetName(tags, "作品のタグ");
        var saveTags = Button("タグを保存", ButtonRole.Standard);
        var cancelTags = Button("キャンセル", ButtonRole.Subtle);
        var tagActions = Stack(5, saveTags, cancelTags);
        tagActions.Orientation = Orientation.Horizontal;
        var tagPanel = Stack(4, tags, tagActions);
        tagPanel.MaxWidth=FormSizing.Entry(tags,"タグを複数入力するための十分な横幅を取る");
        tagPanel.HorizontalAlignment=HorizontalAlignment.Stretch;
        tagPanel.Visibility = Visibility.Collapsed;
        void ToggleTags(bool show)
        {
            tagPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show) tags.Focus(FocusState.Programmatic);
            else edit.Focus(FocusState.Programmatic);
        }
        var organize = new MenuFlyout();
        var markItem = new MenuFlyoutItem { Text = "マークを編集", Icon = Icon(Symbol.Edit),
            FontFamily = UiFonts.For(FontRole.Button), FontSize = UiFonts.Size(FontRole.Button, 16) };
        var tagsItem = new MenuFlyoutItem { Text = "タグを編集", Icon = Icon(Symbol.Tag),
            FontFamily = UiFonts.For(FontRole.Button), FontSize = UiFonts.Size(FontRole.Button, 16) };
        organize.Items.Add(markItem);
        organize.Items.Add(tagsItem);
        ConfigureScenarioEditor(work, organize);
        ConfigureUtilityStamp(work, organize, edit);
        bool openMark = false;
        markItem.Click += (_, _) => openMark = true;
        tagsItem.Click += (_, _) => ToggleTags(tagPanel.Visibility != Visibility.Visible);
        organize.Closed += (_, _) =>
        {
            if (!openMark) return;
            openMark = false;
            DispatcherQueue.TryEnqueue(() => ShowMarkEditor(work, edit));
        };
        edit.Flyout = organize;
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
        void Save(params ScenarioBookmark[] updates)
        {
            try
            {
                _library.Save(updates);
                RefreshRows(work, redraw: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                notice.Text = "作品の整理情報を保存できませんでした。";
                notice.Visibility = Visibility.Visible;
            }
        }
        PadNavigation.Bind(favorite, () => Save(_library.Get(work) with { Favorite = !entry.Favorite }));
        saveTags.Click += (_, _) => Save(_library.Get(work) with
        {
            Tags = tags.Text.Split(['、', ',', '，'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray()
        });
        return Stack(4, FormSizing.LeftField(tagPanel), notice);
    }

    private async Task LoadOverviewAsync(ScenarioView work, ScrollViewer reader, StackPanel overview,
        Border illustration, CancellationToken cancellation)
    {
        try
        {
            var (bytes, variants) = await EngineClient.GetScenarioImageAsync(work, cancellation, work.IsPacked || work.CacheVersion is not null ? _archiveDetails : null);
            cancellation.ThrowIfCancellationRequested();
            var bitmap = await ScenarioDensityArt.NoticeAsync(bytes, variants);
            if (cancellation.IsCancellationRequested) return;
            if (bitmap is not null)
            {
                _overviewCache.Put(work, bitmap, variants);
                ShowOverviewImage(bitmap, illustration);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
        catch (EngineFailure error) when (error.Code == "scenario.source_changed")
        { if (!cancellation.IsCancellationRequested) SourceChanged(work); }
        catch (Exception error) { System.Diagnostics.Trace.TraceWarning("Could not show scenario image: {0}", error.Message); }

        if (!cancellation.IsCancellationRequested) reader.Content = overview;
    }

    private static void ShowOverviewImage(ImageSource bitmap, Border illustration)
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
