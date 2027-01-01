using System.Text.Json;
using System.Text.Json.Nodes;

namespace IWA;

internal sealed record InnView(string Name, string[] Members, bool HasCheckpoint, string Revision,
    AdventurerView[] Adventurers, bool SupportsRoster, string?[] MemberPortraits, int SharedMoney, int PartyMoney,
    bool SupportsDismissAdventurer, bool SupportsSharedStorage = false, int? MaxMoney = null, bool SupportsDissolveParty = false, bool SupportsInnSnapshots = false, bool SupportsInnSnapshotSlots = false, bool SupportsInnEditSessions = false, bool SupportsInnAlbum = false,
    WaitingParty[]? WaitingParties = null, InspectorPerson[]? InspectorMembers = null, bool SupportsSnapshotDelete = false, InnSkin? Skin = null, bool SupportsSetDescription = false, bool SupportsLevelupSuspend = false, bool LevelupSuspended = false, bool SupportsCouponEditor = false, bool SupportsUtilityRecords = false);
internal sealed record WaitingParty(string? Name, string[] Members, int Money);
internal sealed record InnEditStatus(InnView? Inn, bool Dirty, bool Conflict, bool Closed, bool Committed);
internal sealed record AlbumEntry(string Name, int Level, AdventurerDraft? Profile, IReadOnlyDictionary<string, int> Coupons, string? SourcePortrait = null);
internal sealed record AgeProgression(string CurrentAge, string? NextAge, bool Retiring);
internal sealed record AdventurerView(long Id, string Name, int Level, AdventurerDraft? Profile, string? SourcePortrait = null, string? Description = null, InspectorPerson? Inspector = null, AgeProgression? Age = null)
{
    public string? Portrait => Profile?.Portrait ?? SourcePortrait;
}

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
    internal static string? InnOverride => Environment.GetEnvironmentVariable("IWA_INN_DIRECTORY") is { Length: > 0 } path ? path : null;
    internal static string DefaultInnDirectory => InnOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CardWirth REIWA", "Inns");

    public static string InnDirectory => DataFolders.Current.Inns;

    public static Task<InnView> CreateAsync(string path, string name, string? skinId = null)
    {
        var request = new JsonObject { ["command"] = "inn_create", ["name"] = name };
        if (skinId is null) request["initial_shared_money"] = 4000;
        else request["skin_id"] = skinId;
        return SendAsync(path, request);
    }

    internal static async Task<SkinCatalog> GetSkinsAsync() =>
        SkinCatalog.Read(await RequestAsync(new() { ["command"] = "skin_list" }));

    internal static async Task<(string Revision, SkinDefinition Definition)> InspectSkinImportAsync(string path)
    {
        var result = await RequestAsync(new() { ["command"] = "inspect_skin_import", ["path"] = path }, CancellationToken.None, ScenarioImportTimeout);
        return (result["source_revision"]!.GetValue<string>(), SkinDefinition.Read(result["definition"]!));
    }

    internal static async Task<string> ImportSkinAsync(string path, string revision)
    {
        var result = await RequestAsync(new() { ["command"] = "import_skin", ["path"] = path, ["source_revision"] = revision }, CancellationToken.None, ScenarioImportTimeout);
        return result["skin_id"]!.GetValue<string>();
    }

    internal static Task<InnView> SetSkinAsync(string path, string skinId, string revision, string? editId = null) =>
        SendAsync(path, new() { ["command"] = "inn_set_skin", ["skin_id"] = skinId, ["revision"] = revision }, editId);

    internal static async Task PreflightAsync(string path, string? editId = null)
    {
        var result = await RequestAsync(WithEdit(new() { ["command"] = "inn_preflight", ["inn_path"] = path }, editId));
        if (result["compatible"]?.GetValue<bool>() != true)
            throw new LocalizedException("このエンジンで宿の保存形式を確認できませんでした。");
    }

    public static Task<InnView> GetAsync(string path, string? editId = null) =>
        SendAsync(path, new() { ["command"] = "inn_get" }, editId);

    internal static async Task DiscardAdventureAsync(string path, string? editId, string revision) =>
        await RequestAsync(WithEdit(new() { ["command"] = "discard_adventure", ["inn_path"] = path, ["revision"] = revision }, editId));

    internal static async Task<AlbumEntry[]> GetAlbumAsync(string path, string? editId)
    {
        var result = await RequestAsync(WithEdit(new() { ["command"] = "inn_album", ["inn_path"] = path }, editId));
        return result["entries"]!.AsArray().Select((entry, index) =>
        {
            string name = entry!["name"]?.GetValue<string>() ?? $"冒険者 {index + 1}";
            return new AlbumEntry(name, entry["level"]!.GetValue<int>(), ReadProfile(name, entry["profile"]),
                entry["coupons"]!.Deserialize<Dictionary<string, int>>()!, CachePortrait(entry["source_profile"]?["portraits"]?.AsArray().FirstOrDefault()));
        }).ToArray();
    }

    public static Task<InnView> DuplicateAsync(string source, string destination, string name, string revision) =>
        SendAsync(source, new() { ["command"] = "inn_duplicate", ["destination"] = destination, ["name"] = name, ["revision"] = revision });

    public static Task<InnView> DeleteAsync(string path, string revision, InnSnapshot[]? slots)
    {
        JsonObject request = new() { ["command"] = "inn_delete", ["revision"] = revision };
        if (slots is not null)
            request["snapshot_revisions"] = JsonSerializer.SerializeToNode(slots.ToDictionary(s => s.Slot, s => s.Revision));
        return SendAsync(path, request);
    }

    public static Task<InnView> AddMemberAsync(string path, string name, string revision, string? editId = null) =>
        SendAsync(path, new() { ["command"] = "inn_add_member", ["name"] = name, ["revision"] = revision }, editId);

    public static Task<InnView> RegisterAsync(string path, AdventurerDraft draft, string revision, string? editId = null) =>
        SendAsync(path, new() {
            ["command"] = "inn_register_adventurer", ["revision"] = revision, ["name"] = draft.Name,
            ["father"] = draft.Father?.DeepClone(), ["mother"] = draft.Mother?.DeepClone(),
            ["profile"] = new JsonObject {
                ["sex"] = draft.Sex, ["age"] = draft.Age, ["aptitude"] = draft.Aptitude,
                ["traits"] = JsonSerializer.SerializeToNode(draft.Traits), ["portrait"] = draft.Portrait,
                ["race"] = draft.Race
            }
        }, editId);

    public static Task<InnView> EnlistAsync(string path, long id, string revision, string? editId = null) =>
        SendAsync(path, new() { ["command"] = "inn_enlist_adventurer", ["revision"] = revision, ["adventurer_id"] = id }, editId);

    internal static Task<InnView> AdjustLevelAsync(string path, long? adventurerId, int slot, int level,
        string revision, string? editId)
    {
        var request = new JsonObject { ["command"] = "inn_adjust_level", ["revision"] = revision, ["level"] = level };
        if (adventurerId is long id) request["adventurer_id"] = id;
        else request["member_slot"] = slot;
        return SendAsync(path, request, editId);
    }

    public static Task<InnView> SetDescriptionAsync(string path, long? adventurerId, int slot, string description,
        string revision, string? editId = null)
    {
        var request = new JsonObject { ["command"] = "inn_set_description", ["revision"] = revision, ["description"] = description };
        if (adventurerId is long id) request["adventurer_id"] = id;
        else request["member_slot"] = slot;
        return SendAsync(path, request, editId);
    }

    internal static async Task<CouponEditorSnapshot> CouponListAsync(string path, string revision,
        long? adventurerId, int slot, string? editId)
    {
        if (!NumericDisplay.UtilityEnabled) throw new LocalizedException("ユーティリティモードが有効ではありません。");
        var request = new JsonObject
        {
            ["command"] = "inn_coupon_list", ["inn_path"] = path, ["revision"] = revision, ["utility_mode"] = true
        };
        if (adventurerId is long id) request["adventurer_id"] = id;
        else request["member_slot"] = slot;
        var result = await RequestAsync(WithEdit(request, editId)).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        return new(result["name"]?.GetValue<string>(), result["revision"]!.GetValue<string>(),
            result["coupons"]!.AsArray().Select(row => new EditableCoupon(row!["name"]!.GetValue<string>(),
                row["value"]!.GetValue<int>(), row["hidden"]!.GetValue<bool>(), row["count"]!.GetValue<int>())).ToArray());
    }

    internal static Task<InnView> EditCouponAsync(string path, string revision, long? adventurerId,
        int slot, long modeVersion, CouponEdit edit, string? editId)
    {
        if (!NumericDisplay.UtilityEnabled || NumericDisplay.ModeVersion != modeVersion)
            throw new LocalizedException("モードが切り替わったため、称号を変更しませんでした。");
        var request = new JsonObject
        {
            ["command"] = "inn_edit_coupon", ["revision"] = revision, ["utility_mode"] = true,
            ["coupon_action"] = edit.Action, ["coupon_name"] = edit.Name
        };
        if (edit.Value is int value) request["coupon_value"] = value;
        if (adventurerId is long id) request["adventurer_id"] = id;
        else request["member_slot"] = slot;
        return SendAsync(path, request, editId);
    }

    public static Task<InnView> GrowAsync(string path, long id, bool retire, string revision, string? editId = null) =>
        SendAsync(path, new() { ["command"] = "inn_grow_adventurer", ["revision"] = revision, ["adventurer_id"] = id, ["confirm_retire"] = retire }, editId);

    public static Task<InnView> DismissAsync(string path, int slot, string revision, string? editId = null) =>
        SendAsync(path, new() { ["command"] = "inn_dismiss_adventurer", ["revision"] = revision, ["member_slot"] = slot }, editId);

    public static Task<InnView> SwitchPartyAsync(string path, int? index, string revision, string? editId) =>
        SendAsync(path, new() { ["command"] = index is null ? "inn_park_party" : "inn_switch_party",
            ["party_index"] = index, ["revision"] = revision }, editId);

    public static Task<InnView> DissolveAsync(string path, string revision, string? editId = null) =>
        SendAsync(path, new() { ["command"] = "inn_dissolve_party", ["revision"] = revision }, editId);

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
        return new(item["id"]!.GetValue<long>(), name, item["level"]!.GetValue<int>(), ReadProfile(name, item["profile"]),
            CachePortrait(item["portrait_image"]), item["description"]?.GetValue<string>(),
            InspectorData.ReadPerson(item, name, item["profile"]?["portrait"]?.GetValue<string>() ?? CachePortrait(item["portrait_image"])),
            item["age_progression"] is JsonNode age ? new AgeProgression(age["current_age"]!.GetValue<string>(), age["next_age"]?.GetValue<string>(), age["retiring"]!.GetValue<bool>()) : null);
    }

    private static AdventurerDraft? ReadProfile(string name, JsonNode? profile) =>
        profile is null ? null : new(name, profile["sex"]!.GetValue<string>(), profile["age"]!.GetValue<string>(),
            profile["aptitude"]!.GetValue<string>(), profile["traits"]!.Deserialize<string[]>()!, profile["portrait"]?.GetValue<string>(), profile["race"]?.GetValue<string>());

    public static Task<InnView> ReorderAsync(string path, int[] order, string revision, string? editId = null) =>
        SendAsync(path, new() { ["command"] = "inn_reorder", ["order"] = JsonSerializer.SerializeToNode(order), ["revision"] = revision }, editId);

    private static string? CachePortrait(JsonNode? image)
    {
        if (image is not JsonArray { Count: > 0 and <= 2097152 } pixels) return null;
        byte[] data = ScenarioImageLayers.ReadBytes(pixels);
        string key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));
        string directory = DataFolders.Current.ImportedPortraits;
        // Keep the existing cache naming convention, but classify the actual
        // PNG chunks (not a coincidental byte sequence in compressed data).
        using var imageStream = new MemoryStream(data, writable: false);
        bool mask = PortraitImages.UsesCornerKey(imageStream);
        string file = Path.Combine(directory, key + (mask ? ".cwkey" : ".img"));
        try
        {
            if (!File.Exists(file))
            {
                Directory.CreateDirectory(directory);
                string temp = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
                try
                {
                    File.WriteAllBytes(temp, data);
                    File.Move(temp, file, overwrite: true);
                }
                finally { File.Delete(temp); }
            }
            return file;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static Task<JsonNode> ExportPyInnAsync(string path, string revision, string destination) =>
        RequestAsync(new()
        {
            ["command"] = "export_py_inn", ["inn_path"] = path, ["revision"] = revision,
            ["destination_path"] = destination, ["include_managed_portraits"] = true
        }, default, ScenarioImportTimeout);

    internal static Task<JsonNode> InspectNextTransferInnAsync(string path, string revision, string destination) =>
        RequestAsync(new()
        {
            ["command"] = "inspect_next_transfer_inn", ["inn_path"] = path, ["revision"] = revision,
            ["destination_path"] = destination
        }, default, ScenarioImportTimeout);

    internal static Task<JsonNode> ExportNextTransferInnAsync(string path, string revision, string destination,
        bool allowPyOmissions = false) =>
        RequestAsync(new()
        {
            ["command"] = "export_next_transfer_inn", ["inn_path"] = path, ["revision"] = revision,
            ["destination_path"] = destination,
            ["allow_py_omissions"] = allowPyOmissions
        }, default, ScenarioImportTimeout);

    internal static Task<JsonNode> InspectInnImportAsync(string source) =>
        RequestAsync(new() { ["command"] = "inspect_inn_import", ["source_path"] = source }, default, ScenarioImportTimeout);

    internal static async Task<InnView> ImportInnAsync(string source, string path, string revision, bool partial)
    {
        var result = await RequestAsync(new()
        {
            ["command"] = "import_inn", ["source_path"] = source, ["inn_path"] = path,
            ["revision"] = revision, ["allow_partial"] = partial
        }, default, ScenarioImportTimeout).ConfigureAwait(false);
        return ReadInn(path, result);
    }

    private static readonly TimeSpan ScenarioImportTimeout = TimeSpan.FromMinutes(3);

    public static async Task<ScenarioImportInspection> InspectScenarioImportAsync(string path, CancellationToken cancellation)
    {
        await using var engine = await EngineConnection.StartAsync(cancellation).ConfigureAwait(false);
        var result = await engine.RequestAsync(new() { ["command"] = "inspect_scenario_import", ["path"] = path }, cancellation, ScenarioImportTimeout).ConfigureAwait(false);
        string? archive = engine.Supports("import_scenario_archive") && engine.Supports("scenario_scan_begin")
            && engine.Supports("scenario_documents") ? result["archive_source_revision"]?.GetValue<string>() : null;
        if (archive is { } digest && (digest.Length != 64 || digest.Any(c => !Uri.IsHexDigit(c)))) archive = null;
        return new(result["source_revision"]!.GetValue<string>(),
            result["scenarios"]!.AsArray().Select(entry => entry!["title"]!.GetValue<string>()).ToArray(), archive);
    }

    public static async Task<int> ImportScenarioAsync(string path, string revision, string destination, CancellationToken cancellation,
        string? archiveRevision = null)
    {
        var request = new JsonObject
        {
            ["command"] = archiveRevision is null ? "import_scenario" : "import_scenario_archive",
            ["path"] = path, ["source_revision"] = revision, ["destination_directory"] = destination
        };
        if (archiveRevision is not null) request["archive_source_revision"] = archiveRevision;
        var result = await RequestAsync(request, cancellation, ScenarioImportTimeout);
        return result["scenarios"]!.AsArray().Count;
    }

    internal static ScenarioView[] ReadScenarioRows(JsonNode? list)
    {
        var rows = list?.AsArray() ?? throw new LocalizedException("シナリオ一覧の応答が正しくありません。");
        if (rows.Any(item => item?["error"] is null && item?["requirements_met"] is null))
            throw new LocalizedException(L.Get("Error.ScenarioRequirementsEngine"));
        return rows.Select(item => new ScenarioView(
            item!["path"]!.GetValue<string>(), item["title"]?.GetValue<string>(), item["author"]?.GetValue<string>(),
            item["description"]?.GetValue<string>(), item["format"]?.GetValue<string>(),
            item["level_min"]?.GetValue<uint>(), item["level_max"]?.GetValue<uint>(),
            item["has_image"]?.GetValue<bool>() ?? false, item["error"] is not null,
            RequiresCoupons: item["requires_coupons"]?.GetValue<bool>(), RequirementsMet: item["requirements_met"]?.GetValue<bool>(),
            ArchiveMember: item["archive_member"]?.GetValue<string>(), ArchiveRevision: item["archive_revision"]?.GetValue<string>())).ToArray();
    }

    internal static JsonObject WithScenario(JsonObject request, ScenarioView work)
    {
        request["path"] = work.Path;
        if (work.CacheVersion is { } version) request["scenario_version"] = version;
        if (work.ArchiveMember is { } member)
        {
            request["archive_member"] = member;
            request["archive_revision"] = work.ArchiveRevision ?? throw new LocalizedException("書庫の内容を再確認してください。");
        }
        return request;
    }

    internal static async Task<(byte[] Primary, ScenarioImageLayers.Variant[] Variants)> GetScenarioImageAsync(
        ScenarioView work, CancellationToken cancellation, ScenarioArchiveDetails? session)
    {
        var request = WithScenario(new() { ["command"] = "scenario_image" }, work);
        var result = session is null
            ? await RequestAsync(request, cancellation, work.IsArchive ? ScenarioImportTimeout : null)
                .ConfigureAwait(ConfigureAwaitOptions.ForceYielding)
            : await session.RequestAsync(request, cancellation);
        var image = result["image"]!.AsArray();
        int total = image.Count;
        return (ScenarioImageLayers.ReadBytes(image),
            ScenarioImageLayers.ReadVariants(result["image_variants"], ref total));
    }

    private static Task<JsonNode> RequestScenarioDocumentAsync(JsonObject request, ScenarioView work,
        CancellationToken cancellation, ScenarioArchiveDetails? session)
    {
        WithScenario(request, work);
        return session is null ? RequestAsync(request, cancellation, ScenarioImportTimeout)
            : session.RequestAsync(request, cancellation);
    }

    internal static async Task<string[]> GetScenarioDocumentsAsync(ScenarioView work, CancellationToken cancellation,
        ScenarioArchiveDetails? session)
    {
        var result = await RequestScenarioDocumentAsync(new() { ["command"] = "scenario_documents" },
            work, cancellation, session).ConfigureAwait(false);
        return result["documents"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();
    }

    internal static async Task<string> GetScenarioDocumentAsync(ScenarioView work, string document,
        CancellationToken cancellation, ScenarioArchiveDetails? session)
    {
        var result = await RequestScenarioDocumentAsync(new() { ["command"] = "scenario_document", ["document"] = document },
            work, cancellation, session).ConfigureAwait(false);
        return result["text"]!.GetValue<string>();
    }

    internal static async Task<InspectorCard[]> InspectInnAdventurerAsync(string path, long id,
        string? editId = null)
    {
        var result = await RequestAsync(WithEdit(new() { ["command"] = "inn_inspect_member", ["inn_path"] = path,
            ["adventurer_id"] = id }, editId)).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        return ReadCards(result["cards"]).Select(card => InspectorData.Card(card)).ToArray();
    }

    internal static async Task<(InnView Inn, InventoryView Inventory)> GetInnInventoryAsync(string path, string? editId = null)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var inn = await GetAsync(path, editId).ConfigureAwait(false);
            var inventory = ReadInventory(await RequestAsync(WithEdit(new() { ["command"] = "inn_inventory", ["inn_path"] = path }, editId))
                .ConfigureAwait(ConfigureAwaitOptions.ForceYielding));
            if (inn.Revision == inventory.Revision) return (inn, inventory);
        }
        throw new InnConflictException(L.Get("Error.InventoryRetry"));
    }

    internal static async Task<InventoryView> MoveCardAsync(string path, string revision,
        InventoryCard card, int? owner, int member, string? editId = null) => ReadInventory(await RequestAsync(WithEdit(new()
    {
        ["command"] = "inn_move_card", ["inn_path"] = path, ["revision"] = revision,
        ["source"] = owner is null ? "backpack" : "member", ["member_slot"] = member,
        ["kind"] = card.Kind, ["card_index"] = card.Index,
    }, editId)).ConfigureAwait(ConfigureAwaitOptions.ForceYielding));

    internal static async Task<InventoryView> MoveStorageCardAsync(string path, string revision, InventoryCard card, bool fromStorage, string? editId = null) =>
        ReadInventory(await RequestAsync(WithEdit(new()
        {
            ["command"] = "inn_move_storage_cards", ["inn_path"] = path, ["revision"] = revision,
            ["source"] = fromStorage ? "storage" : "backpack",
            ["moves"] = new JsonArray(new JsonObject {
                ["kind"] = card.Kind, ["card_index"] = card.Index, ["quantity"] = 1
            })
        }, editId)).ConfigureAwait(ConfigureAwaitOptions.ForceYielding));

    // Both engine commands validate the full revision snapshot and commit atomically.
    internal static async Task<InventoryView> MoveCardsAsync(string path, string revision,
        IReadOnlyList<InventoryCard> cards, int? owner, int member, string? editId = null) =>
        ReadInventory(await RequestAsync(WithEdit(new()
        {
            ["command"] = "inn_move_cards", ["inn_path"] = path, ["revision"] = revision,
            ["source"] = owner is null ? "backpack" : "member",
            ["moves"] = new JsonArray(cards.Select(card => (JsonNode)new JsonObject
            {
                ["member_slot"] = member, ["kind"] = card.Kind, ["card_index"] = card.Index,
                ["quantity"] = owner is null ? card.BatchQuantity : 1u
            }).ToArray())
        }, editId)).ConfigureAwait(ConfigureAwaitOptions.ForceYielding));

    internal static async Task<InventoryView> MoveStorageCardsAsync(string path, string revision,
        IReadOnlyList<InventoryCard> cards, bool fromStorage, string? editId = null) =>
        ReadInventory(await RequestAsync(WithEdit(new()
        {
            ["command"] = "inn_move_storage_cards", ["inn_path"] = path, ["revision"] = revision,
            ["source"] = fromStorage ? "storage" : "backpack",
            ["moves"] = new JsonArray(cards.Select(card => (JsonNode)new JsonObject
            {
                ["kind"] = card.Kind, ["card_index"] = card.Index, ["quantity"] = card.BatchQuantity
            }).ToArray())
        }, editId)).ConfigureAwait(ConfigureAwaitOptions.ForceYielding));

    internal static async Task<InventoryView> DisposeCardAsync(string path, string revision,
        InventoryCard card, int? owner, bool fromStorage, string action, string? editId = null, bool allowPremiumDiscard = false)
    {
        var request = new JsonObject
        {
            ["command"] = "inn_dispose_card", ["inn_path"] = path, ["revision"] = revision,
            ["source"] = fromStorage ? "storage" : owner.HasValue ? "member" : "backpack",
            ["kind"] = card.Kind, ["card_index"] = card.Index, ["action"] = action,
        };
        if (owner is int slot) request["member_slot"] = slot;
        if (allowPremiumDiscard)
        {
            if (action != "discard" || !NumericDisplay.UtilityEnabled ||
                card.Disposal is not { UtilityDiscard: true, Discard: { Allowed: false, Reason: "premium" } })
                throw new LocalizedException("プレミアカードの破棄を許可できません。");
            request["allow_premium_discard"] = true;
        }
        if (action == "sell")
        {
            var offer = card.Disposal?.Sell;
            if (offer is not { Allowed: true, Amount: long amount, Account: string account })
                throw new LocalizedException("売却額を確認できませんでした。");
            request["expected_amount"] = amount;
            request["expected_account"] = account;
        }
        return ReadInventory(await RequestAsync(WithEdit(request, editId)).ConfigureAwait(ConfigureAwaitOptions.ForceYielding));
    }

    internal static Task<InnView> SetLevelupSuspendedAsync(string path, string revision, bool suspended, string? editId = null) =>
        SendAsync(path, new JsonObject { ["command"] = "inn_set_levelup_suspended", ["revision"] = revision, ["suspended"] = suspended }, editId);

    internal static Task<InnView> SetPartyMoneyAsync(string path, string revision, int money, string? editId = null) =>
        SendAsync(path, new() { ["command"] = "inn_set_party_money", ["revision"] = revision, ["money"] = money }, editId);

    internal static Task<InnView> SetUtilityFundsAsync(string path, string revision, int sharedMoney, int money, string? editId = null)
    {
        if (!NumericDisplay.UtilityEnabled) throw new LocalizedException("ユーティリティモードが解除されました。");
        return SendAsync(path, new() { ["command"] = "inn_utility_funds", ["revision"] = revision,
            ["utility_mode"] = true, ["shared_money"] = sharedMoney, ["money"] = money }, editId);
    }

    internal static async Task<bool> UtilityStampStatusAsync(string path, string revision, string title, string? editId = null)
    {
        if (!NumericDisplay.UtilityEnabled) throw new LocalizedException("ユーティリティモードが解除されました。");
        var reply = await RequestAsync(WithEdit(new() { ["command"] = "inn_utility_stamp_status", ["inn_path"] = path,
            ["revision"] = revision, ["utility_mode"] = true, ["title"] = title }, editId));
        if (reply["revision"]?.GetValue<string>() != revision || reply["title"]?.GetValue<string>() != title)
            throw new InnConflictException("済印の情報が更新されました。");
        return reply["present"]!.GetValue<bool>();
    }

    internal static Task<InnView> SetUtilityStampAsync(string path, string revision, string title, bool present, string? editId = null)
    {
        if (!NumericDisplay.UtilityEnabled) throw new LocalizedException("ユーティリティモードが解除されました。");
        return SendAsync(path, new() { ["command"] = "inn_utility_stamp_set", ["revision"] = revision,
            ["utility_mode"] = true, ["title"] = title, ["present"] = present }, editId);
    }

    internal static InventoryView ReadInventory(JsonNode result)
    {
        return new(result["revision"]?.GetValue<string>() ?? "", result["has_checkpoint"]?.GetValue<bool>() ?? false,
            ReadCards(result["backpack"]), result["pockets"]!.AsArray().Select(ReadCards).ToArray(),
            result["storage"] is JsonArray storage ? ReadCards(storage) : null,
            result["money"]?.GetValue<int>(), result["shared_money"]?.GetValue<int>(),
            result["supports_skill_moves"]?.GetValue<bool>() == true);
    }

    internal static InventoryCard[] ReadCards(JsonNode? cards) => cards!.AsArray().Select(card => new InventoryCard(
            card!["index"]!.GetValue<int>(), card["kind"]!.GetValue<string>(), card["name"]!.GetValue<string>(),
            card["description"]!.GetValue<string>(), card["quantity"]!.GetValue<uint>(),
            card["remaining_uses"]?.GetValue<uint>(), card["movable"]!.GetValue<bool>(),
            card["image"]?.AsArray() is { } image ? ScenarioImageLayers.ReadBytes(image) : null,
            card["skill_level"]?.GetValue<int>(), card["rarity"]?.GetValue<string>(), card.AsObject().ContainsKey("rarity"),
            card["max_uses"]?.GetValue<uint>(), card["recycle"]?.GetValue<bool>() == true,
            card["scenario"]?.GetValue<string>(), card["author"]?.GetValue<string>(), ScenarioImageLayers.Read(card["image_layers"]), NumericInspector.Read(card["numeric_details"]),
            CardDisposal.Read(card["disposal"]),
            card["keycodes"] is JsonArray keys
                ? keys.OfType<JsonValue>().Select(value => value.TryGetValue<string>(out var key) ? key : null).OfType<string>().ToArray()
                : null)).ToArray();

    internal static async Task<InnEditStatus> EditAsync(string command, string path, string editId, string? revision = null)
    {
        var request = new JsonObject { ["command"] = command, ["inn_path"] = path, ["edit_id"] = editId };
        if (revision is not null) request["revision"] = revision;
        var result = await RequestAsync(request).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        return new(result["members"] is null ? null : ReadInn(path, result), result["dirty"]?.GetValue<bool>() ?? false,
            result["conflict"]?.GetValue<bool>() ?? false, result["closed"]?.GetValue<bool>() ?? false,
            result["committed"]?.GetValue<bool>() ?? false);
    }

    internal static JsonObject WithEdit(JsonObject request, string? editId)
    {
        if (editId is not null) request["edit_id"] = editId;
        return request;
    }

    private static async Task<InnView> SendAsync(string path, JsonObject request, string? editId = null)
    {
        request["inn_path"] = path;
        var result = await RequestAsync(WithEdit(request, editId)).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        return ReadInn(path, result);
    }

    internal static InnView ReadInn(string path, JsonNode result)
    {
        return new(result["name"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(path),
            result["members"]!.AsArray().Select((member, i) =>
                member?["name"]?.GetValue<string>() ?? $"冒険者 {i + 1}").ToArray(),
            result["has_checkpoint"]!.GetValue<bool>(), result["revision"]!.GetValue<string>(),
            result["adventurers"]?.AsArray().Select(ReadAdventurer).ToArray() ?? [], result["adventurers"] is JsonArray,
            result["members"]!.AsArray().Select(member => member?["profile"]?["portrait"]?.GetValue<string>() ?? CachePortrait(member?["portrait_image"])).ToArray(),
            result["shared_money"]?.GetValue<int>() ?? 0, result["money"]!.GetValue<int>(),
            result["supports_dismiss_adventurer"]?.GetValue<bool>() ?? false,
            result["supports_shared_storage"]?.GetValue<bool>() ?? false, result["max_money"]?.GetValue<int>(),
            result["supports_dissolve_party"]?.GetValue<bool>() ?? false,
            result["supports_inn_snapshots"]?.GetValue<bool>() ?? false,
            result["supports_inn_snapshot_slots"]?.GetValue<bool>() ?? false,
            result["supports_inn_edit_sessions"]?.GetValue<bool>() ?? false,
            result["supports_inn_album"]?.GetValue<bool>() ?? false,
            result["waiting_parties"]?.AsArray().Select(p => new WaitingParty(
                p!["name"]?.GetValue<string>(),
                p["members"]!.AsArray().Select((m, i) => m?.GetValue<string>() ?? $"冒険者 {i + 1}").ToArray(),
                p["money"]!.GetValue<int>())).ToArray(),
            result["members"]!.AsArray().Select((member, i) => InspectorData.ReadPerson(member, $"冒険者 {i + 1}",
                member?["profile"]?["portrait"]?.GetValue<string>() ?? CachePortrait(member?["portrait_image"]))).ToArray(),
            result["supports_snapshot_delete"]?.GetValue<bool>() ?? false, InnSkin.Read(result["skin"]),
            result["supports_set_description"]?.GetValue<bool>() ?? false,
            result["supports_levelup_suspend"]?.GetValue<bool>() ?? false, result["levelup_suspended"]?.GetValue<bool>() ?? false,
            result["supports_coupon_editor"]?.GetValue<bool>() ?? false,
            result["supports_utility_records"]?.GetValue<bool>() ?? false);
    }

    private static async Task<JsonNode> RequestAsync(JsonObject request, CancellationToken cancellation = default, TimeSpan? operationTimeout = null)
    {
        cancellation.ThrowIfCancellationRequested();
        long? utilityVersion = EngineConnection.UtilityRequestVersion(request);
        await using var engine = await EngineConnection.StartAsync(cancellation).ConfigureAwait(false);
        return await engine.RequestAsync(request, cancellation, operationTimeout, utilityVersion).ConfigureAwait(false);
    }
}
