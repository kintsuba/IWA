using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

internal enum InnSnapshotAction { Close, Save, Restore }

internal static class InnSnapshotDialog
{
    internal static string SlotNumber(int slot) => $"#{slot:00}";

    internal static async Task<InnSnapshotAction> ChooseAsync(XamlRoot root, InnSnapshot[] slots, bool multiSlot,
        string? feedback, bool failed)
    {
        int used = slots.Count(slot => slot.Exists);
        string summary = used == 0 ? "手動セーブはまだありません。"
            : multiSlot ? $"使用済み：{used} / {InnSnapshot.SlotCount} 枠"
            : $"手動保存点：{DateLabel(slots[0])}";
        var status = Text(summary, 17, Ink, role: FontRole.Dialog);
        AutomationProperties.SetAutomationId(status, "InnSnapshotStatus");
        var body = new StackPanel { Spacing = 12, Children = { status } };
        if (!string.IsNullOrWhiteSpace(feedback))
        {
            var notice = Text(feedback, 16, failed ? LedgerTheme.ErrorText : AccentText, role: FontRole.Dialog);
            AutomationProperties.SetAutomationId(notice, "InnSnapshotNotice");
            body.Children.Add(notice);
        }

        var dialog = Create(root, "宿のセーブ", body, multiSlot ? "セーブ枠を選ぶ" :
            used > 0 ? "上書き…" : "保存点を作る…", "閉じる");
        if (used > 0) dialog.SecondaryButtonText = "ロード";
        return await dialog.ShowAsync() switch
        {
            ContentDialogResult.Primary => InnSnapshotAction.Save,
            ContentDialogResult.Secondary => InnSnapshotAction.Restore,
            _ => InnSnapshotAction.Close
        };
    }

