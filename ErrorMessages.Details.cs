using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using static IWA.LedgerTheme;

namespace IWA;

internal static partial class ErrorMessages
{
    internal static Button Details(Exception error)
    {
        var lines = new List<string>();
        for (Exception? cause = error; cause != null; cause = cause.InnerException)
        {
            var code = cause is EngineFailure failure ? failure.Code : cause.GetType().Name;
            lines.Add($"[{code}] {cause.Message}");
        }
        string details = string.Join(Environment.NewLine, lines);
        var copy = Button("詳細をコピー", ButtonRole.Standard);
        var result = new TextBlock { FontFamily = UiFonts.For(FontRole.Body), TextWrapping = TextWrapping.Wrap };
        copy.Click += (_, _) =>
        {
            try
            {
                var data = new DataPackage();
                data.SetText(details);
                Clipboard.SetContent(data);
                result.Text = "コピーしました。";
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("{0}", ex);
                result.Text = "コピーできませんでした。本文を選択してコピーしてください。";
            }
        };
        var text = new TextBlock { FontFamily = UiFonts.For(FontRole.Body), Text = details, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var button = Button("エラーの詳細", ButtonRole.Subtle);
        button.Flyout = new Flyout { Content = new StackPanel
        {
            MaxWidth = 380, Spacing = 8, Children =
            {
                new ScrollViewer { MaxHeight = 200, Content = text },
                new TextBlock { FontFamily = UiFonts.For(FontRole.Body), Text = "共有する前に、個人名やフォルダー名が含まれていないか確認してください。", TextWrapping = TextWrapping.Wrap },
                copy, result
            }
        }};
        return button;
    }
}
