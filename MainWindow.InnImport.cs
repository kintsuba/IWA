
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class MainWindow
{
    private async Task<bool> ImportInnAsync(XamlRoot root)
    {
        ContentDialog Dialog(string title, FrameworkElement body, string primary)
        {
            var dialog = new CenteredActionDialog
            {
                XamlRoot = root, RequestedTheme = DisplayTheme,
                Title = Heading(title, 22), Content = body,
                PrimaryButtonText = primary, CloseButtonText = "キャンセル",
                DefaultButton = ContentDialogButton.Close
            };
            AutomationProperties.SetName(dialog, title);
            return dialog;
        }

        var path = new CenteredEntry { PlaceholderText = @"例　C:\CardWirthPy\Yado\風の宿" };
        StyleEntry(path, 16);
        AutomationProperties.SetName(path, "移行元の宿フォルダー");
        var browse = Button("フォルダーを選択", ButtonRole.Standard);
        var explanation = Text("Py-Reboot、Classic、NEXTの宿を取り込めます。ClassicとNEXTは試験対応です。冒険を終えて保存し、Environment.xml または Environment.wyd のあるフォルダーを指定してください。", 16, role: FontRole.Dialog);
        var select = Dialog("宿の取り込み", Stack(explanation, path, browse), "内容を確認");
        select.IsPrimaryButtonEnabled = false;
        path.TextChanged += (_, _) => select.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(path.Text);
        browse.Click += async (_, _) =>
        {
            browse.IsEnabled = false;
            try
            {
                var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
                picker.FileTypeFilter.Add("*");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                if (await picker.PickSingleFolderAsync() is { } folder) path.Text = folder.Path;
            }
            catch (Exception error) { explanation.Text = L.Format("Error.InnPath", ErrorMessages.Describe(error)); }
            finally { browse.IsEnabled = true; }
        };
        if (await select.ShowAsync() != ContentDialogResult.Primary) return false;

        string source = path.Text.Trim().Trim('"');
        var preview = await EngineClient.InspectInnImportAsync(source);
        var warnings = preview["warnings"]!.AsArray();
        bool needsConsent = warnings.Count > 0;
        bool partial = warnings.Any(w => w!["kind"]?.GetValue<string>() != "merge_personal_backpack");
        string sourceFormat = preview["format"]!.GetValue<string>();
        string format = sourceFormat == "CardWirthPy"
            ? "Py-Reboot" : $"{sourceFormat}（データ版 {preview["version"]}・試験対応）";
        var body = Stack(
            Text($"「{preview["name"]}」　{format}", 18, role: FontRole.Dialog),
            Text($"冒険者 {preview["adventurers"]}人　パーティ {preview["parties"]}組\nカード {preview["cards"]}枚　アルバム {preview["album"]}人", 16, role: FontRole.Dialog),
            Text("元の宿は変更しません。", 15, role: FontRole.Dialog));
        if (needsConsent)
        {
            body.Children.Add(Text($"移行時の注意事項　{warnings.Count}件（除外カード {preview["skipped_cards"]}枚）", 16, AccentText, role: FontRole.Dialog));
            var details = new TextBlock
            {
                Text = string.Join("\n\n", warnings.Select(w => $"{w!["target"]}\n{w["reason"]}")),
                TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true
            };
            body.Children.Add(new ScrollViewer { MaxHeight = 155, Content = details });
        }
        var confirm = Dialog("取り込み内容の確認", body, partial ? "一部を除いて取り込む" : needsConsent ? "統合して取り込む" : "取り込む");
        if (await confirm.ShowAsync() != ContentDialogResult.Primary) return false;

        string destination = Path.Combine(EngineClient.InnDirectory, $"{Guid.NewGuid():N}.json");
        var view = await EngineClient.ImportInnAsync(source, destination, preview["revision"]!.GetValue<string>(), needsConsent);
        SetInns(_inns.Append(new InnEntry(destination, view)), destination);
        _creationResult.Text = "取込完了";
        return true;
    }
}
