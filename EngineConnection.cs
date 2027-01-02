using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IWA;

internal sealed class EngineConnection : IAsyncDisposable
{
    private readonly Process _engine;
    private readonly SemaphoreSlim _exchange = new(1, 1);
    private HashSet<string>? _commands;
    private HashSet<string> _selected = new(StringComparer.Ordinal);
    private bool _poisoned;
    private HashSet<string> _formats = new(StringComparer.Ordinal);
    private static readonly object SelectionLock = new();
    private static string? _pinnedExecutable;
    private static byte[]? _pinnedDigest;
    internal static volatile bool RebootAutoSelection;

    private static string ExecutablePath() => Path.GetFullPath(
        Environment.GetEnvironmentVariable("CARDWIRTHRE_ENGINE")
        ?? Path.Combine(AppContext.BaseDirectory, "cardwirth-engine.exe"));

    // Actual IWA pins its executable at startup. A running instance may not
    // switch engine binaries between its multiple short-lived connections.
    internal static void PinExecutable()
    {
        lock (SelectionLock) _pinnedExecutable ??= ExecutablePath();
    }

    // IWA's baseline includes commands with no safe reduced-UI path.
    internal static readonly string[] RequiredCommands =
    [
        "hello", "inn_preflight", "list", "scenario_image", "scenario_material", "start", "choose", "click",
        "inn_create", "inn_get", "inn_add_member", "inn_register_adventurer",
        "inn_enlist_adventurer", "inn_reorder", "inn_dismiss_adventurer",
        "inn_inventory", "inn_move_card", "inn_set_party_money", "inn_switch_party", "inn_park_party", "inn_inspect_member", "inspect_member",
        "set_battle_action", "start_battle_round", "escape_battle", "accept_defeat",
        "open_camp", "close_camp", "adventure_inventory", "equip_skill", "unequip_skill",
        "use_skill", "equip_item", "unequip_item", "use_item", "finish_skill_moves",
        "resume", "discard_adventure", "save_adventure", "suspend",
        "inn_duplicate", "inn_delete", "inspect_scenario_import", "import_scenario",
        "inspect_inn_import", "import_inn", "export_py_inn",
        "inspect_next_transfer_inn", "export_next_transfer_inn",
        "skin_list", "inspect_skin_import", "import_skin", "inn_set_skin", "inn_grow_adventurer",
        "skin_system_open", "skin_system_close", "skin_system_cancel",
    ];
    internal static readonly string[] ClientCapabilities =
    [
        "visual_playback", "yield_waits", "capture_stage", "scenario_catalog", ScenarioCachePages.Capability, ScenarioCachePages.ListCapability, ScenarioCachePages.AccessCapability,
        "effect_booster_playback", "effect_booster_blend_capture", "effect_booster_checkpoint", "effect_booster_live_overlay", "effect_booster_screen_overlay", "numeric_display", "experimental_auto_selection", "field_card_menu_target", "spend_noeffect_card", "debug_trace", "debug_trace_decisions", "debug_checkpoints", "debug_stepping", "debug_diagnostics", "debug_cases"
    ];
    internal bool SupportsFormat(string format) => _formats.Contains(format);
    internal bool Supports(string command) => _commands?.Contains(command) == true;
    internal bool HasCapability(string capability) => _selected.Contains(capability);
    internal string EngineVersion { get; private set; } = "";


