using System.Text.Json;

namespace IWA;

internal sealed record ScenarioBookmark(ScenarioView Work, bool Favorite = false, DateTimeOffset? LastPlayed = null,
    string[]? Tags = null, int? Position = null, string? MarkIcon = null, string? MarkColor = null)
{
    internal string Path => Work.Path;
    internal string Identity => Work.Identity;
}

internal sealed class ScenarioLibrary
{
    private static string LibraryPath => Path.GetFullPath(Path.Combine(ClientSettings.DirectoryPath, "scenario-library.json"));
    private readonly Dictionary<string, ScenarioBookmark> _entries = new(StringComparer.OrdinalIgnoreCase);
    internal IEnumerable<ScenarioBookmark> Entries => _entries.Values;
    internal long Revision { get; private set; }

    internal static ScenarioLibrary Load()
    {
        var library = new ScenarioLibrary();
        string path = LibraryPath;
        if (!File.Exists(path)) return library;
        foreach (var entry in JsonSerializer.Deserialize<ScenarioBookmark[]>(File.ReadAllText(path)) ?? [])
            if (entry?.Work is not null && !string.IsNullOrEmpty(entry.Path)) library._entries[entry.Identity] = entry;
        return library;
    }

    internal ScenarioBookmark Get(ScenarioView work) => _entries.TryGetValue(work.Identity, out var entry)
        ? entry with { Work = work } : new(work);

    internal void Save(params ScenarioBookmark[] updates)
    {
        var next = new Dictionary<string, ScenarioBookmark>(_entries, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in updates) next[entry.Identity] = entry;
        string path = LibraryPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(next.Values));
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        foreach (var entry in updates) _entries[entry.Identity] = entry;
        Revision++;
    }

    internal static void RecordPlay(ScenarioView work)
    {
        var library = Load();
        library.Save(library.Get(work) with { LastPlayed = DateTimeOffset.UtcNow });
    }
}
