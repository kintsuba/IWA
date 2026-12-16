using System.Text.Json;
using System.Text.Json.Nodes;

namespace IWA;

internal sealed record InnView(string Name, string[] Members, bool HasCheckpoint, string Revision,
    AdventurerView[] Adventurers, bool SupportsRoster, string?[] MemberPortraits, int SharedMoney, int PartyMoney,
    bool SupportsDismissAdventurer, bool SupportsSharedStorage = false, int? MaxMoney = null, bool SupportsDissolveParty = false, bool SupportsInnSnapshots = false, bool SupportsInnSnapshotSlots = false);
internal sealed record AdventurerView(long Id, string Name, int Level, AdventurerDraft? Profile);

internal sealed record InnSnapshot(bool Exists, long? SavedAtUnix, string? Revision, int Slot = 1,
    bool Valid = true, string[]? MemberNames = null)
{
    internal const int SlotCount = 100;
    internal const int AutomaticSlot = 0;
    internal bool IsAutomatic => Slot == AutomaticSlot;
    internal static InnSnapshot Empty(int slot) => new(false, null, null, slot);
}

internal static class EngineClient
{
    public static string InnDirectory => Environment.GetEnvironmentVariable("IWA_INN_DIRECTORY") is { Length: > 0 } directory
        ? directory
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CardWirth REIWA", "Inns");

    public static Task<InnView> CreateAsync(string path, string name) =>
        SendAsync(path, new() { ["command"] = "inn_create", ["name"] = name, ["initial_shared_money"] = 4000 });

    public static Task<InnView> GetAsync(string path) =>
        SendAsync(path, new() { ["command"] = "inn_get" });

    public static Task<InnView> DuplicateAsync(string source, string destination, string name, string revision) =>
        SendAsync(source, new() { ["command"] = "inn_duplicate", ["destination"] = destination, ["name"] = name, ["revision"] = revision });

    public static Task<InnView> DeleteAsync(string path, string revision) =>
        SendAsync(path, new() { ["command"] = "inn_delete", ["revision"] = revision });

    public static Task<InnView> AddMemberAsync(string path, string name, string revision) =>
        SendAsync(path, new() { ["command"] = "inn_add_member", ["name"] = name, ["revision"] = revision });

    public static Task<InnView> RegisterAsync(string path, AdventurerDraft draft, string revision) =>
        SendAsync(path, new() {
            ["command"] = "inn_register_adventurer", ["revision"] = revision, ["name"] = draft.Name,
            ["profile"] = new JsonObject {
                ["sex"] = draft.Sex, ["age"] = draft.Age, ["aptitude"] = draft.Aptitude,
                ["traits"] = JsonSerializer.SerializeToNode(draft.Traits), ["portrait"] = draft.Portrait
            }
        });

    public static Task<InnView> EnlistAsync(string path, long id, string revision) =>
        SendAsync(path, new() { ["command"] = "inn_enlist_adventurer", ["revision"] = revision, ["adventurer_id"] = id });

    public static Task<InnView> DismissAsync(string path, int slot, string revision) =>
        SendAsync(path, new() { ["command"] = "inn_dismiss_adventurer", ["revision"] = revision, ["member_slot"] = slot });

    public static Task<InnView> DissolveAsync(string path, string revision) =>
        SendAsync(path, new() { ["command"] = "inn_dissolve_party", ["revision"] = revision });

    internal static Task<InnSnapshot> SnapshotStatusAsync(string path) =>
        SnapshotAsync(path, new() { ["command"] = "inn_snapshot_status" });

    internal static Task<InnSnapshot> SaveSnapshotAsync(string path, string revision, InnSnapshot slot, bool multiSlot)
    {
        var request = new JsonObject { ["command"] = "inn_save_snapshot", ["revision"] = revision };
        if (multiSlot)
        {
            request["slot"] = slot.Slot;
            request["snapshot_revision"] = slot.Revision;
        }
        return SnapshotAsync(path, request);
    }

