using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class AdventureLog
{
    private readonly List<string> _entries = [];

    internal void Add(string? message, string? choice = null)
    {
        if (!string.IsNullOrWhiteSpace(choice)) _entries.Add($"選択　{choice}");
        if (!string.IsNullOrEmpty(message)) _entries.Add(message);
    }

    internal async Task ShowAsync(XamlRoot root, string scenario)
    {
        string content = string.Join(Environment.NewLine + Environment.NewLine, _entries);
        var text = Text(content.Length > 0 ? content : "このプレイ中の会話や戦闘の記録はまだありません。", 18);
        text.ClearValue(TextBlock.ForegroundProperty);
        text.IsTextSelectionEnabled = true;
        AutomationProperties.SetAutomationId(text, "AdventureLogText");
        var scroll = new ScrollViewer { Content = text, Height = Math.Clamp(root.Size.Height * 0.45, 90, 390),
            HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var note = Text("冒険を開始・再開してからの会話、選んだ返答、戦闘で使われたカードです。", 14);
        note.ClearValue(TextBlock.ForegroundProperty);
        var dialog = new CenteredActionDialog
        {
            XamlRoot = root, Title = "会話ログ", Content = new StackPanel { Spacing = 8, Children = { note, scroll } },
            PrimaryButtonText = "テキストに保存…", IsPrimaryButtonEnabled = content.Length > 0, CloseButtonText = "閉じる"
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = "冒険の会話ログ" };
            picker.FileTypeChoices.Add("テキスト文書", [".txt"]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker,
                Microsoft.UI.Win32Interop.GetWindowFromWindowId(root.ContentIslandEnvironment.AppWindowId));
            if (await picker.PickSaveFileAsync() is { } destination)
                await Windows.Storage.FileIO.WriteTextAsync(destination, scenario + Environment.NewLine + Environment.NewLine + content);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            await new CenteredActionDialog { XamlRoot = root, Title = "会話ログを保存できませんでした",
                Content = ErrorMessages.Describe(error), CloseButtonText = "閉じる" }.ShowAsync();
        }
    }
}