    private EngineConnection()
    {
        string executable;
        lock (SelectionLock) executable = _pinnedExecutable ?? ExecutablePath();
        if (!File.Exists(executable))
            throw new LocalizedException(L.Get("Error.EngineMissing"));
        var utf8 = new UTF8Encoding(false, true);
        var start = new ProcessStartInfo(executable)
        {
            Environment = { ["CARDWIRTH_MANAGED_PORTRAITS"] = DataFolders.Current.Portraits },
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardInputEncoding = utf8, StandardOutputEncoding = utf8
        };
        // Only this process receives the path selected in IWA. Neither the
        // scenario nor an inherited environment variable may choose a root.
        start.Environment.Remove("CARDWIRTH_MATERIAL_ROOT");
        if (ClientSettings.Load().MaterialFolder is { } material)
            start.Environment["CARDWIRTH_MATERIAL_ROOT"] = material;
        start.Environment["CARDWIRTH_SKIN_ROOT"] = DataFolders.Current.Skins;
        start.Environment["CARDWIRTH_DEBUG_ROOT"] = Path.Combine(ClientSettings.DirectoryPath, "ScenarioDebug");
        // Test inns isolate catalogue data from the normal profile just like settings.
        start.Environment["CARDWIRTHRE_CATALOG_CACHE"] = Path.Combine(ClientSettings.DirectoryPath, "Cache", "scenario-catalog-v1.sqlite3");
        lock (SelectionLock)
        {
            // Deny writes and deletion while checking and starting the image.
            using var binary = File.Open(executable, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (_pinnedExecutable is not null)
            {
                byte[] digest = System.Security.Cryptography.SHA256.HashData(binary);
                if (_pinnedDigest is not null && !_pinnedDigest.AsSpan().SequenceEqual(digest))
                    throw new LocalizedException("起動中にエンジンが変更されました。宿を保護するため、IWAを終了してから起動し直してください。");
                _pinnedDigest ??= digest;
            }
            _engine = Process.Start(start) ?? throw new LocalizedException(L.Get("Error.EngineStart"));
        }
        _engine.StandardInput.AutoFlush = true;
    }

    internal static async Task<EngineConnection> StartAsync(CancellationToken cancellation)
    {
        var connection = await Task.Run(() => new EngineConnection(), cancellation).ConfigureAwait(false);
        try
        {
            var reply = await connection.RequestAsync(new()
            {
                ["command"] = "hello",
                ["supported_versions"] = new JsonArray(1),
                ["client_capabilities"] = new JsonArray(ClientCapabilities.Select(c => (JsonNode?)JsonValue.Create(c)).ToArray())
            }, cancellation).ConfigureAwait(false);
            connection.Negotiate(reply);
            return connection;
        }
        catch (EngineFailure error) when (error.Code is "engine.unknown_command" or "engine.version")
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw new LocalizedException("この CardWirthRE は接続確認に対応していないか、通信仕様の版が異なります。対応するエンジンに切り替えてください。", error);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private void Negotiate(JsonNode reply)
    {
        static bool IsV1(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var version) && version == 1;
        static HashSet<string> Strings(JsonNode? n)
        {
            if (n is not JsonArray array || array.Any(item => item is not JsonValue v ||
                !v.TryGetValue<string>(out var value) || string.IsNullOrEmpty(value)))
                throw new LocalizedException("CardWirthRE の接続確認応答が正しくありません。");
            return array.Select(item => item!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        }
        if (!IsV1(reply["selected_version"]) || reply["protocol_versions"] is not JsonArray versions || !versions.Any(IsV1))
            throw new LocalizedException("CardWirthRE の通信仕様の版が異なります。IWA は v1 に対応しています。");
        if (reply["engine_version"] is not JsonValue engineVersion || !engineVersion.TryGetValue<string>(out var versionString)
            || string.IsNullOrWhiteSpace(versionString))
            throw new LocalizedException("CardWirthRE のバージョンを確認できません。");
        EngineVersion = versionString;
        _formats = Strings(reply["scenario_formats"]);
        if (!_formats.Contains("Classic") || !_formats.Contains("NEXT"))
            throw new LocalizedException("CardWirthRE に必須の Classic または NEXT 対応がありません。");
        _commands = Strings(reply["commands"]);
        var missing = RequiredCommands.Where(c => !_commands.Contains(c)).ToArray();
        if (missing.Length != 0)
            throw new LocalizedException("CardWirthRE に必要な操作がありません：" + string.Join("、", missing));
        var capabilities = Strings(reply["capabilities"]);
        var selected = Strings(reply["selected_capabilities"]);
        if (!selected.IsSubsetOf(capabilities) || selected.Any(c => !ClientCapabilities.Contains(c)))
            throw new LocalizedException("CardWirthRE の接続確認で、未提示の表示機能が選択されました。");
        _selected = selected;
        DebugCaseCapabilityAvailable=SupportsDebugCases;
        if (!Supports("scenario_scan_begin") || !Supports("scenario_scan_poll") || !Supports("scenario_scan_cancel"))
        {
            _selected.Remove("scenario_catalog");
            _selected.Remove(ScenarioCachePages.Capability);
            _selected.Remove(ScenarioCachePages.ListCapability);
            _selected.Remove(ScenarioCachePages.AccessCapability);
        }
        if (!Supports("ack_wait")) _selected.Remove("yield_waits");
        if (!Supports("ack_capture")) _selected.Remove("capture_stage");
        if (!Supports("ack_effect_booster_frame") || !Supports("effect_booster_image")) _selected.Remove("effect_booster_playback");
        if (!_selected.Contains("effect_booster_playback")) _selected.Remove("effect_booster_screen_overlay");
        if (!_selected.Contains("capture_stage") || !_selected.Contains("effect_booster_playback"))
            _selected.Remove("effect_booster_blend_capture");
        if (!_selected.Contains("effect_booster_blend_capture"))
        {
            _selected.Remove("effect_booster_checkpoint");
            _selected.Remove("effect_booster_live_overlay");
        }
    }

    internal void ConfigurePlayback(JsonObject request)
    {
        foreach (string capability in ClientCapabilities.Where(c => c != "numeric_display" && c != "effect_booster_live_overlay" && c != "scenario_catalog" && c != ScenarioCachePages.Capability && c != ScenarioCachePages.ListCapability && c != ScenarioCachePages.AccessCapability && c != "experimental_auto_selection" && c != "field_card_menu_target" && c != "spend_noeffect_card" && c != "debug_trace" && c != "debug_trace_decisions" && c != "debug_checkpoints" && c != "debug_stepping" && c != "debug_diagnostics"))
            request[capability] = HasCapability(capability);
    }

    internal JsonObject FieldCardUseRequest(string kind, int owner, int index, int? menu, int? member, bool next, bool spend)
    {
        if (kind is not ("item" or "skill") || owner < 0 || index < 0 || menu is < 0 || member is < 0 ||
            (menu.HasValue && (member.HasValue || next || !HasCapability("field_card_menu_target"))))
            throw new LocalizedException("このカードの対象を指定できません。");
        var request = new JsonObject { ["command"] = "use_" + kind,
            ["member_slot"] = owner, [kind + "_index"] = index };
        if (menu is int id) request["target_menu_id"] = id;
        if (member is int slot) request["target_member_slot"] = slot;
        if (!next && !spend && HasCapability("spend_noeffect_card")) request["spend_noeffect_card"] = false;
        return request;
    }

    private void ApplyOptionalFeatures(JsonObject result)
    {
        void Restrict(string field, params string[] commands)
        {
            if (result.ContainsKey(field) && commands.Any(c => !Supports(c))) result[field] = false;
        }
        Restrict("supports_shared_storage", "inn_move_storage_cards");
        Restrict("supports_dissolve_party", "inn_dissolve_party");
        Restrict("supports_inn_snapshots", "inn_snapshot_status", "inn_save_snapshot", "inn_restore_snapshot");
        Restrict("supports_inn_snapshot_slots", "inn_snapshot_list", "inn_save_snapshot", "inn_restore_snapshot");
        Restrict("supports_snapshot_delete", "inn_snapshot_list");
        Restrict("supports_inn_edit_sessions", "inn_edit_begin", "inn_edit_status", "inn_edit_commit", "inn_edit_discard");
        Restrict("supports_inn_album", "inn_album");
        Restrict("supports_utility_records", "inn_utility_funds", "inn_utility_stamp_status", "inn_utility_stamp_set");
        Restrict("supports_coupon_editor", "inn_coupon_list", "inn_edit_coupon");
        foreach (string field in new[] { "scenarios", "upsert" })
        if (result[field] is JsonArray scenarios)
        {
            for (int i = scenarios.Count - 1; i >= 0; i--)
                if (scenarios[i]?["format"] is JsonValue format && format.TryGetValue<string>(out var name) && !_formats.Contains(name))
                    scenarios.RemoveAt(i);
        }
    }

    internal static TimeSpan RequestTimeout(JsonObject request, TimeSpan? operationTimeout = null)
    {
        if (operationTimeout is { } specified) return specified;
        string? command = request["command"] is JsonValue value && value.TryGetValue<string>(out var name)
            ? name : null;
        // These requests can run a chain of scenario events before replying.
        return TimeSpan.FromSeconds(command switch
        {
            "start" or "resume" or "choose" or "click" or "ack_wait" or "ack_capture"
                or "ack_effect_booster_frame" or "start_battle_round" or "escape_battle"
                or "use_item" or "use_skill" => 90,
            _ => 15
        });
    }

    // One request in flight. Once writing starts, loss of the response is an
    // unknown outcome; never reuse the poisoned pipe or retry a mutation.
    internal static long? UtilityRequestVersion(JsonObject request)
    {
        if (request["utility_mode"]?.GetValue<bool>() != true &&
            request["allow_premium_discard"]?.GetValue<bool>() != true) return null;
        long version = NumericDisplay.ModeVersion;
        CheckUtilityRequestVersion(version);
        return version;
    }

    private static void CheckUtilityRequestVersion(long? version)
    {
        if (version is long expected && (!NumericDisplay.UtilityEnabled || NumericDisplay.ModeVersion != expected))
            throw new LocalizedException("操作モードが変更されたため、操作を取り消しました。");
    }

    internal string? DebugEnvironmentId { get; private set; }
    internal long DebugGeneration { get; private set; }
    internal string? DebugEnvironmentName { get; private set; }
    internal bool SupportsDebugCheckpoints => HasCapability("debug_checkpoints") && Supports("debug_environment") && Supports("debug_checkpoint");
    internal bool SupportsDebugStepping => SupportsDebugCheckpoints && HasCapability("debug_stepping") && Supports("debug_step");
    internal static volatile bool DebugCaseCapabilityAvailable;
    internal bool SupportsDebugCases=>HasCapability("debug_cases")&&Supports("debug_case")&&Supports("debug_run")&&Supports("debug_coverage");
    internal bool SupportsDebugDiagnostics=>SupportsDebugCheckpoints&&HasCapability("debug_diagnostics")&&Supports("debug_diagnostics");
    private DebugStepWindow? _stepWindow;

    internal async Task OpenDebugStepperAsync(CancellationToken cancellation)
    {
        if (!SupportsDebugStepping || DebugEnvironmentId is null) return;
        if (_stepWindow is { ClosedForStepping:false } existing) { existing.Activate(); existing.RequestPause(); return; }
        var window = new DebugStepWindow();
        _stepWindow = window;
        try
        {
            await RequestAsync(new() { ["command"]="debug_step", ["debug_action"]="configure", ["enabled"]=true, ["pause"]=true, ["conditions"]=new JsonArray() }, cancellation);
            window.Activate();
        }
        catch { window.CloseOnDispatcher(); throw; }
    }

    private JsonObject DebugRequest(string command, string action)
        => new() { ["command"]=command, ["debug_action"]=action, ["environment_id"]=DebugEnvironmentId, ["debug_generation"]=DebugGeneration };

    private async Task<JsonNode> ResolveDebugStepsAsync(JsonNode result, CancellationToken cancellation)
    {
        // Keep the exchange semaphore for the original operation. Other
        // game input cannot be queued into the parked RE interpreter.
        try
        {
            while (result["phase"]?.GetValue<string>() is "debug_yield" or "debug_paused")
            {
                var window=_stepWindow;
                bool paused=result["phase"]?.GetValue<string>()=="debug_paused";
                string mode;
                if(window is null || window.DisableRequested) mode="disable";
                else if(!paused) mode=window.TakePause()?"pause":"slice";
                else
                {
                    var history=await ExchangeAsync(new() { ["command"]="debug_trace_read", ["environment_id"]=DebugEnvironmentId, ["debug_generation"]=DebugGeneration, ["limit"]=32, ["details"]=true },cancellation,null).ConfigureAwait(false);
                    string? conditionError=null;
                    while(true)
                    {
                        mode=await window.WaitForActionAsync(result,history,cancellation,conditionError).ConfigureAwait(false);
                        if(mode=="disable" || window.DisableRequested) { mode="disable"; break; }
                        var configure=DebugRequest("debug_step","configure");
                        configure["enabled"]=true;configure["conditions"]=window.Conditions();
                        try
                        {
                            await ExchangeAsync(configure,cancellation,null).ConfigureAwait(false);
                            break;
                        }
                        catch(EngineFailure error) when(error.Code=="debug_step.rejected")
                        {
                            // RE rejected only the condition edit, not the parked operation.
                            // Keep its continuation ID and let the user correct or disable it.
                            conditionError=error.Message;
                        }
                    }
                }
                var next=DebugRequest("debug_step","continue");
                next["continuation_id"]=result["continuation_id"]?.DeepClone();next["mode"]=mode;
                result=await ExchangeAsync(next,cancellation,null).ConfigureAwait(false);
                if(mode=="disable")_stepWindow=null;
            }
            return result;
        }
        catch { Stop(); throw; } // A partially continued command is never retried.
    }

    internal async Task<JsonNode> RequestAsync(JsonObject request, CancellationToken cancellation, TimeSpan? operationTimeout = null,
        long? utilityVersion = null)
    {
        // Capture the generation before queuing to reject stale input after a restore.
        if (DebugEnvironmentId is { } environment) { request["environment_id"] ??= environment; request["debug_generation"] ??= DebugGeneration; }
        utilityVersion ??= UtilityRequestVersion(request);
        await _exchange.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            if (_poisoned) throw new EngineDisconnectedException(L.Get("Error.EngineDisconnected"), new IOException("Connection closed"));
            if (_commands is not null && request["command"]?.GetValue<string>() is { } name && !Supports(name))
                throw new EngineFailure("Operation not offered by engine: " + name, "engine.unknown_command");
            JsonNode? preflight = null;
            string? command = request["command"]?.GetValue<string>();
            // Before opening or mutating any existing inn, check storage version
            // on the same engine. Creating/importing a new destination is not
            // a preflight of an already-existing file.
            if (_commands is not null && request["inn_path"] is JsonValue path && command is not
                ("inn_preflight" or "inn_create" or "import_inn") && command is not null)
            {
                var check = new JsonObject { ["command"] = "inn_preflight", ["inn_path"] = path.DeepClone() };
                if (command != "inn_edit_begin" && request["edit_id"] is { } id) check["edit_id"] = id.DeepClone();
                if (request["revision"] is JsonValue revision) check["revision"] = revision.DeepClone();
                if (command == "inn_restore_snapshot") check["slot"] = request["slot"]?.DeepClone() ?? JsonValue.Create(1);
                preflight = await ExchangeAsync(check, cancellation, operationTimeout).ConfigureAwait(false);
                if (preflight["compatible"]?.GetValue<bool>() != true ||
                    preflight["revision"] is not JsonValue)
                    throw new LocalizedException("このエンジンで宿の保存形式を確認できませんでした。");
                if (command == "resume" && preflight["checkpoint"]?["format"]?.GetValue<string>() is { } savedFormat)
                {
                    var format = savedFormat switch { "classic" => "Classic", "next" => "NEXT", "wsn" => "WSN", _ => "" };
                    if (!SupportsFormat(format)) throw new LocalizedException("このエンジンは中断中のシナリオ形式に対応していません。");
                }
            }
            // Read-only compatibility preflight and semaphore waits must not
            // make a previously authorized editing operation valid again.
            CheckUtilityRequestVersion(utilityVersion);
            if (_stepWindow is { } step && command is not ("debug_step" or "debug_environment" or "debug_checkpoint" or "debug_trace_read" or "debug_trace_location" or "debug_trace_set" or "debug_diagnostics" or "debug_battle" or "debug_case" or "debug_run" or "debug_coverage"))
            {
                if (step.DisableRequested)
                {
                    var off=DebugRequest("debug_step","configure");off["enabled"]=false;
                    await ExchangeAsync(off,cancellation,null).ConfigureAwait(false);_stepWindow=null;
                }
                else if (step.TakePause())
                {
                    var pause=DebugRequest("debug_step","configure");pause["enabled"]=true;pause["pause"]=true;
                    await ExchangeAsync(pause,cancellation,null).ConfigureAwait(false);
                }
            }
            var result = await ExchangeAsync(request, cancellation, operationTimeout).ConfigureAwait(false);
            if (SupportsDebugStepping && DebugEnvironmentId is not null)
                result=await ResolveDebugStepsAsync(result,cancellation).ConfigureAwait(false);
            var debug = result["debug_environment"] ?? (command == "debug_environment" ? result : null);
            if (debug?["environment_id"] is JsonValue debugId && debug["debug_generation"] is JsonValue generation)
            { DebugEnvironmentId = debugId.GetValue<string>(); DebugGeneration = generation.GetValue<long>(); DebugEnvironmentName = debug["name"]?.GetValue<string>(); }
            if (command == "inn_get" && preflight is not null &&
                result["revision"]?.GetValue<string>() != preflight["revision"]?.GetValue<string>())
                throw new InnConflictException("事前確認のあとで宿が更新されました。開き直してください。");
            return result;
        }
        finally { _exchange.Release(); }
    }

    private async Task<JsonNode> ExchangeAsync(JsonObject request, CancellationToken cancellation, TimeSpan? operationTimeout)
    {
        request["version"] = 1;
        // This is a string-valued request option, not a playback boolean.
        if (HasCapability("experimental_auto_selection") && RebootAutoSelection)
            request["experimental_auto_selection"] = "reboot";
        else request.Remove("experimental_auto_selection");
        var display = NumericDisplay.Mode;
        if (HasCapability("numeric_display") && display != NumericDisplayMode.Standard)
            request["numeric_display"] = display == NumericDisplayMode.Debug ? "debug" : "numeric";
        else request.Remove("numeric_display");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(RequestTimeout(request, operationTimeout));
        try
        {
            await _engine.StandardInput.WriteLineAsync(request.ToJsonString().AsMemory(), timeout.Token);
            string? line = await _engine.StandardOutput.ReadLineAsync(timeout.Token);
            if (line is null) throw new IOException("CardWirthRE の応答がありません。");
            if (JsonNode.Parse(line) is not JsonObject reply)
                throw new JsonException("CardWirthRE の応答形式が正しくありません。");
            if (reply["version"] is not JsonValue version || !version.TryGetValue<int>(out var versionNumber) || versionNumber != 1)
                throw new JsonException("CardWirthRE の応答のプロトコル版が異なります。");
            if (reply.ContainsKey("result") == reply.ContainsKey("error"))
                throw new JsonException("CardWirthRE の応答には result または error の片方が必要です。");
            if (reply.ContainsKey("error"))
            {
                if (reply["error"] is not JsonValue error || !error.TryGetValue<string>(out var message))
                    throw new JsonException("CardWirthRE のエラー応答が正しくありません。");
                throw EngineFailure.FromReply(reply, message);
            }
            if (reply["result"] is not JsonObject result)
                throw new JsonException("CardWirthRE から正しい結果を取得できませんでした。");
            if (result.TryGetPropertyValue("phase", out var phase) && phase is not null &&
                (phase is not JsonValue phaseValue || !phaseValue.TryGetValue<string>(out var phaseName) ||
                 phaseName is not ("area" or "battle" or "battle_defeat" or "capture_stage" or
                    "defeat_accepted" or "effect_booster_playback" or "game_over" or "member_selection" or
                    "message" or "skill_learning" or "skin_system_cancelled" or "skin_system_closed" or
                    "suspended" or "wait" or "finished" or "debug_paused" or "debug_yield")))
                throw new JsonException("CardWirthRE から未対応の画面状態が返されました。");
            if (_commands is not null) ApplyOptionalFeatures(result);
            return result;
        }
        catch (OperationCanceledException error)
        {
            Stop();
            cancellation.ThrowIfCancellationRequested();
            throw new EngineDisconnectedException(L.Get("Error.EngineTimeout"), error);
        }
        catch (Exception error) when (error is IOException or JsonException or DecoderFallbackException)
        {
            Stop();
            throw new EngineDisconnectedException(error is JsonException ? L.Get("Error.EngineDisconnected") + " " + error.Message : L.Get("Error.EngineDisconnected"), error);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stepWindow?.CloseOnDispatcher();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            try { _engine.StandardInput.Close(); }
            catch (IOException) { }
            await _engine.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) { Stop(); }
        finally { _engine.Dispose(); }
    }

    private void Stop()
    {
        _poisoned = true;
        try { _engine.Kill(); }
        catch (InvalidOperationException) { } // It already exited.
    }
}
