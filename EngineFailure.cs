using System.Text.Json.Nodes;

namespace IWA;

// Keep the original Message available for diagnostics and older protocol checks.
internal class EngineFailure(string message, string code, string? name = null, Exception? inner = null)
    : InvalidOperationException(message, inner)
{
    internal string Code { get; } = code;
    internal string? Name { get; } = name;

    internal static EngineFailure FromReply(JsonNode reply, string message)
    {
        static string? Read(JsonNode? value) =>
            value is JsonValue scalar && scalar.TryGetValue<string>(out var text) ? text : null;

        string? code = Read(reply["error_code"]);
        string? name = reply["error_args"] is JsonObject args ? Read(args["name"]) ?? Read(args["reason"]) : null;
        if (string.IsNullOrWhiteSpace(code))
            (code, name) = LegacyReason(message);
        return code == "inn.conflict" ? new InnConflictException(message, fromEngine: true)
            : new EngineFailure(message, code, name);
    }

    // Only for v1 engines predating error_code. New codes do not depend on diagnostic wording.
    private static (string, string?) LegacyReason(string message)
    {
        const string missing = "missing WSN resource ";
        const string content = "unsupported WSN content ";
        const string eventContent = "unsupported WSN event content: ";
        if (message.StartsWith(missing, StringComparison.Ordinal))
            return ("scenario.missing_resource", message[missing.Length..]);
        if (message.StartsWith(content, StringComparison.Ordinal))
            return ("scenario.unsupported_content", message[content.Length..]);
        if (message.StartsWith(eventContent, StringComparison.Ordinal))
            return ("scenario.unsupported_content", message[eventContent.Length..]);

        int separator = message.LastIndexOf(": ", StringComparison.Ordinal);
        string reason = separator < 0 ? message : message[(separator + 2)..];
        string code = reason switch
        {
            "unknown command" => "engine.unknown_command",
            "unsupported protocol version" => "engine.version",
            "input is not a supported ZIP or WSN archive" => "scenario.invalid_archive",
            "input is not a CAB archive" => "scenario.invalid_cab",
            "input is not a supported LZH archive" => "scenario.invalid_lzh",
            "LZH archive uses an unsupported compression method" => "scenario.unsupported_compression",
            "unsupported scenario input; select a folder, Summary.wsm, Summary.xml, WSN, ZIP, CAB, LZH or LHA" => "scenario.unsupported_input",
            "scenario archive exceeds the input size limit" => "scenario.archive_limit",
            "scenario exceeds the expanded size limit" or
                "CAB exceeds the decompression work limit" => "scenario.expanded_limit",
            "archive or folder has too many entries" or
                "scenario input contains too many scenarios" => "scenario.entry_limit",
            "ZIP archive is empty or has too many entries" or
                "CAB is empty, has too many entries, or spans multiple files" or
                "LZH archive is empty" or
                "invalid or oversized scenario archive" => "scenario.archive_contents",
            "ZIP contains a symbolic link or special entry" or
                "LZH contains a symbolic link or special entry" or
                "scenario contains an unsafe file or folder name" or
                "scenario contains a reserved Windows device name" => "scenario.unsafe_entry",
            "scenario entry path is too long" or
                "scenario directory tree is too deep" or
                "CAB entry name is too long" => "scenario.long_path",
            "no readable CardWirth scenario was found; expected Summary.wsm, Summary.xml, or WSN" => "scenario.empty",
            "scenario source changed after inspection; inspect it again" => "scenario.source_changed",
            "scenario destination changed during import" => "scenario.destination_changed",
            "destination_directory must be an existing scenario folder" => "scenario.destination_missing",
            "cannot stage an import inside its source folder" => "scenario.nested_destination",
            "too many copies of this scenario already exist" => "scenario.duplicates",
            "scenario required coupons are not met" => "scenario.requirements_unmet",
            "missing WSN start area" or
                "missing Classic start area" or
                "invalid binary scenario format" or
                "expected a Summary.wsm, Summary.xml, or .wsn path" => "scenario.invalid",
            "inn already exists" or
                "destination already exists" => "inn.exists",
            "inn does not exist" => "inn.missing",
            "inn was changed by another session" => "inn.conflict",
            "committed inn was changed by another session" => "inn.committed_conflict",
            "inn has invalid party members" or
                "inn has invalid party money" => "inn.invalid",
            "unsupported inn save format or version" => "inn.unsupported",
            "inn editing session does not exist" or
                "inn editing session has no working save" => "inn.edit_missing",
            "inn editing session already exists" => "inn.edit_exists",
            "inn snapshot was changed by another session" => "snapshot.conflict",
            "restored inn requires a different name" => "snapshot.name",
            "inn snapshot does not exist" => "snapshot.missing",
            "cannot save an inn snapshot with a suspended adventure" or
                "resume or discard the saved adventure before committing the inn" => "snapshot.suspended",
            "party already has six members" => "party.full",
            "party is empty" or
                "card transfer requires a party" or
                "money redistribution requires a party" => "party.empty",
            "unknown adventurer" or
                "unknown party member" or
                "member_slot is outside the party" or
                "adventurer is not waiting at the inn" => "party.member",
            "party money is outside the available balance range" => "party.money",
            "技能の持ち札がいっぱいです。" or
                "the member's skill pocket is full" => "inventory.skill_full",
            "アイテムの持ち札がいっぱいです。" or
                "member's item pocket is full" => "inventory.item_full",
            "召喚獣の持ち札がいっぱいです。" => "inventory.beast_full",
            "この召喚獣は渡せません。" or
                "temporary beasts cannot be stored" => "inventory.bound",
            "習得した技能は荷物袋に移せません。" => "inventory.learned",
            "unknown card in the backpack" or
                "unknown card in the member's pocket" or
                "unknown skill at that index" or
                "unknown beast at that index" or
                "insufficient cards in source stack" => "inventory.missing",
            "no saved adventure" => "adventure.no_save",
            "unsupported WSN checkpoint version" or
                "unsupported NEXT checkpoint version" or
                "unsupported area checkpoint version" => "adventure.save_version",
            "no active adventure session" or
                "no active classic session" or
                "no active NEXT session" or
                "no adventure session" or
                "scenario already finished" => "adventure.inactive",
            "not in area" => "adventure.not_in_area",
            "invalid card target" => "battle.target",
            _ when message.Contains("invalid inn save:", StringComparison.Ordinal) ||
                message.Contains("invalid inn party:", StringComparison.Ordinal) ||
                message.Contains("invalid inn storage:", StringComparison.Ordinal) => "inn.invalid",
            _ => "engine.unknown"
        };
        return (code, null);
    }
}

internal sealed class InnConflictException(string message, Exception? inner = null, bool fromEngine = false)
    : EngineFailure(message, fromEngine ? "inn.conflict" : "local.conflict", inner: inner);

internal sealed class EngineDisconnectedException(string message, Exception inner) : IOException(message, inner);