    internal static Task<InnView> RestoreSnapshotAsync(string source, string destination, string name, InnSnapshot slot, bool multiSlot)
    {
        var request = new JsonObject
        {
            ["command"] = "inn_restore_snapshot", ["destination"] = destination,
            ["name"] = name, ["snapshot_revision"] = slot.Revision
        };
        if (multiSlot) request["slot"] = slot.Slot;
        return SendAsync(source, request);
    }

    internal static async Task<InnSnapshot[]> ListSnapshotsAsync(string path)
    {
        var result = await RequestAsync(new() { ["command"] = "inn_snapshot_list", ["inn_path"] = path })
            .ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        return result["slots"]!.AsArray().Select(item => ReadSnapshot(item!, exists: true)).ToArray();
    }

    private static async Task<InnSnapshot> SnapshotAsync(string path, JsonObject request)
    {
        request["inn_path"] = path;
        var result = await RequestAsync(request).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        return ReadSnapshot(result, result["exists"]!.GetValue<bool>());
    }

    private static InnSnapshot ReadSnapshot(JsonNode result, bool exists) =>
        new(exists, result["saved_at_unix"]?.GetValue<long>(), result["snapshot_revision"]?.GetValue<string>(),
            result["slot"]?.GetValue<int>() ?? 1, result["valid"]?.GetValue<bool>() ?? true,
            result["member_names"]?.Deserialize<string[]>());
    private static AdventurerView ReadAdventurer(JsonNode? item)
    {
        string name = item!["name"]?.GetValue<string>() ?? "冒険者";
        return new(item["id"]!.GetValue<long>(), name, item["level"]!.GetValue<int>(),
            item["profile"] is { } profile ? new(name, profile["sex"]!.GetValue<string>(), profile["age"]!.GetValue<string>(),
                profile["aptitude"]!.GetValue<string>(), profile["traits"]!.Deserialize<string[]>()!,
                profile["portrait"]?.GetValue<string>()) : null);
    }

    public static Task<InnView> ReorderAsync(string path, int[] order, string revision) =>
        SendAsync(path, new() { ["command"] = "inn_reorder", ["order"] = JsonSerializer.SerializeToNode(order), ["revision"] = revision });

    public static async Task<ScenarioView[]> ListScenariosAsync(string directory, CancellationToken cancellation)
    {
        var result = await RequestAsync(new() { ["command"] = "list", ["directory"] = directory }, cancellation)
            .ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        return result["scenarios"]!.AsArray().Select(item => new ScenarioView(
            item!["path"]!.GetValue<string>(), item["title"]?.GetValue<string>(), item["author"]?.GetValue<string>(),
            item["description"]?.GetValue<string>(), item["format"]?.GetValue<string>(),
            item["level_min"]?.GetValue<uint>(), item["level_max"]?.GetValue<uint>(),
            item["has_image"]?.GetValue<bool>() ?? false, item["error"] is not null)).ToArray();
    }

    public static async Task<byte[]> GetScenarioImageAsync(string path, CancellationToken cancellation)
    {
        var result = await RequestAsync(new() { ["command"] = "scenario_image", ["path"] = path }, cancellation)
            .ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        return result["image"]!.AsArray().Select(value => value!.GetValue<byte>()).ToArray();
    }