    internal static async Task<InnSnapshot?> ChooseSlotAsync(XamlRoot root, InnSnapshot[] slots, InnSnapshotAction action)
    {
        bool saving = action == InnSnapshotAction.Save;
        var byNumber = slots.ToDictionary(slot => slot.Slot);
        int vacant = Enumerable.Range(1, InnSnapshot.SlotCount).FirstOrDefault(number => !byNumber.ContainsKey(number));
        var body = new StackPanel { Spacing = 8, MinWidth = 260 };
        var rows = new StackPanel { Spacing = 5, Padding = new Thickness(4, 4, 8, 4) };
        var scroll = new ScrollViewer
        {
            Content = rows, MaxHeight = 252,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        AutomationProperties.SetAutomationId(scroll, "InnSnapshotSlotList");
        var dialog = Create(root, saving ? "セーブする枠を選ぶ" : "ロードする枠を選ぶ",
            body, saving && vacant > 0 ? $"空き枠に保存（{SlotNumber(vacant)}）" : "", "戻る");
        if (saving)
        {
            var showAll = new CheckBox { Content = Text("全枠", 16, Ink, role: FontRole.Dialog) };
            AutomationProperties.SetName(showAll, "全枠");
            showAll.Checked += (_, _) => Fill(true);
            showAll.Unchecked += (_, _) => Fill(false);
            body.Children.Add(showAll);
            if (vacant == 0)
                body.Children.Add(Text("空き枠がありません。上書きする枠を選んでください。", NoteSize, Muted));
        }
        body.Children.Add(scroll);
        InnSnapshot? chosen = null;

        void Fill(bool all)
        {
            rows.Children.Clear();
            var shown = all
                ? Enumerable.Range(1, InnSnapshot.SlotCount)
                    .Select(number => byNumber.TryGetValue(number, out var slot) ? slot : InnSnapshot.Empty(number))
                : slots.OrderBy(slot => slot.Slot);
            foreach (var slot in shown)
            {
                string summary = !slot.Exists ? "空き" : !slot.Valid ? $"{DateLabel(slot)} ・ データ破損" : DateLabel(slot);
                if (slot is { Valid: true, MemberNames.Length: > 0 })
                    summary += $"　{slot.MemberNames[0]}{(slot.MemberNames.Length > 1 ? $" ほか{slot.MemberNames.Length - 1}人" : "")}";
                string number = SlotNumber(slot.Slot);
                var row = Button("", ButtonRole.Standard, accessibleName: $"{number} {summary}");
                row.HorizontalAlignment = HorizontalAlignment.Stretch;
                row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                var content = new Grid { ColumnSpacing = 10 };
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
                content.ColumnDefinitions.Add(new ColumnDefinition());
                var description = Text(summary, 15, !slot.Exists ? Muted : slot.Valid ? Ink : LedgerTheme.ErrorText, role: FontRole.Dialog);
                content.Children.Add(Text(number, 15, AccentText, role: FontRole.Dialog));
                content.Children.Add(description);
                Grid.SetColumn(description, 1);
                row.Content = content;
                row.IsEnabled = saving ? !slot.Exists || slot.Revision is not null : slot.Valid;
                AutomationProperties.SetAutomationId(row, $"InnSnapshotSlot{slot.Slot}");
                row.Click += (_, _) => { chosen = slot; dialog.Hide(); };
                rows.Children.Add(row);
            }
            if (rows.Children.Count == 0)
                rows.Children.Add(Text("使用済みの枠はありません。", NoteSize, Muted));
            scroll.ChangeView(null, 0, null, disableAnimation: true);
        }

        Fill(false);
        var result = await dialog.ShowAsync();
        return chosen ?? (result == ContentDialogResult.Primary && vacant > 0 ? InnSnapshot.Empty(vacant) : null);
    }

    internal static async Task<bool> ConfirmSaveAsync(XamlRoot root, InnSnapshot snapshot, string name)
    {
        string title = snapshot.Exists ? "手動保存点を上書きしますか？" : "手動保存点を作りますか？";
        string message = snapshot.Exists
            ? $"{SlotNumber(snapshot.Slot)} のセーブデータ（{DateLabel(snapshot)}）を、今の「{name}」の状態に置き換えます。"
            : $"今の「{name}」の状態を手動保存点に保存します。";
        return await Create(root, title, Text(message, 17, Ink, role: FontRole.Dialog),
            snapshot.Exists ? "上書きする" : "保存する", "キャンセル").ShowAsync() == ContentDialogResult.Primary;
    }

    internal static async Task<string?> ChooseNameAsync(XamlRoot root, string source, HashSet<string> names, InnSnapshot? slot)
    {
        string suggested = source + "（復元）";
        for (int i = 2; names.Contains(suggested); i++) suggested = $"{source}（復元 {i}）";
        var name = new CenteredEntry { Text = suggested };
        StyleEntry(name, 19);
        AutomationProperties.SetName(name, "新しい宿の名前");
        AutomationProperties.SetAutomationId(name, "RestoredInnName");
        var error = Text("", NoteSize, LedgerTheme.ErrorText, role: FontRole.Dialog);
        var body = new StackPanel
        {
            Spacing = 8, Children = { Text("保存した時点の状態を、新しい宿として開きます。今の宿は上書きされません。", 16, Ink, role: FontRole.Dialog),
                Text("新しい宿の名前", 16, Ink, role: FontRole.Dialog), name, error }
        };
        if (slot is not null)
            body.Children.Insert(0, Text($"{SlotNumber(slot.Slot)}　{DateLabel(slot)}", NoteSize, Muted, role: FontRole.Dialog));
        var dialog = Create(root, "このセーブデータをロードしますか？", body, "ロードする", "キャンセル");
        void Validate()
        {
            string value = name.Text.Trim();
            error.Text = value.Length == 0 ? "宿の名前を入力してください。" :
                names.Contains(value) ? "同じ名前の宿がすでにあります。" : "";
            error.Visibility = error.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            dialog.IsPrimaryButtonEnabled = error.Visibility == Visibility.Collapsed;
        }
        name.TextChanged += (_, _) => Validate();
        dialog.Opened += (_, _) => { name.Focus(FocusState.Programmatic); name.SelectAll(); };
        Validate();
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? name.Text.Trim() : null;
    }

    internal static async Task ShowErrorAsync(XamlRoot root, Exception error) =>
        await Create(root, "手動保存点を開けませんでした", Text(ErrorText(error), 17, LedgerTheme.ErrorText,
            role: FontRole.Dialog), "", "閉じる").ShowAsync();

    internal static string ErrorText(Exception error)
    {
        const string sourceChanged = "inn was changed by another session";
        const string snapshotChanged = "inn snapshot was changed by another session";
        string detail = error.Message;
        if (detail.EndsWith(sourceChanged, StringComparison.Ordinal))
            return "他の操作で宿が更新されたため、保存しませんでした。最新の記録を読み直します。";
        if (detail.EndsWith(snapshotChanged, StringComparison.Ordinal))
            return "他の操作で手動保存点が更新されました。内容を確認してからやり直してください。";
        if (detail.EndsWith("restored inn requires a different name", StringComparison.Ordinal))
            return "保存点の宿とは別の名前を指定してください。";
        if (detail.Contains(": invalid inn save", StringComparison.Ordinal) ||
            detail.Contains(": invalid inn party", StringComparison.Ordinal) ||
            detail.Contains(": invalid inn storage", StringComparison.Ordinal))
            return "手動保存点のデータが壊れているため復元できません。元の宿は変更していません。";
        if (detail.Contains(": unsupported inn save format or version", StringComparison.Ordinal))
            return "この形式の手動保存点は復元できません。元の宿は変更していません。";
        if (detail.EndsWith("inn snapshot does not exist", StringComparison.Ordinal))
            return "手動保存点が見つかりません。";
        return $"操作できませんでした。{detail}";
    }

    private static string DateLabel(InnSnapshot snapshot) =>
        snapshot.SavedAtUnix is long value
            ? DateTimeOffset.FromUnixTimeSeconds(value).ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss")
            : "日時不明";

    private static ContentDialog Create(XamlRoot root, string title, UIElement body, string primary, string close)
    {
        var dialog = new PartyFundsDialog.LedgerConfirmationDialog
        {
            XamlRoot = root, RequestedTheme = DisplayTheme, Background = FooterPaper, BorderBrush = Edge,
            Title = Text(title, 22, AccentText, role: FontRole.Heading), Content = body,
            PrimaryButtonText = primary, CloseButtonText = close, DefaultButton = ContentDialogButton.Close
        };
        dialog.Resources["ContentDialogTopOverlay"] = PopupPaper;
        dialog.Resources["ContentDialogSeparatorBorderBrush"] = Edge;
        AutomationProperties.SetName(dialog, title);
        return dialog;
    }
}