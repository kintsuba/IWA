using CommunityToolkit.WinUI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class ScenarioBoard
{
    private enum LevelMode { Any, Unspecified, Range }
    private readonly record struct LevelFilter(LevelMode Mode, uint? Min = null, uint? Max = null)
    {
        internal bool Matches(ScenarioView work) => Mode switch
        {
            LevelMode.Unspecified => work.Level is null,
            LevelMode.Range => work.LevelMin is uint min && work.LevelMax is uint max
                && (Min is null || max >= Min) && (Max is null || min <= Max),
            _ => true
        };

        internal string Label => Mode switch
        {
            LevelMode.Unspecified => "レベル未設定",
            LevelMode.Range when Min == Max => $"Lv. {Min}",
            LevelMode.Range when Min is null => $"Lv. {Max}以下",
            LevelMode.Range when Max is null => $"Lv. {Min}以上",
            LevelMode.Range => $"Lv. {Min}–{Max}",
            _ => "絞り込み"
        };
    }

    private LevelFilter _appliedLevel;
    private readonly Button _filterButton = ToolbarIcon(Symbol.Filter, "絞り込み");
    private readonly Flyout _levelFlyout = new();
    private bool _filterOpen;
    private readonly RadioButton _anyLevel = new() { Content = "指定なし" };
    private readonly RadioButton _unsetLevel = new() { Content = "レベル未設定の作品" };
    private readonly RadioButton _rangeLevel = new() { Content = "範囲指定" };
    private readonly CenteredEntry _minimumLevel = LevelEntry("対象レベルの下限");
    private readonly CenteredEntry _maximumLevel = LevelEntry("対象レベルの上限");
    private readonly Button _applyLevel = Button("適用", ButtonRole.Primary);
    private readonly TextBlock _levelError = Text("", 14, Muted, role: FontRole.Status);
    private readonly TextBlock _currentLevel = Text("", 14, Muted, role: FontRole.Status);
    private readonly Grid _bounds = new();
    private bool _editingLevel;

    private readonly ComboBox _collection = PaperSelector("表示する作品");
    private readonly SelectorBar _scopeTabs = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _folderLabel = Line("", 15, FontRole.Tab, Ink);
    private readonly ComboBox _searchTarget = PaperSelector("検索対象", SearchFields.Select(field => field.Label).ToArray());
    private readonly Action _returnToList;
    private const int Advanced = 3;
    private string _otherQuery = "";
    private LevelFilter _otherLevel;
    private readonly Border _upSlot = new();
    private readonly Button _compactSort = CompactIconButton(Symbol.Sort, "並び順");
    private readonly MenuFlyout _sortMenu = new();
    private readonly int[] _sortByScope = [0, 0, 2, 0];
    private readonly object?[] _scopeSelections = new object?[4];
    private readonly double[] _scopeOffsets = new double[4];
    private bool _syncScope;
    private int _scope;
    private bool _wideToolbar;
    private bool _loading;
    private bool BoardControlsEnabled => !_starting && !_importing && !_loading && !_utilityRecordBusy;

    private static CenteredEntry LevelEntry(string name)
    {
        var input = new CenteredEntry
        {
            MaxLength = 10, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch,
            InputScope = new InputScope { Names = { new InputScopeName { NameValue = InputScopeNameValue.Number } } }
        };
        StyleEntry(input, 16);
        FormSizing.Entry(input,"4294967295",shortValue:true);
        AutomationProperties.SetName(input, name);
        return input;
    }

    private void SetupLevelFilter()
    {
        foreach (var radio in new[] { _anyLevel, _unsetLevel, _rangeLevel })
        {
            radio.GroupName = "ScenarioLevelFilter";
            radio.FontFamily = UiFonts.For(FontRole.Button);
            radio.FontSize = UiFonts.Size(FontRole.Button, 16);
            radio.Foreground = Ink;
            radio.MinHeight = 36;
            radio.Checked += (_, _) => ValidateLevelDraft();
        }
        _bounds.ColumnSpacing = 8;
        _bounds.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _bounds.ColumnDefinitions.Add(new() { MaxWidth=_minimumLevel.MaxWidth });
        _bounds.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _bounds.ColumnDefinitions.Add(new() { MaxWidth=_maximumLevel.MaxWidth });
        _bounds.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var lv = Text("Lv.", 16, Ink, role: FontRole.Button);
        var above = Text("以上", 16, Ink, role: FontRole.Button);
        var below = Text("以下", 16, Ink, role: FontRole.Button);
        lv.VerticalAlignment = above.VerticalAlignment = below.VerticalAlignment = VerticalAlignment.Center;
        Put(_bounds, lv, 0);
        Put(_bounds, _minimumLevel, 0, 1);
        Put(_bounds, above, 0, 2);
        Put(_bounds, _maximumLevel, 0, 3);
        Put(_bounds, below, 0, 4);
        _minimumLevel.TextChanged += (_, _) => ValidateLevelDraft();
        _maximumLevel.TextChanged += (_, _) => ValidateLevelDraft();
        _levelError.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetLiveSetting(_levelError, AutomationLiveSetting.Polite);
        var cancel = Button("キャンセル", ButtonRole.Subtle);
        cancel.Click += (_, _) => _levelFlyout.Hide();
        _filterCancelPrompt = new BoardPadPrompt(cancel, PadAction.Back);
        _filterAcceptPrompt = new BoardPadPrompt(_applyLevel, PadAction.Accept);
        _applyLevel.Click += (_, _) => ApplyLevelDraft();
        var buttons = Stack(8, cancel, _applyLevel);
        buttons.Orientation = Orientation.Horizontal;
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        var panel = Stack(6, Heading("対象レベル", 20), _anyLevel, _unsetLevel, _rangeLevel,
            _bounds, _levelError, _currentLevel, buttons);
        double rangeWidth = _minimumLevel.MaxWidth + _maximumLevel.MaxWidth + 4 * _bounds.ColumnSpacing
            + new[] { lv, above, below }.Sum(l => FormSizing.TextWidth(l.Text, l.FontFamily, l.FontSize));
        // Let the presenter constrain the fields so enlarged text cannot push Apply out of view.
        panel.MaxWidth = Math.Max(320, rangeWidth);
        panel.MinWidth = 320;
        var style = new Style(typeof(FlyoutPresenter));
        style.Setters.Add(new Setter(Control.BackgroundProperty, PopupPaper));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, Edge));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12)));
        _levelFlyout.FlyoutPresenterStyle = style;
        _levelFlyout.Content = panel;
        _levelFlyout.Placement = FlyoutPlacementMode.Bottom;
        _levelFlyout.Opening += (_, _) =>
        {
            panel.MinWidth = Math.Min(320, Math.Max(240, (XamlRoot?.Size.Width ?? 480) - 40));
            _editingLevel = false;
            _anyLevel.IsChecked = _appliedLevel.Mode == LevelMode.Any;
            _unsetLevel.IsChecked = _appliedLevel.Mode == LevelMode.Unspecified;
            _rangeLevel.IsChecked = _appliedLevel.Mode == LevelMode.Range;
            _minimumLevel.Text = _appliedLevel.Min?.ToString() ?? "";
            _maximumLevel.Text = _appliedLevel.Max?.ToString() ?? "";
            _currentLevel.Text = "現在：" + (_appliedLevel.Mode == LevelMode.Any ? "指定なし" : _appliedLevel.Label);
            _editingLevel = _filterOpen = true;
            UpdateBoardBackPrompts();
            ValidateLevelDraft();
            UpdateFilterIndicator();
        };
        _levelFlyout.Opened += (_, _) =>
        {
            if (_padFilter) PadNavigation.Focus(_appliedLevel.Mode switch
            {
                LevelMode.Range => _rangeLevel, LevelMode.Unspecified => _unsetLevel, _ => _anyLevel
            });
        };
        _levelFlyout.Closed += (_, _) =>
        {
            _editingLevel = _filterOpen = false;
            UpdateBoardBackPrompts();
            UpdateFilterIndicator();
            if (_padFilter) { _padFilter = false; QueueBoardPadFocus(); }
        };
        panel.AddHandler(KeyDownEvent, new KeyEventHandler((_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Enter && args.OriginalSource is TextBox)
            {
                args.Handled = true;
                ApplyLevelDraft();
            }
        }), handledEventsToo: true);
        _filterButton.Flyout = _levelFlyout;
        _filterButton.Width = _filterButton.Height = double.NaN;
        _filterButton.VerticalAlignment = VerticalAlignment.Stretch;
        _filterButton.Padding = new Thickness(9, 2, 9, 2);
        _filterButton.MinWidth = 44;
        _filterButton.Loaded += (_, _) => ArrangeLevelFlyout();
        _filterButton.SizeChanged += (_, _) => ArrangeLevelFlyout();
        UpdateFilterIndicator();
    }

    private void ArrangeLevelFlyout()
    {
        if (_filterButton.XamlRoot is not { } root) return;
        var right = _filterButton.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(_filterButton.ActualWidth, 0));
        // Prefer the detail pane rather than covering search results when there is room.
        _levelFlyout.Placement = root.Size.Width - right.X >= 348
            ? FlyoutPlacementMode.RightEdgeAlignedTop : FlyoutPlacementMode.BottomEdgeAlignedRight;
    }

    private bool TryLevelDraft(out LevelFilter filter, out string error)
    {
        filter = new(_unsetLevel.IsChecked == true ? LevelMode.Unspecified : LevelMode.Any);
        error = "";
        if (_rangeLevel.IsChecked != true) return true;
        static bool Parse(string text, out uint? result)
        {
            result = null;
            if (string.IsNullOrWhiteSpace(text)) return true;
            if (!uint.TryParse(text.Trim(), out uint value) || value == 0) return false;
            result = value;
            return true;
        }
        bool validMin = Parse(_minimumLevel.Text, out uint? min);
        bool validMax = Parse(_maximumLevel.Text, out uint? max);
        if (!validMin || !validMax)
            error = "1以上の整数を入力してください。";
        else if (min is null && max is null) error = "下限か上限を入力してください。";
        else if (min > max) error = "下限は上限以下にしてください。";
        if (error.Length > 0) return false;
        filter = new(LevelMode.Range, min, max);
        return true;
    }

    private void ValidateLevelDraft()
    {
        if (!_editingLevel) return;
        _bounds.Visibility = _rangeLevel.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _applyLevel.IsEnabled = TryLevelDraft(out _, out string error);
        _levelError.Text = error;
        _levelError.Visibility = error.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyLevelDraft()
    {
        if (!_editingLevel || !BoardControlsEnabled || !TryLevelDraft(out var draft, out _)) return;
        bool changed = draft != _appliedLevel;
        _appliedLevel = draft;
        _levelFlyout.Hide();
        UpdateFilterIndicator();
        if (changed) RefreshRows();
    }

    private void UpdateFilterIndicator()
    {
        bool applied = _appliedLevel.Mode != LevelMode.Any;
        _filterButton.Background = _filterOpen ? PaperPressed : CaptionPaper;
        _filterButton.BorderBrush = applied || _filterOpen ? AccentText : Edge;
        if (applied)
        {
            var label = Line(_appliedLevel.Label, 15, FontRole.Button, Ink);
            label.MaxWidth = 140;
            var icon = new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"), Glyph = "\uE70D",
                FontSize = 11, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false, RenderTransform = new TranslateTransform { Y = -2 } };
            var content = Stack(4, label, icon);
            content.Orientation = Orientation.Horizontal;
            _filterButton.Content = content;
        }
        else _filterButton.Content = ActionGlyph(Symbol.Filter);
        AutomationProperties.SetItemStatus(_filterButton, applied ? _appliedLevel.Label : "指定なし");
    }

    private readonly Button _moreActions = CompactIconButton(Symbol.More, "シナリオの管理");

    private Grid SetupBoardHeader(Button back, StackPanel actions)
    {
        string[] labels = ["一覧", "お気に入り", "履歴"];
        string[] ids = ["ScenarioFolderTab", "ScenarioFavoritesTab", "ScenarioHistoryTab"];
        for (int i = 0; i < labels.Length; i++)
        {
            var tab = new SelectorBarItem
            {
                Text = labels[i], FontFamily = UiFonts.For(FontRole.Tab),
                FontSize = UiFonts.Size(FontRole.Tab, 17), Foreground = Ink
            };
            AutomationProperties.SetAutomationId(tab, ids[i]);
            AutomationProperties.SetName(tab, labels[i]);
            _scopeTabs.Items.Add(tab);
        }
        StyleIndexTabs(_scopeTabs);
        _scopeTabs.SelectedItem = _scopeTabs.Items[0];
        _scopeTabs.SelectionChanged += (_, _) =>
        {
            if (!_syncScope && _scopeTabs.SelectedItem is { } tab) SwitchScope(_scopeTabs.Items.IndexOf(tab));
        };
        _collection.ItemsSource = labels;
        _collection.SelectedIndex = 0;
        _collection.MinWidth = 0;
        _collection.HorizontalAlignment = HorizontalAlignment.Stretch;
        _collection.Visibility = Visibility.Collapsed;
        _collection.SelectionChanged += (_, _) =>
        {
            if (!_syncScope && _collection.SelectedIndex >= 0) SwitchScope(_collection.SelectedIndex);
        };
        var refresh = new MenuFlyoutItem { Text = "シナリオを再確認", Icon = new SymbolIcon(Symbol.Refresh) };
        refresh.Click += async (_, _) => { if (BoardControlsEnabled) await LoadAsync(preserveFolder: true, force: true); };
        var add = new MenuFlyoutItem { Text = "シナリオを追加", Icon = new SymbolIcon(Symbol.Add) };
        add.Click += async (_, _) => await ChooseImportAsync();
        foreach (var command in new[] { refresh, add })
        {
            command.FontFamily = UiFonts.For(FontRole.Button);
            command.FontSize = UiFonts.Size(FontRole.Button, 16);
        }
        _moreActions.Flyout = new MenuFlyout
        {
            Placement = FlyoutPlacementMode.BottomEdgeAlignedRight, Items = { refresh, add }
        };
        _moreActions.Visibility = Visibility.Collapsed;

        var options = new Grid { VerticalAlignment = VerticalAlignment.Center, Children = { _scopeTabs, _collection } };
        var navigation = new Grid { VerticalAlignment = VerticalAlignment.Center };
        var title = Heading("貼紙", PageTitleSize);
        AlignNavigationTitle(title);
        title.Margin = new Thickness(0, 0, 12, 0);
        title.TextWrapping = TextWrapping.NoWrap;
        navigation.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        navigation.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        navigation.ColumnDefinitions.Add(new());
        Put(navigation, title, 0);
        Put(navigation, _scopePadHint, 0, 1);
        Put(navigation, options, 0, 2);
        var header = Row(back, navigation, new Grid { Children = { actions, _moreActions } });
        // Keep navigation visible in preference to management commands.
        double tabsWidth = 0, actionsWidth = 0;
        void Arrange()
        {
            if (header.ActualWidth <= 0) return;
            var unbounded = new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity);
            if (_scopeTabs.Visibility == Visibility.Visible)
            {
                _scopeTabs.Measure(unbounded);
                tabsWidth = _scopeTabs.DesiredSize.Width;
            }
            if (actions.Visibility == Visibility.Visible)
            {
                actions.Measure(unbounded);
                actionsWidth = actions.DesiredSize.Width;
            }
            title.Measure(unbounded);
            double room = header.ActualWidth - back.ActualWidth - 2 * header.ColumnSpacing - title.DesiredSize.Width
                - (_scopePadHint.Visibility == Visibility.Visible ? _scopePadHint.Width : 0);
            bool full = room >= tabsWidth + actionsWidth;
            bool tabs = full || room >= tabsWidth + _moreActions.Width;
            actions.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
            _moreActions.Visibility = full ? Visibility.Collapsed : Visibility.Visible;
            _scopeTabs.Visibility = tabs ? Visibility.Visible : Visibility.Collapsed;
            _collection.Visibility = tabs ? Visibility.Collapsed : Visibility.Visible;
        }
        header.SizeChanged += (_, _) => Arrange();
        back.SizeChanged += (_, _) => Arrange();
        return header;
    }

    private Grid SetupScopeToolbar()
    {
        _folderLabel.Margin = new Thickness(4, 0, 4, 0);
        _folderLabel.VerticalAlignment = VerticalAlignment.Center;
        _searchTarget.Background = CaptionPaper;
        ReserveCompactSelectorWidth(_searchTarget);
        _searchTarget.HorizontalAlignment = HorizontalAlignment.Left;
        _searchTarget.SelectionChanged += (_, _) => RefreshRows();
        var location = new Grid { Children = { _folderLabel, _searchTarget } };
        _sort.Background = CaptionPaper;
        _padSortMenu = new PadFlyoutMenu(_sortMenu, _compactSort, UpdateBoardBackPrompts);
        for (int i = 0; i < _sort.Items.Count; i++)
        {
            int index = i;
            var item = new RadioMenuFlyoutItem { GroupName = "ScenarioSort", Text = (string)_sort.Items[i],
                FontFamily = UiFonts.For(FontRole.Button), FontSize = UiFonts.Size(FontRole.Button, 16) };
            _padSortMenu.Bind(item, () => _sort.SelectedIndex = index);
            _sortMenu.Items.Add(item);
        }
        _compactSort.Flyout = _sortMenu;
        _sortMenu.Opening += (_, _) => UpdateSortIndicator();
        _sortMenu.Opened += (_, _) =>
        {
            if (!_padSortActive) return;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (_padSortMenu.IsOpen && _sort.SelectedIndex >= 0)
                    ((RadioMenuFlyoutItem)_sortMenu.Items[_sort.SelectedIndex]).Focus(FocusState.Keyboard);
            });
        };
        _sortMenu.Closed += (_, _) =>
        {
            if (!_padSortActive) return;
            _padSortActive = false;
            QueueBoardPadFocus();
        };
        var sortOptions = new Grid();
        sortOptions.Children.Add(_sort);
        sortOptions.Children.Add(_compactSort);
        var sort = new Grid();
        sort.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        sort.ColumnDefinitions.Add(new());
        Put(sort, _sortPadHint, 0);
        Put(sort, sortOptions, 0, 1);
        var right = Stack(8, sort, _count);
        right.Orientation = Orientation.Horizontal;
        _count.VerticalAlignment = VerticalAlignment.Center;
        _upSlot.Child = _up;
        var bar = Row(_upSlot, location, right);
        bar.ColumnSpacing = 0;
        _scopeToolbar = bar;
        bar.SizeChanged += (_, _) => ArrangeScopeToolbar(bar.ActualWidth);
        ArrangeScopeToolbar(0);
        UpdateScopeIndicator();
        return bar;
    }

    private void ArrangeScopeToolbar(double width)
    {
        double chars = UiFonts.Size(FontRole.Button, 16);
        double hint = _boardPadProfile is null ? 0 : _sortPadHint.Width;
        _wideToolbar = !_compact && width >= hint + _sort.MinWidth + Math.Max(62, chars * 3.2) + chars * 6 + 100;
        _sort.Visibility = _wideToolbar ? Visibility.Visible : Visibility.Collapsed;
        _compactSort.Visibility = _wideToolbar ? Visibility.Collapsed : Visibility.Visible;
        ArrangeLevelFlyout();
    }

    private void UpdateScopeIndicator()
    {
        _folderLabel.Text = _scope switch
        {
            0 => _folder is null ? "シナリオ一覧" : _folder.Parent is null ? new DirectoryInfo(_directory).Name : _folder.Name,
            1 => "お気に入り",
            _ => "最近遊んだ作品"
        };
        _folderLabel.Visibility = _scope == Advanced ? Visibility.Collapsed : Visibility.Visible;
        _searchTarget.Visibility = _scope == Advanced ? Visibility.Visible : Visibility.Collapsed;
        _upSlot.Visibility = _scope == 0 ? Visibility.Visible : Visibility.Collapsed;
        _up.IsEnabled = BoardControlsEnabled && _scope == 0 && _folder?.Parent is not null;
        UpdateSortIndicator();
    }

    private void UpdateSortIndicator()
    {
        if (_sort.SelectedIndex < 0) return;
        string name = (string)_sort.SelectedItem;
        AutomationProperties.SetItemStatus(_compactSort, name);
        for (int i = 0; i < _sortMenu.Items.Count; i++)
            ((RadioMenuFlyoutItem)_sortMenu.Items[i]).IsChecked = i == _sort.SelectedIndex;
    }

    private ScrollViewer? EntriesScroll() => _entries.FindDescendant<ScrollViewer>();

    private void SwitchScope(int scope)
    {
        if (!BoardControlsEnabled || scope == _scope) return;
        if (scope == Advanced && _openInformant is not null)
        {
            var saved = new ReturnState(_folder?.DirectoryPath ?? _directory, _scope,_sort.SelectedIndex,_search.Text,
                RowIdentity((_entries.SelectedItem as BoardEntry)?.Value),EntriesScroll()?.VerticalOffset ?? 0,
                _appliedLevel.Min,_appliedLevel.Max,_appliedLevel.Mode == LevelMode.Unspecified);
            var state = new InformantScreen.State { Target = 0, Scenario = new(All:_search.Text, Min:_appliedLevel.Min, Max:_appliedLevel.Max,
                UnspecifiedLevel:_appliedLevel.Mode==LevelMode.Unspecified) };
            _syncScope = true; _scopeTabs.SelectedItem = _scopeTabs.Items[_scope]; _collection.SelectedIndex = _scope; _syncScope = false;
            DispatcherQueue.TryEnqueue(() => { if (!_lifetime.IsCancellationRequested) _openInformant(state,saved); }); return;
        }
        if (_compact && _readingCompact) _returnToList();
        _scopeSelections[_scope] = (_entries.SelectedItem as BoardEntry)?.Value;
        _scopeOffsets[_scope] = EntriesScroll()?.VerticalOffset ?? 0;
        _sortByScope[_scope] = _sort.SelectedIndex;
        var previous = (_entries.SelectedItem as BoardEntry)?.Value;
        _syncScope = true;
        if ((_scope == Advanced) != (scope == Advanced))
        {
            // The three browsing views share filters. Keep the cross-folder search independent.
            (_otherQuery, _search.Text) = (_search.Text, _otherQuery);
            (_otherLevel, _appliedLevel) = (_appliedLevel, _otherLevel);
            _search.PlaceholderText = scope == Advanced ? "全フォルダーを検索" : "作品を検索";
            AutomationProperties.SetHelpText(_search, scope == Advanced
                ? "選んだ項目を全フォルダーから検索。空白で区切って複数の語を指定" : "作品名・作者・タグで検索");
            UpdateFilterIndicator();
        }
        _scope = scope;
        _scopeTabs.SelectedItem = _scopeTabs.Items[scope];
        _collection.SelectedIndex = scope;
        _sort.SelectedIndex = _sortByScope[scope];
        _syncScope = false;
        RefreshRows(_scopeSelections[scope] ?? previous, preserveViewport: false);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_scope != scope || _lifetime.IsCancellationRequested) return;
            EntriesScroll()?.ChangeView(null, _scopeOffsets[scope], null, true);
        });
    }

    private void UpdateBoardControls()
    {
        bool enabled = BoardControlsEnabled;
        _entries.IsEnabled = _search.IsEnabled = _sort.IsEnabled = _collection.IsEnabled =
            _scopeTabs.IsEnabled = _searchTarget.IsEnabled = _moreActions.IsEnabled = _informantButton.IsEnabled =
            _compactSort.IsEnabled = _filterButton.IsEnabled = _refreshCatalog.IsEnabled = enabled;
        _up.IsEnabled = enabled && _scope == 0 && _folder?.Parent is not null;
        if (!enabled && _filterOpen) _levelFlyout.Hide();
        if (!enabled) _markFlyout?.Hide();
    }
}
