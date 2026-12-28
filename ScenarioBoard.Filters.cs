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
    private readonly ComboBoxItem _folderChoice = new();
    private readonly Button _folderTab = Button("", ButtonRole.Subtle);
    private readonly Button _favoriteTab = CompactIconButton(Symbol.Favorite, "お気に入り");
    private readonly Button _historyTab = CompactIconButton(Symbol.Clock, "最近遊んだ作品");
    private readonly TextBlock _folderLabel = Line("", 15, FontRole.Tab, Ink);
    private readonly Grid _scopeTabs = new() { ColumnSpacing = 2 };
    private readonly Border _upSlot = new();
    private readonly Button _compactSort = CompactIconButton(Symbol.Sort, "並び順");
    private readonly MenuFlyout _sortMenu = new();
    private readonly int[] _sortByScope = [0, 0, 2];
    private readonly object?[] _scopeSelections = new object?[3];
    private readonly double[] _scopeOffsets = new double[3];
    private bool _syncScope;
    private int _scope;
    private bool _wideToolbar;
    private bool _loading;
    private bool BoardControlsEnabled => !_starting && !_importing && !_loading;

    private static CenteredEntry LevelEntry(string name)
    {
        var input = new CenteredEntry
        {
            MaxLength = 10, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch,
            InputScope = new InputScope { Names = { new InputScopeName { NameValue = InputScopeNameValue.Number } } }
        };
        StyleEntry(input, 16);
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
        _bounds.ColumnSpacing = 5;
        _bounds.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _bounds.ColumnDefinitions.Add(new());
        _bounds.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _bounds.ColumnDefinitions.Add(new());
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
        panel.Width = 320;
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
        _filterButton.Width = double.NaN;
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
            ? FlyoutPlacementMode.RightEdgeAlignedTop : FlyoutPlacementMode.Bottom;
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

    private Grid SetupScopeToolbar()
    {
        _folderChoice.Content = "シナリオ一覧";
        _collection.Items.Add(_folderChoice);
        _collection.Items.Add("お気に入り");
        _collection.Items.Add("最近遊んだ作品");
        _collection.SelectedIndex = 0;
        _collection.MinWidth = 0;
        _collection.HorizontalAlignment = HorizontalAlignment.Stretch;
        _collection.Background = CaptionPaper;
        _collection.SelectionChanged += (_, _) =>
        {
            if (!_syncScope && _collection.SelectedIndex >= 0) SwitchScope(_collection.SelectedIndex);
        };
        _folderTab.Content = _folderLabel;
        _folderTab.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        _folderTab.Padding = new Thickness(6, 3, 6, 2);
        _folderTab.MinWidth = 0;
        foreach (var tab in new[] { _folderTab, _favoriteTab, _historyTab })
        {
            tab.MinHeight = 36;
            tab.CornerRadius = new CornerRadius(0);
            tab.BorderThickness = new Thickness(0, 0, 0, 2);
            tab.VerticalAlignment = VerticalAlignment.Center;
        }
        PadNavigation.Bind(_folderTab, () => SwitchScope(0));
        PadNavigation.Bind(_favoriteTab, () => SwitchScope(1));
        PadNavigation.Bind(_historyTab, () => SwitchScope(2));
        _scopeTabs.HorizontalAlignment = HorizontalAlignment.Left;
        _scopeTabs.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _scopeTabs.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _scopeTabs.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Put(_scopeTabs, _folderTab, 0);
        Put(_scopeTabs, _favoriteTab, 0, 1);
        Put(_scopeTabs, _historyTab, 0, 2);
        var scopeOptions = new Grid();
        scopeOptions.Children.Add(_collection);
        scopeOptions.Children.Add(_scopeTabs);
        var scopes = new Grid();
        scopes.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        scopes.ColumnDefinitions.Add(new());
        Put(scopes, _scopePadHint, 0);
        Put(scopes, scopeOptions, 0, 1);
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
        var right = Stack(6, sort, _count);
        right.Orientation = Orientation.Horizontal;
        _count.VerticalAlignment = VerticalAlignment.Center;
        _upSlot.Child = _up;
        var bar = Row(_upSlot, scopes, right);
        _scopeToolbar = bar;
        bar.SizeChanged += (_, _) => ArrangeScopeToolbar(bar.ActualWidth);
        ArrangeScopeToolbar(0);
        UpdateScopeIndicator();
        return bar;
    }

    private void ArrangeScopeToolbar(double width)
    {
        // The left pane is the limiting dimension, not the complete window. Reserve
        // an actual current-folder label, the parent button, both shortcuts, sort and count.
        double chars = UiFonts.Size(FontRole.Button, 16);
        double hintWidth = _boardPadProfile is null ? 0 : _scopePadHint.Width + _sortPadHint.Width;
        double minimum = hintWidth + 2 * 44 + 44 + _sort.MinWidth + Math.Max(62, chars * 3.2)
            + Math.Max(90, chars * 5.5) + 24;
        _wideToolbar = !_compact && width >= minimum;
        _folderTab.MaxWidth = Math.Max(80, width - (hintWidth + _sort.MinWidth + 2 * 44 + 44 + Math.Max(62, chars * 3.2) + 24));
        _scopeTabs.Visibility = _sort.Visibility = _wideToolbar ? Visibility.Visible : Visibility.Collapsed;
        _collection.Visibility = _compactSort.Visibility = _wideToolbar ? Visibility.Collapsed : Visibility.Visible;
        _upSlot.Width = _scope == 0 || _wideToolbar ? _up.Width : 0;
        ArrangeLevelFlyout();
    }

    private void UpdateScopeIndicator()
    {
        string label = _folder?.Name ?? "シナリオ一覧";
        if (_folder is not null && _folder.Parent is null) label = new DirectoryInfo(_directory).Name;
        _folderChoice.Content = _folderLabel.Text = label;
        AutomationProperties.SetName(_folderTab, "シナリオ一覧：" + label);
        AutomationProperties.SetAutomationId(_folderTab, "ScenarioFolderTab");
        AutomationProperties.SetAutomationId(_favoriteTab, "ScenarioFavoritesTab");
        AutomationProperties.SetAutomationId(_historyTab, "ScenarioHistoryTab");
        var tabs = new[] { _folderTab, _favoriteTab, _historyTab };
        for (int i = 0; i < tabs.Length; i++)
        {
            ApplySelectionPalette(tabs[i], i == _scope, tab: true);
            AutomationProperties.SetItemStatus(tabs[i], i == _scope ? "表示中" : "");
        }
        _up.Visibility = _scope == 0 ? Visibility.Visible : Visibility.Collapsed;
        _upSlot.Width = _scope == 0 || _wideToolbar ? _up.Width : 0;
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
        _scopeSelections[_scope] = (_entries.SelectedItem as BoardEntry)?.Value;
        _scopeOffsets[_scope] = EntriesScroll()?.VerticalOffset ?? 0;
        _sortByScope[_scope] = _sort.SelectedIndex;
        var previous = (_entries.SelectedItem as BoardEntry)?.Value;
        _scope = scope;
        _syncScope = true;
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
            _folderTab.IsEnabled = _favoriteTab.IsEnabled = _historyTab.IsEnabled =
            _compactSort.IsEnabled = _filterButton.IsEnabled = _refreshCatalog.IsEnabled = enabled;
        _up.IsEnabled = enabled && _scope == 0 && _folder?.Parent is not null;
        if (!enabled && _filterOpen) _levelFlyout.Hide();
        if (!enabled) _markFlyout?.Hide();
    }
}
