
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.Storage.Pickers;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class MainWindow
{
    private async Task ExportInnAsync(XamlRoot root, InnEntry source, bool forNext)
    {
        if (source.View.HasCheckpoint)
            throw new LocalizedException("冒険を終えて保存してから書き出してください。");

        string title = forNext ? "NEXT向けに書き出す" : "Py形式で書き出す";
        if (forNext && !IsValidTransferFolderName(source.View.Name))
            throw new LocalizedException("宿の名前をWindowsのフォルダー名に使える名前に変更してから書き出してください。");
        var path = new CenteredEntry { PlaceholderText = @"例　C:\Transfer\風の宿" };
        StyleEntry(path, 16);
        FormSizing.Entry(path,@"C:\Users\Player\Documents\CardWirthPy\Yado\長い宿の名前");
        AutomationProperties.SetName(path, "書き出し先の新しい宿フォルダー");
        var browse = Button("保存先の親フォルダーを選択", ButtonRole.Standard);
        var note = Text(forNext
            ? $"「{source.View.Name}」の移行用フォルダーを作ります。NEXTのYadoに置き、NEXTで宿を開くと変換されます。個人用の荷物袋は復元されません。手動セーブは移行対象外です。NEXTに引き継げないPy固有の記録がある場合は、書き出す前に確認できます。"
            : $"「{source.View.Name}」の保存済みデータを新しいフォルダーに書き出します。手動セーブは含みません。試験機能のため、元の宿は残してください。", 16, role: FontRole.Dialog);
        var dialog = new CenteredActionDialog
        {
            XamlRoot = root, RequestedTheme = DisplayTheme, Title = Heading(title, 22),
            Content = Stack(note, path, browse), PrimaryButtonText = "書き出す", CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Close, IsPrimaryButtonEnabled = false
        };
        AutomationProperties.SetName(dialog, title);
        string Destination() => path.Text.Trim().Trim('"');
        path.TextChanged += (_, _) =>
        {
            string destination = Destination();
            dialog.IsPrimaryButtonEnabled = Path.IsPathFullyQualified(destination)
                && (!forNext || Path.GetFileName(Path.TrimEndingDirectorySeparator(destination)) == source.View.Name);
        };
        browse.Click += async (_, _) =>
        {
            browse.IsEnabled = false;
            try
            {
                var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
                picker.FileTypeFilter.Add("*");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                if (await picker.PickSingleFolderAsync() is { } folder)
                    path.Text = Path.Combine(folder.Path, forNext ? source.View.Name : "REIWA-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            }
            catch (Exception error) { note.Text = ErrorMessages.Describe(error); }
            finally { browse.IsEnabled = true; }
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        string destination = Destination();
        JsonNode result;
        try
        {
            if (forNext)
            {
                JsonNode preview = await EngineClient.InspectNextTransferInnAsync(
                    source.Path, source.View.Revision, destination);
                if (preview["omissions"] is not JsonArray omissions)
                    throw new LocalizedException("書き出し内容を確認できませんでした。対応するREIWAセット版を使ってください。");
                if (omissions.Count > 0 && !await ConfirmNextTransferOmissionsAsync(root, omissions))
                    return;
                result = await EngineClient.ExportNextTransferInnAsync(
                    source.Path, source.View.Revision, destination, allowPyOmissions: omissions.Count > 0);
            }
            else
            {
                result = await EngineClient.ExportPyInnAsync(source.Path, source.View.Revision, destination);
            }
        }
        catch (EngineFailure error) when (forNext && error.Code == "engine.unknown_command")
        {
            throw new LocalizedException("このエンジンはNEXT向け書き出しの事前確認に対応していません。対応するREIWAセット版を使ってください。");
        }
        catch (EngineFailure error) when (forNext && error.Code == "inn.next_transfer_blocked"
            && !string.IsNullOrWhiteSpace(error.Name))
        {
            throw new LocalizedException(error.Name);
        }
        catch (EngineFailure error) when (error.Code == "inn.export_portrait")
        {
            const string suffix = ": external portrait in Py export";
            if (error.Message.StartsWith("「", StringComparison.Ordinal)
                && error.Message.EndsWith(suffix, StringComparison.Ordinal))
                throw new LocalizedException(error.Message[..^suffix.Length]);
            throw;
        }
        var done = new CenteredActionDialog
        {
            XamlRoot = root, RequestedTheme = DisplayTheme, Title = Heading("宿を書き出しました", 22),
            Content = Text(forNext
                ? $"このフォルダーをNEXTのYadoに置いて、NEXTで宿を開いてください。\n{destination}"
                : $"冒険者 {result["adventurers"]}人、カード {result["cards"]}枚\n{destination}", 16, role: FontRole.Dialog),
            CloseButtonText = "OK", DefaultButton = ContentDialogButton.Close
        };
        await done.ShowAsync();
    }

    private async Task<bool> ConfirmNextTransferOmissionsAsync(XamlRoot root, JsonArray omissions)
    {
        var entries = new List<string>(omissions.Count);
        foreach (JsonNode? value in omissions)
        {
            if (value is not JsonObject omission
                || omission["detail"] is not JsonValue label || !label.TryGetValue<string>(out string? detail)
                || string.IsNullOrWhiteSpace(detail)
                || omission["count"] is not JsonValue number || !number.TryGetValue<int>(out int count) || count < 1)
                throw new LocalizedException("引き継がれない記録の詳細を確認できないため、書き出しを中止しました。");
            entries.Add($"・{detail}（{count}件）");
        }
        const string title = "引き継がれない記録があります";
        var list = new ScrollViewer
        {
            MaxHeight = 200,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = Text(string.Join("\n", entries), 16, role: FontRole.Dialog)
        };
        var confirm = new CenteredActionDialog
        {
            XamlRoot = root, RequestedTheme = DisplayTheme, Title = Heading(title, 22),
            Content = Stack(
                Text("次の記録はNEXTでは使えないため、移行先に含めません。元の宿には残ります。", 16, role: FontRole.Dialog),
                list),
            PrimaryButtonText = "除外して書き出す", CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetName(confirm, title);
        return await confirm.ShowAsync() == ContentDialogResult.Primary;
    }

    private static bool IsValidTransferFolderName(string name) =>
        !string.IsNullOrWhiteSpace(name) && !name.EndsWith('.') && !name.EndsWith(' ')
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private async Task<bool> ImportInnAsync(XamlRoot root)
    {
        CenteredActionDialog Dialog(string title, FrameworkElement body, string primary)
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

        var path = new CenteredEntry
        {
            PlaceholderText = @"例　C:\CardWirthPy\Yado\風の宿",
            EditorOpticalOffset = -1.5, PlaceholderOpticalOffset = -1.5
        };
        StyleEntry(path, 16);
        AutomationProperties.SetName(path, "移行元の宿フォルダー");
        var browse = Button("フォルダーを選択", ButtonRole.Standard);
        var explanation = Text("Py-Reboot、Classic、NEXTの宿を取り込めます。\nClassicとNEXTは試験対応です。\n\n冒険を終えて保存してください。\n次のファイルがある宿のフォルダーを選択してください。\nEnvironment.xml または Environment.wyd", 16, role: FontRole.Dialog);
        var instructions = new ScrollViewer
        {
            Content = explanation, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        AutomationProperties.SetName(instructions, "取り込みの説明");
        var selectBody = Stack(instructions, path, browse);
        void FitSelectBody()
        {
            selectBody.Width = Math.Clamp(root.Size.Width - 84, 0, 590);
            // Scroll only the instructions when space is limited, keeping the path and actions accessible.
            instructions.MaxHeight = Math.Max(64, root.Size.Height - 330);
        }
        FitSelectBody();
        var select = Dialog("宿の取り込み", selectBody, "内容を確認");
        select.PadCancelFromEmptyText = true;
        select.Resources["ContentDialogMaxWidth"] = 664d;
        select.DefaultButton = ContentDialogButton.Primary;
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
        // Keep the instructions wide on desktop, while following the window when it is resized.
        TypedEventHandler<XamlRoot, XamlRootChangedEventArgs> resize = (_, _) => FitSelectBody();
        root.Changed += resize;
        ContentDialogResult choice;
        try { choice = await select.ShowAsync(); }
        finally { root.Changed -= resize; }
        if (choice != ContentDialogResult.Primary) return false;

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
                FontFamily = UiFonts.For(FontRole.Dialog),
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
        ShowNotice("宿を取り込みました。", InfoBarSeverity.Success);
        return true;
    }
}
