using System.Text;

namespace IWA;

internal sealed record ScenarioView(string Path, string? Title, string? Author, string? Description,
    string? Format, uint? LevelMin, uint? LevelMax, bool HasImage, bool Unreadable, bool Missing = false, bool? RequiresCoupons = null, bool? RequirementsMet = null,
    string? ArchiveMember = null, string? ArchiveRevision = null,
    [property: System.Text.Json.Serialization.JsonIgnore] string? CacheVersion = null,
    [property: System.Text.Json.Serialization.JsonIgnore] string? PosterVersion = null,
    [property: System.Text.Json.Serialization.JsonIgnore] bool? ContentUnlocked = null)
{
    // Real filesystem paths and member names are kept separate. NUL cannot occur
    // in either, and is only used as an in-memory dictionary identity delimiter.
    internal string Identity => IdentityFor(Path, ArchiveMember);
    internal static string IdentityFor(string path, string? member) => member is null ? path : path + "\0" + member;
    internal bool IsArchive => ArchiveMember is not null;
    internal bool IsArchiveFile => System.IO.Path.GetExtension(Path).ToLowerInvariant() is ".zip" or ".cab" or ".lzh" or ".lha" or ".7z";
    internal bool IsPackedWsn => System.IO.Path.GetExtension(Path).Equals(".wsn", StringComparison.OrdinalIgnoreCase);
    internal bool IsPacked => IsArchiveFile || IsPackedWsn;
    internal string Name => string.IsNullOrWhiteSpace(Title)
        ? IsPacked ? System.IO.Path.GetFileName(Path) : Directory.GetParent(Path)?.Name ?? Path
        : Title;
    internal string? ArchiveLocation => ArchiveMember is { } member
        ? System.IO.Path.GetFileName(Path) + " / " + member : IsPackedWsn ? System.IO.Path.GetFileName(Path) : null;
    internal string? Level => (LevelMin, LevelMax) switch
    {
        (0, uint max) => $"Lv. {max} 以下",
        (uint min, uint max) when min == max => $"Lv. {min}",
        (uint min, uint max) => $"Lv. {min}–{max}",
        _ => null
    };
}

internal sealed class ScenarioFolder(string path, ScenarioFolder? parent = null)
{
    internal string DirectoryPath { get; } = path;
    internal string Name => new DirectoryInfo(DirectoryPath).Name;
    internal ScenarioFolder? Parent { get; } = parent;
    internal Dictionary<string, ScenarioFolder> Folders { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal List<ScenarioView> Scenarios { get; } = [];
    internal int Count { get; private set; }

    internal IEnumerable<ScenarioView> AllScenarios() =>
        Scenarios.Concat(Folders.Values.SelectMany(folder => folder.AllScenarios()));

    internal static ScenarioFolder FromListing(string directory, IEnumerable<ScenarioView> scenarios)
    {
        var root = new ScenarioFolder(directory);
        foreach (var scenario in scenarios)
        {
            string scenarioDirectory = Path.GetDirectoryName(scenario.Path)!;
            string relative = Path.GetRelativePath(directory, scenarioDirectory);
            if (Path.IsPathRooted(relative) || relative == ".." ||
                relative.StartsWith("..\\", StringComparison.Ordinal)) continue;

            var folder = root;
            folder.Count++;
            // Loose Summary files occupy a quest folder; archives appear in the folder
            // where the player placed the actual file, not its parent.
            var parts = relative.Split(Path.DirectorySeparatorChar);
            foreach (string part in (scenario.IsPacked ? parts : parts.SkipLast(1)).Where(part => part != "." && part.Length > 0))
            {
                if (!folder.Folders.TryGetValue(part, out var child))
                {
                    child = new ScenarioFolder(Path.Combine(folder.DirectoryPath, part), folder);
                    folder.Folders.Add(part, child);
                }
                folder = child;
                folder.Count++;
            }
            folder.Scenarios.Add(scenario);
        }
        return root;
    }
}

internal static class ScenarioFiles
{
    internal static string? Override => Environment.GetEnvironmentVariable("IWA_SCENARIO_DIRECTORY") is { Length: > 0 } path
        ? Path.GetFullPath(path) : null;
    internal static string DefaultDirectory => Path.Combine(AppContext.BaseDirectory, "Scenario");

    internal static string? LegacyDirectory()
    {
        try
        {
            string file = Path.Combine(ClientSettings.DirectoryPath, "scenario-directory.txt");
            if (File.Exists(file) && File.ReadAllText(file).Trim() is { Length: > 0 } path)
                return Path.GetFullPath(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not read scenario directory: {0}", error.Message);
        }
        return null;
    }

    internal static async Task<string[]> AttachmentsAsync(ScenarioView scenario, CancellationToken cancellation, ScenarioArchiveDetails? session = null)
    {
        if (scenario.Missing || scenario.Unreadable) return [];
        if (scenario.IsPacked || scenario.CacheVersion is not null)
        {
            try { return await EngineClient.GetScenarioDocumentsAsync(scenario, cancellation, session).ConfigureAwait(false); }
            // Older REs cannot list contained documents. Never read unrelated
            // files in the archive's containing directory as a fallback.
            catch (EngineFailure error) when (error.Code == "engine.unknown_command") { return []; }
        }
        return await Task.Run(() => Attachments(scenario), cancellation).ConfigureAwait(false);
    }

    private static string[] Attachments(ScenarioView scenario) =>
        Directory.EnumerateFiles(Path.GetDirectoryName(scenario.Path)!, "*", new EnumerationOptions
            { AttributesToSkip = FileAttributes.ReparsePoint })
            .Where(path => Path.GetExtension(path).ToLowerInvariant() is ".txt" or ".md")
            .OrderByDescending(path => Path.GetFileNameWithoutExtension(path).Equals("readme", StringComparison.OrdinalIgnoreCase))
            .ThenBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase).ToArray();

    internal static async Task<string> ReadAttachmentAsync(ScenarioView scenario, string path, CancellationToken cancellation, ScenarioArchiveDetails? session = null)
    {
        if (scenario.IsPacked || scenario.CacheVersion is not null)
            return await EngineClient.GetScenarioDocumentAsync(scenario, path, cancellation, session).ConfigureAwait(false);
        return await ReadLooseAttachmentAsync(path, cancellation).ConfigureAwait(false);
    }

    private static async Task<string> ReadLooseAttachmentAsync(string path, CancellationToken cancellation)
    {
        var bytes = await File.ReadAllBytesAsync(path, cancellation).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        using var stream = new MemoryStream(bytes);
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true));
        try { return reader.ReadToEnd(); }
        catch (DecoderFallbackException)
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(932)!.GetString(bytes);
        }
    }
}
