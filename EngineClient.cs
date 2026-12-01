using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IWA;

internal sealed record InnView(string Name, string[] Members, bool HasCheckpoint, string Revision, AdventurerView[] Adventurers, bool SupportsRoster, string?[] MemberPortraits);
internal sealed record AdventurerView(long Id, string Name, int Level, AdventurerDraft Profile);

internal static class EngineClient
{
    public static string InnDirectory => Environment.GetEnvironmentVariable("IWA_INN_DIRECTORY") is { Length: > 0 } directory
        ? directory
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CardWirth REIWA", "Inns");

    public static Task<InnView> CreateAsync(string path, string name) =>
        SendAsync(path, new() { ["command"] = "inn_create", ["name"] = name });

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

    private static AdventurerView ReadAdventurer(JsonNode? item)
    {
        var profile = item!["profile"]!;
        string name = item["name"]!.GetValue<string>();
        return new(item["id"]!.GetValue<long>(), name, item["level"]!.GetValue<int>(),
            new(name, profile["sex"]!.GetValue<string>(), profile["age"]!.GetValue<string>(),
                profile["aptitude"]!.GetValue<string>(), profile["traits"]!.Deserialize<string[]>()!,
                profile["portrait"]?.GetValue<string>()));
    }

    public static Task<InnView> ReorderAsync(string path, int[] order, string revision) =>
        SendAsync(path, new() { ["command"] = "inn_reorder", ["order"] = JsonSerializer.SerializeToNode(order), ["revision"] = revision });

    private static async Task<InnView> SendAsync(string path, JsonObject request)
    {
        string executable = Environment.GetEnvironmentVariable("CARDWIRTHRE_ENGINE")
            ?? Path.Combine(AppContext.BaseDirectory, "cardwirth-engine.exe");
        if (!File.Exists(executable))
            throw new FileNotFoundException("CardWirthRE が見つかりません。セット版のフォルダーを確認してください。");
        request["version"] = 1;
        request["inn_path"] = path;
        var utf8 = new UTF8Encoding(false);
        using var engine = Process.Start(new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardInputEncoding = utf8, StandardOutputEncoding = utf8
        }) ?? throw new IOException("CardWirthRE を起動できませんでした。");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            await engine.StandardInput.WriteLineAsync(request.ToJsonString().AsMemory(), timeout.Token);
            engine.StandardInput.Close();
            string? line = await engine.StandardOutput.ReadLineAsync(timeout.Token);
            await engine.WaitForExitAsync(timeout.Token);
            var reply = JsonNode.Parse(line ?? throw new IOException("CardWirthRE の応答がありません。"));
            if (reply?["error"] is JsonNode error)
                throw new InvalidOperationException(error.GetValue<string>());
            var result = reply?["result"] ?? throw new IOException("宿の情報を取得できませんでした。");
            return new(result["name"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(path),
                result["members"]!.AsArray().Select((member, i) =>
                    member?["name"]?.GetValue<string>() ?? $"冒険者 {i + 1}").ToArray(),
                result["has_checkpoint"]!.GetValue<bool>(), result["revision"]!.GetValue<string>(),
                result["adventurers"]?.AsArray().Select(ReadAdventurer).ToArray() ?? [], result["adventurers"] is JsonArray,
                result["members"]!.AsArray().Select(member => member?["profile"]?["portrait"]?.GetValue<string>()).ToArray());
        }
        catch (OperationCanceledException)
        {
            if (!engine.HasExited) engine.Kill();
            throw new TimeoutException("CardWirthRE の応答がタイムアウトしました。宿を開き直してください。");
        }
    }
}
