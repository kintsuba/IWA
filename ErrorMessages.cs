using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using static IWA.LedgerTheme;
using System.Text.Json;

namespace IWA;

// Only explicitly localized application exceptions may pass their message through to the UI.
internal sealed class LocalizedException(string message, Exception? inner = null)
    : InvalidOperationException(message, inner);

internal static class ErrorMessages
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
        var result = new TextBlock { TextWrapping = TextWrapping.Wrap };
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
        var text = new TextBlock { Text = details, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var button = Button("エラーの詳細", ButtonRole.Subtle);
        button.Flyout = new Flyout { Content = new StackPanel
        {
            MaxWidth = 380, Spacing = 8, Children =
            {
                new ScrollViewer { MaxHeight = 200, Content = text },
                new TextBlock { Text = "共有する前に、個人名やフォルダー名が含まれていないか確認してください。", TextWrapping = TextWrapping.Wrap },
                copy, result
            }
        }};
        return button;
    }

    internal static string Describe(Exception error)
    {
        Trace.TraceWarning("{0}", error);
        return error switch
        {
            LocalizedException or EngineDisconnectedException => error.Message,
            InnConflictException { Code: "local.conflict" } => error.Message,
            EngineFailure failure => EngineReason(failure),
            UnauthorizedAccessException => L.Get("Error.Permission"),
            FileNotFoundException or DirectoryNotFoundException => L.Get("Error.Missing"),
            InvalidDataException or JsonException or FormatException => L.Get("Error.InvalidData"),
            IOException => L.Get("Error.IO"),
            TimeoutException => L.Get("Error.Timeout"),
            OperationCanceledException => L.Get("Error.Cancelled"),
            System.Net.Http.HttpRequestException => L.Get("Error.Network"),
            _ => L.Get("Error.Unknown")
        };
    }

    private static string EngineReason(EngineFailure failure)
    {
        string key = "Engine." + failure.Code;
        if (failure.Code == "inn.export_card" && !string.IsNullOrWhiteSpace(failure.Name))
            return L.Format("Error.InnExportCard", failure.Name);
        if (failure.Code is "scenario.missing_resource" or "scenario.unsupported_content")
            return string.IsNullOrWhiteSpace(failure.Name) ? L.Get("Engine.engine.unknown") : L.Format(key, failure.Name);
        return L.Find(key) ?? L.Get("Engine.engine.unknown");
    }

    internal static string Import(Exception error) =>
        error is EngineFailure { Code: "engine.unknown_command" }
            ? L.Get("Error.ImportUnsupported") : Describe(error);

    internal static string Snapshot(Exception error) => error switch
    {
        EngineFailure { Code: "inn.conflict" } => L.Get("Error.SnapshotConflict"),
        EngineFailure { Code: "inn.invalid" } => L.Get("Error.SnapshotInvalid"),
        EngineFailure { Code: "inn.unsupported" } => L.Get("Error.SnapshotUnsupported"),
        _ => Describe(error)
    };
}
