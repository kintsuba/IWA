using System.Globalization;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed record EditableCoupon(string Name, int Value, bool Hidden, int Count);
internal sealed record CouponEditorSnapshot(string? Name, string Revision, EditableCoupon[] Coupons);
internal sealed record CouponEdit(string Action, string Name, int? Value);

internal sealed record CouponEditorAccess(
    Func<string, long?, int, Task<CouponEditorSnapshot>> Load,
    Func<string, long?, int, long, CouponEdit, Task<InnView?>> Save)
{
    internal bool Available(InnView inn) => inn.SupportsCouponEditor && !inn.HasCheckpoint;

    internal async Task<InnView?> EditAsync(XamlRoot root, string name, string revision, long? id, int slot)
    {
        if (!NumericDisplay.UtilityEnabled) return null;
        long modeVersion = NumericDisplay.ModeVersion;
        var snapshot = await Load(revision, id, slot);
        if (snapshot.Revision != revision || snapshot.Name is { } actual && actual != name)
            throw new InnConflictException("編集対象の冒険者が更新されています。");
        if (!NumericDisplay.UtilityEnabled || NumericDisplay.ModeVersion != modeVersion) return null;
        var change = await CouponEditorDialog.ShowAsync(root, name, snapshot.Coupons);
        if (change is null) return null;
        if (!NumericDisplay.UtilityEnabled || NumericDisplay.ModeVersion != modeVersion)
            throw new LocalizedException("モードが切り替わったため、称号を変更しませんでした。");
        return await Save(revision, id, slot, modeVersion, change);
    }
}

internal static class CouponEditorDialog
{
    internal static async Task<CouponEdit?> ShowAsync(XamlRoot root, string member, EditableCoupon[] coupons)
    {
        string[] labels = ["新しい称号を追加", .. coupons.Select(row =>
            $"{row.Name}（{row.Value:+#;-#;0}点{(row.Hidden ? "・隠し称号" : "")}{(row.Count > 1 ? $"・{row.Count}件" : "")}）")];
        var selection = PaperSelector("編集する称号", labels);
        selection.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetAutomationId(selection, "CouponEditorSelection");
        var name = new CenteredEntry { HorizontalAlignment = HorizontalAlignment.Stretch, MaxLength = 256 };
        var value = new CenteredEntry { Text = "0", HorizontalAlignment = HorizontalAlignment.Stretch };
        StyleEntry(name, BodySize); StyleEntry(value, BodySize);
        AutomationProperties.SetName(name, "称号名");
        AutomationProperties.SetAutomationId(name, "CouponEditorName");
        AutomationProperties.SetName(value, "得点");
        AutomationProperties.SetAutomationId(value, "CouponEditorValue");
        var preview = Text("", NoteSize, Muted, role: FontRole.Dialog);
        preview.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(preview, "CouponEditorPreview");
        AutomationProperties.SetLiveSetting(preview, AutomationLiveSetting.Polite);
        var note = Text("変更は宿の記録に反映されます。レベルはこの操作では変わりません。保護された称号は一覧に表示しません。", NoteSize, Muted, role: FontRole.Dialog);
        note.TextWrapping = TextWrapping.Wrap;
        var content = Stack(8, FieldLabel("編集する称号"), selection, FieldLabel("称号名"), name,
            FieldLabel("得点（-9999～9999）"), value, preview, note);
        content.MinWidth = Math.Clamp(root.Size.Width - 130, 180, 420);
        var dialog = new CenteredActionDialog
        {
            XamlRoot = root, Title = Text($"「{member}」の称号を編集", 22, AccentText, role: FontRole.Heading),
            Content = new ScrollViewer { Content = content, MaxHeight = Math.Max(100, root.Size.Height - 185),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled },
            PrimaryButtonText = "追加", SecondaryButtonText = "削除", CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Close, PadActionsFromText = true
        };
        AutomationProperties.SetName(dialog, "称号を編集");
        EditableCoupon? Selected() => selection.SelectedIndex > 0 && selection.SelectedIndex <= coupons.Length
            ? coupons[selection.SelectedIndex - 1] : null;
        int? Score() => int.TryParse(value.Text.Trim().Normalize(NormalizationForm.FormKC),
            NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) && n >= -9999 && n <= 9999
            ? n : null;
        bool ValidNewName(string text) => !string.IsNullOrWhiteSpace(text) && Encoding.UTF8.GetByteCount(text) <= 256
            && !text.Any(char.IsControl) && text[0] is not ('＠' or '@' or '：' or ':' or '；' or ';')
            && !coupons.Any(row => row.Name == text);
        void Update()
        {
            var row = Selected();
            var score = Score();
            dialog.PrimaryButtonText = row is null ? "追加" : "得点を変更";
            dialog.IsPrimaryButtonEnabled = score.HasValue && (row is null ? ValidNewName(name.Text) : row.Value != score);
            dialog.IsSecondaryButtonEnabled = row is not null;
            preview.Foreground = score.HasValue ? AccentText : ErrorText;
            if (!score.HasValue) preview.Text = "範囲内の整数を入力してください。";
            else if (row is not null)
                preview.Text = $"「{row.Name}」の得点：{row.Value} → {score} 点。{(row.Count > 1 ? $"同名の{row.Count}件は得点を共有し、削除では全件を削除します。" : "削除するとこの称号を失います。")}";
            else if (!ValidNewName(name.Text))
            {
                preview.Foreground = ErrorText;
                preview.Text = "未登録の称号名を入力してください。";
            }
            else preview.Text = $"「{name.Text}」を {score} 点で追加します。";
        }
        bool syncing = false;
        selection.SelectionChanged += (_, _) =>
        {
            syncing = true;
            var row = Selected();
            name.IsReadOnly = row is not null;
            name.Text = row?.Name ?? "";
            value.Text = (row?.Value ?? 0).ToString(CultureInfo.InvariantCulture);
            syncing = false;
            Update();
        };
        name.TextChanged += (_, _) => { if (!syncing) Update(); };
        value.TextChanged += (_, _) => { if (!syncing) Update(); };
        dialog.BeforePrimaryAsync = () => Task.FromResult(dialog.IsPrimaryButtonEnabled);
        Update();
        var result = await dialog.ShowAsync();
        var selected = Selected();
        if (result == ContentDialogResult.Secondary && selected is not null)
            return new("delete", selected.Name, null);
        if (result != ContentDialogResult.Primary || Score() is not int finalScore ||
            (selected is null ? !ValidNewName(name.Text) : selected.Value == finalScore)) return null;
        return new(selected is null ? "add" : "set", selected?.Name ?? name.Text, finalScore);
    }
}
