using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

internal enum InnSnapshotAction { Close, Save, Restore }

internal static class InnSnapshotDialog
{
    internal static async Task<InnSnapshotAction> ChooseAsync(XamlRoot root, InnSnapshot snapshot, string? feedback, bool failed)
    {
        var status = Text(snapshot.Exists ? $"手動保存点：{DateLabel(snapshot)}" : "手動保存点はまだありません。",
            17, Ink, role: FontRole.Dialog);
        AutomationProperties.SetAutomationId(status, "InnSnapshotStatus");
        var body = new StackPanel { Spacing = 12, Children = { status } };
        if (!string.IsNullOrWhiteSpace(feedback))
        {
            var notice = Text(feedback, 16, failed ? LedgerTheme.ErrorText : AccentText, role: FontRole.Dialog);
            AutomationProperties.SetAutomationId(notice, "InnSnapshotNotice");
            body.Children.Add(notice);
        }

        var dialog = Create(root, "宿のセーブ", body, snapshot.Exists ? "上書き…" : "保存点を作る…", "閉じる");
        if (snapshot.Revision is not null) dialog.SecondaryButtonText = "別の宿として復元";
        return await dialog.ShowAsync() switch
        {
            ContentDialogResult.Primary => InnSnapshotAction.Save,
            ContentDialogResult.Secondary => InnSnapshotAction.Restore,
            _ => InnSnapshotAction.Close
        };
    }

    internal static async Task<bool> ConfirmSaveAsync(XamlRoot root, InnSnapshot snapshot, string name)
    {
        string title = snapshot.Exists ? "手動保存点を上書きしますか？" : "手動保存点を作りますか？";
        string message = snapshot.Exists
            ? $"前の保存点（{DateLabel(snapshot)}）を、今の「{name}」の状態に置き換えます。"
            : $"今の「{name}」の状態を手動保存点に保存します。";
        return await Create(root, title, Text(message, 17, Ink, role: FontRole.Dialog),
            snapshot.Exists ? "上書きする" : "保存する", "キャンセル").ShowAsync() == ContentDialogResult.Primary;
    }

    internal static async Task<string?> ChooseNameAsync(XamlRoot root, string source, HashSet<string> names)
    {
        string suggested = source + "（復元）";
        for (int i = 2; names.Contains(suggested); i++) suggested = $"{source}（復元 {i}）";
        var name = new CenteredEntry { Text = suggested };
        StyleEntry(name, 19);
        AutomationProperties.SetName(name, "復元する宿の名前");
        AutomationProperties.SetAutomationId(name, "RestoredInnName");
        var error = Text("", NoteSize, LedgerTheme.ErrorText, role: FontRole.Dialog);
        var body = new StackPanel
        {
            Spacing = 8, Children = { Text("元の宿はそのまま残ります。", 16, Ink, role: FontRole.Dialog),
                Text("復元する宿の名前", 16, Ink, role: FontRole.Dialog), name, error }
        };
        var dialog = Create(root, "別の宿として復元", body, "復元する", "キャンセル");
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