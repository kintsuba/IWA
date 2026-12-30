using System.Diagnostics;
using System.Text.Json;

namespace IWA;

// Only explicitly localized application exceptions may pass their message through to the UI.
internal sealed class LocalizedException(string message, Exception? inner = null)
    : InvalidOperationException(message, inner);

internal static partial class ErrorMessages
{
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
        if (failure.Code == "inventory.disposal_blocked") return CardDisposal.Reason(failure.Name);
        if (failure.Code == "inventory.disposal_quote_changed") return "売却条件が変わりました。もう一度確認してください。";
        if (failure.Code == "inventory.disposal_invalid") return "処分するカードの情報が一致しません。";
        if (failure.Code == "inventory.disposal_write") return "カードと残高を保存できませんでした。";
        if (failure.Code == "inventory.disposal_active") return "冒険中はカードを売却・破棄できません。";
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
