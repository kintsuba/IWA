using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class InnSnapshotScreen : Grid
{
    internal FrameworkElement NotificationFooter { get; }
    private readonly ListView _list = new();
    private readonly Button _back = CompactIconButton(Symbol.Back, "宿へ戻る");
    private readonly Button _save = Button("セーブ", ButtonRole.Standard);
    private readonly Button _load = Button("ロード", ButtonRole.Standard);
    private readonly Button _execute = Button("セーブする", ButtonRole.Primary);
    private readonly TextBlock _selection = Text("", 15, Muted, role: FontRole.Status);
    private readonly Button _autosave = Button("", ButtonRole.Standard);
    private InnSnapshot _automatic;
    private bool _automaticSelected;
    private InnSnapshot[] _slots;
    private readonly bool _multiSlot;
    private readonly bool _autoSaveEnabled;
    private bool _loading;
    private bool _busy;

    internal InnSnapshotScreen(string name, InnSnapshot[] slots, InnSnapshot automatic, bool multiSlot, Action back,
        Func<InnSnapshotScreen, InnSnapshot, bool, Task> execute, bool autoSaveEnabled = true)
    {
        _automatic = automatic;
        _autoSaveEnabled = autoSaveEnabled;
        _slots = slots;
        _multiSlot = multiSlot;
        _save.Width = _load.Width = 84;
        MarkIndexTab(_save, true);
        MarkIndexTab(_load, false);
        AutomationProperties.SetItemStatus(_save, "表示中");
        StyleList(_list, emphasizedSelection:true);
        _selection.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        _list.ItemContainerStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        _list.ItemContainerStyle.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 41d));
        AutomationProperties.SetAutomationId(_list, "InnSnapshotSlotList");
        AutomationProperties.SetName(_list, "セーブデータの一覧");

        var top = NavigationHeader(_back, Heading(name, PageTitleSize));
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { _save, _load } };
        var header = new StackPanel { Spacing = 8, Children = { top, tabs, _autosave } };
        AutomationProperties.SetAutomationId(_autosave, "InnSnapshotAutosave");
        _autosave.HorizontalAlignment = HorizontalAlignment.Stretch;
        _autosave.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        _autosave.Click += (_, _) =>
        {
            if (_busy || !_loading) return;
            SelectAutomatic();
            UpdateAction();
        };
        var footer = new Grid { ColumnSpacing = 8 };
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var status = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { _selection } };
        footer.Children.Add(status);
        footer.Children.Add(_execute);
        Grid.SetColumn(_execute, 1);

        var layout = new Grid { RowSpacing = 8, Padding = new Thickness(16, 6, 16, 8) };
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition());
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.Children.Add(header);
        layout.Children.Add(_list);
        var actions = Footer(footer);
        NotificationFooter = actions;
        layout.Children.Add(actions);
        Grid.SetRow(_list, 1);
        Grid.SetRow(actions, 2);
        Children.Add(IndexPage(layout, width: 760));

        _back.Click += (_, _) => { if (!_busy) back(); };
        _save.Click += (_, _) => Switch(false);
        _load.Click += (_, _) => Switch(true);
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedItem is not null) _automaticSelected = false;
            UpdateAction();
        };
        async Task ExecuteSelectedAsync()
        {
            if (_busy || Selected is not { } slot || !CanUse(slot)) return;
            SetBusy(true);
            try { await execute(this, slot, _loading); }
            finally { SetBusy(false); }
        }
        _execute.Click += async (_, _) => await ExecuteSelectedAsync();
        _list.AddHandler(DoubleTappedEvent, new Microsoft.UI.Xaml.Input.DoubleTappedEventHandler(async (_, args) =>
        {
            if (_loading || _busy) return;
            if ((args.OriginalSource as DependencyObject)?.FindAscendantOrSelf<ListViewItem>() is not { } row ||
                row.Tag is not InnSnapshot slot || !CanUse(slot) || _list.IndexFromContainer(row) < 0) return;
            args.Handled = true;
            _list.SelectedItem = row;
            await ExecuteSelectedAsync();
        }), handledEventsToo: true);
        Fill();
        Loaded += (_, _) => BringSelectionIntoView();
    }

    private InnSnapshot? Selected => _automaticSelected ? _automatic : (_list.SelectedItem as ListViewItem)?.Tag as InnSnapshot;

    internal void Update(InnSnapshot[] slots, int selectedSlot, string notice, bool failed, InnSnapshot? automatic = null)
    {
        _slots = slots;
        if (automatic is not null) _automatic = automatic;
        Fill(selectedSlot);
        Feedback(notice, failed);
    }

    internal void Feedback(string message, bool failed)
    {
        NotificationHost.Report(this, message, failed ? InfoBarSeverity.Error : InfoBarSeverity.Success);
    }

    private void Switch(bool loading)
    {
        if (_busy || _loading == loading) return;
        _loading = loading;
        MarkIndexTab(_save, !loading);
        MarkIndexTab(_load, loading);
        AutomationProperties.SetItemStatus(_save, loading ? "" : "表示中");
        AutomationProperties.SetItemStatus(_load, loading ? "表示中" : "");
        Fill();
        Feedback("", false);
    }

    private bool CanUse(InnSnapshot slot) =>
        _loading ? slot.Exists && slot.Valid && slot.Revision is not null : !slot.IsAutomatic && (!slot.Exists || slot.Revision is not null);

    private void Fill(int? retain = null)
    {
        int count = _multiSlot ? InnSnapshot.SlotCount : 1;
        var known = _slots.Where(slot => slot.Exists).ToDictionary(slot => slot.Slot);
        var displayed = _loading ? known.Values.OrderBy(slot => slot.Slot).ToArray()
            : Enumerable.Range(1, count).Select(number => known.GetValueOrDefault(number) ?? InnSnapshot.Empty(number)).ToArray();

        var target = displayed.FirstOrDefault(slot => slot.Slot == retain && CanUse(slot));
        target ??= _loading
            ? displayed.Where(CanUse).Append(_automatic).OrderByDescending(slot => slot.SavedAtUnix)
                .ThenBy(slot => slot.Slot).FirstOrDefault()
            : displayed.FirstOrDefault(slot => !slot.Exists) ?? displayed.FirstOrDefault(CanUse);
        _automaticSelected = false;
        _list.ItemsSource = displayed.Select(Row).ToArray();
        _list.SelectedIndex = Array.IndexOf(displayed, target);
        if (_loading && (retain == InnSnapshot.AutomaticSlot || target?.IsAutomatic == true)) SelectAutomatic();
        BringSelectionIntoView();
        UpdateAction();
    }

    private void SelectAutomatic()
    {
        _list.SelectedIndex = -1;
        _automaticSelected = true;
    }

    private void UpdateAutomaticRow()
    {
        string title = AutomaticName;
        string detail = DateLabel(_automatic);
        if (!_loading) detail += "　上書き不可";
        else if (_automatic.MemberNames is { Length: > 0 } names)
            detail += $"　{names[0]}{(names.Length > 1 ? $" ほか{names.Length - 1}人" : "")}";
        var content = new Grid { ColumnSpacing = 10 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition());
        content.Children.Add(Text(title, 16, _loading ? AccentText : Muted, role: FontRole.ListItem));
        var description = Text(detail, 15, _loading ? Ink : Muted, role: FontRole.ListItem);
        content.Children.Add(description);
        Grid.SetColumn(description, 1);
        var mark = new Border { Width=4, Height=22, VerticalAlignment=VerticalAlignment.Center,
            HorizontalAlignment=HorizontalAlignment.Left, Margin=new Thickness(-5,0,0,0),
            Background=ActiveSelection, CornerRadius=new CornerRadius(2), IsHitTestVisible=false,
            Visibility=_automaticSelected && !UseContrastTheme && !_busy && _loading && CanUse(_automatic) ? Visibility.Visible : Visibility.Collapsed };
        Grid.SetColumnSpan(mark,2);content.Children.Add(mark);
        _autosave.Content = content;
        _autosave.IsEnabled = !_busy && _loading && CanUse(_automatic);
        ApplySelectionPalette(_autosave, _automaticSelected, paper: false);
        AutomationProperties.SetName(_autosave, $"{title} {detail}");
        AutomationProperties.SetItemStatus(_autosave, _automaticSelected ? "選択中" : "");
    }

    private void BringSelectionIntoView()
    {
        if (!IsLoaded || _list.SelectedIndex < 0) return;
        // Keep a little context before the focused row, especially the latest occupied slot.
        int anchor = Math.Max(0, _list.SelectedIndex - 2);
        _list.ScrollIntoView(_list.Items[anchor], ScrollIntoViewAlignment.Leading);
    }

    private ListViewItem Row(InnSnapshot slot)
    {
        string number = SlotNumber(slot.Slot);
        string date = !slot.Exists ? "空き" : DateLabel(slot);
        if (slot.Exists && !slot.Valid) date += "　データ破損";
        string member = slot is { Exists: true, Valid: true, MemberNames.Length: > 0 }
            ? $"{slot.MemberNames[0]}{(slot.MemberNames.Length > 1 ? $" ほか{slot.MemberNames.Length - 1}人" : "")}" : "";
        var content = new Grid { ColumnSpacing = 10 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        content.ColumnDefinitions.Add(new ColumnDefinition());
        var label = Text(number, 17, AccentText, role: FontRole.ListItem);
        var description = Text(member.Length == 0 ? date : $"{date}　{member}", 16,
            !slot.Exists ? Muted : slot.Valid ? Ink : LedgerTheme.ErrorText, role: FontRole.ListItem);
        content.Children.Add(label);
        content.Children.Add(description);
        Grid.SetColumn(description, 1);
        var row = new ListViewItem { Tag = slot, Content = content, IsEnabled = CanUse(slot) };
        AccentRow(content,row);
        AutomationProperties.SetName(row, $"{number} {date} {member}".Trim());
        AutomationProperties.SetAutomationId(row, $"InnSnapshotSlot{slot.Slot}");
        return row;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _back.IsEnabled = _save.IsEnabled = _load.IsEnabled = _list.IsEnabled = !busy;
        UpdateAction();
    }

    private void UpdateAction()
    {
        UpdateAutomaticRow();
        _execute.Content = _loading ? "ロードする" : "セーブする";
        AutomationProperties.SetName(_execute, (string)_execute.Content);
        _execute.IsEnabled = !_busy && Selected is { } slot && CanUse(slot);
        _selection.Text = _automaticSelected ? $"選択中：{AutomaticName}"
            : Selected is { } item ? $"選択中：{SlotNumber(item.Slot)}" : "操作できる枠がありません。";
    }

    private string AutomaticName => _autoSaveEnabled ? "オートセーブ" : "最後に保存した宿";

    internal static string SlotNumber(int slot) => $"#{slot:00}";

    private static string DateLabel(InnSnapshot slot) =>
        slot.SavedAtUnix is long value ? DateTimeOffset.FromUnixTimeSeconds(value).ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss") : "日時不明";

    internal Task<bool> ConfirmLoadAsync(XamlRoot root, InnSnapshot slot) => ConfirmAsync(root,
        slot.IsAutomatic ? $"{AutomaticName}をロードしますか？" : "このセーブデータをロードしますか？",
        "保存した時点の状態を、新しい宿として開きます。今の宿は上書きされません。", "ロードする");

    internal static Task<bool> ConfirmOverwriteAsync(XamlRoot root, InnSnapshot slot) => ConfirmAsync(root,
        $"{SlotNumber(slot.Slot)} に上書きしますか？", "選んだ枠のセーブデータを今の状態に置き換えます。", "上書きする");

    internal static async Task ShowErrorAsync(XamlRoot root, Exception error)
    {
        await Dialog(root, L.Get("Error.SnapshotTitle"), ErrorText(error), "", "OK").ShowAsync();
    }

    private static async Task<bool> ConfirmAsync(XamlRoot root, string title, string message, string primary) =>
        await Dialog(root, title, message, primary, "キャンセル").ShowAsync() == ContentDialogResult.Primary;

    private static CenteredActionDialog Dialog(XamlRoot root, string title, string message, string primary, string close)
    {
        var dialog = new CenteredActionDialog
        {
            XamlRoot = root, RequestedTheme = DisplayTheme, Background = FooterPaper, BorderBrush = Edge,
            Title = Text(title, 22, AccentText, role: FontRole.Heading), Content = Text(message, 17, Ink, role: FontRole.Dialog),
            PrimaryButtonText = primary, CloseButtonText = close, DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetName(dialog, title);
        return dialog;
    }

    internal static string ErrorText(Exception error) => ErrorMessages.Snapshot(error);

}