    internal static async Task<(InnView Inn, InventoryView Inventory)> GetInnInventoryAsync(string path)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var inn = await GetAsync(path).ConfigureAwait(false);
            var inventory = ReadInventory(await RequestAsync(new() { ["command"] = "inn_inventory", ["inn_path"] = path })
                .ConfigureAwait(ConfigureAwaitOptions.ForceYielding));
            if (inn.Revision == inventory.Revision) return (inn, inventory);
        }
        throw new InnConflictException("宿が続けて更新されました。宿へ戻って荷物袋を開き直してください。");
    }

    internal static async Task<InventoryView> MoveCardAsync(string path, string revision,
        InventoryCard card, int? owner, int member) => ReadInventory(await RequestAsync(new()
    {
        ["command"] = "inn_move_card", ["inn_path"] = path, ["revision"] = revision,
        ["source"] = owner is null ? "backpack" : "member", ["member_slot"] = member,
        ["kind"] = card.Kind, ["card_index"] = card.Index,
    }).ConfigureAwait(ConfigureAwaitOptions.ForceYielding));

    internal static async Task<InventoryView> MoveStorageCardAsync(string path, string revision, InventoryCard card, bool fromStorage) =>
        ReadInventory(await RequestAsync(new()
        {
            ["command"] = "inn_move_storage_cards", ["inn_path"] = path, ["revision"] = revision,
            ["source"] = fromStorage ? "storage" : "backpack",
            ["moves"] = new JsonArray(new JsonObject {
                ["kind"] = card.Kind, ["card_index"] = card.Index, ["quantity"] = 1
            })
        }).ConfigureAwait(ConfigureAwaitOptions.ForceYielding));

    internal static Task<InnView> SetPartyMoneyAsync(string path, string revision, int money) =>
        SendAsync(path, new() { ["command"] = "inn_set_party_money", ["revision"] = revision, ["money"] = money });

    internal static InventoryView ReadInventory(JsonNode result)
    {
        static InventoryCard[] ReadCards(JsonNode? cards) => cards!.AsArray().Select(card => new InventoryCard(
            card!["index"]!.GetValue<int>(), card["kind"]!.GetValue<string>(), card["name"]!.GetValue<string>(),
            card["description"]!.GetValue<string>(), card["quantity"]!.GetValue<uint>(),
            card["remaining_uses"]?.GetValue<uint>(), card["movable"]!.GetValue<bool>(),
            card["image"]?.AsArray().Select(value => value!.GetValue<byte>()).ToArray(),
            card["skill_level"]?.GetValue<int>(), card["rarity"]?.GetValue<string>(), card.AsObject().ContainsKey("rarity"),
            card["max_uses"]?.GetValue<uint>(), card["recycle"]?.GetValue<bool>() == true)).ToArray();
        return new(result["revision"]?.GetValue<string>() ?? "", result["has_checkpoint"]?.GetValue<bool>() ?? false,
            ReadCards(result["backpack"]), result["pockets"]!.AsArray().Select(ReadCards).ToArray(),
            result["storage"] is JsonArray storage ? ReadCards(storage) : null);
    }

    private static async Task<InnView> SendAsync(string path, JsonObject request)
    {
        request["inn_path"] = path;
        var result = await RequestAsync(request).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        return new(result["name"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(path),
            result["members"]!.AsArray().Select((member, i) =>
                member?["name"]?.GetValue<string>() ?? $"冒険者 {i + 1}").ToArray(),
            result["has_checkpoint"]!.GetValue<bool>(), result["revision"]!.GetValue<string>(),
            result["adventurers"]?.AsArray().Select(ReadAdventurer).ToArray() ?? [], result["adventurers"] is JsonArray,
            result["members"]!.AsArray().Select(member => member?["profile"]?["portrait"]?.GetValue<string>()).ToArray(),
            result["shared_money"]?.GetValue<int>() ?? 0, result["money"]!.GetValue<int>(),
            result["supports_dismiss_adventurer"]?.GetValue<bool>() ?? false,
            result["supports_shared_storage"]?.GetValue<bool>() ?? false, result["max_money"]?.GetValue<int>(),
            result["supports_dissolve_party"]?.GetValue<bool>() ?? false,
            result["supports_inn_snapshots"]?.GetValue<bool>() ?? false,
            result["supports_inn_snapshot_slots"]?.GetValue<bool>() ?? false);
    }

    private static async Task<JsonNode> RequestAsync(JsonObject request, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        await using var engine = await EngineConnection.StartAsync(cancellation).ConfigureAwait(false);
        return await engine.RequestAsync(request, cancellation).ConfigureAwait(false);
    }
}
