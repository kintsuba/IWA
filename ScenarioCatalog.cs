using System.Text;

namespace IWA;

internal sealed record ScenarioView(string Path, string? Title, string? Author, string? Description,
    string? Format, uint? LevelMin, uint? LevelMax, bool HasImage, bool Unreadable, bool Missing = false, bool? RequiresCoupons = null, bool? RequirementsMet = null,
    string? ArchiveMember = null, string? ArchiveRevision = null)
{
    // Real filesystem paths and member names are kept separate. NUL cannot occur
    // in either, and is only used as an in-memory dictionary identity delimiter.
    internal string Identity => ArchiveMember is null ? Path : Path + "\0" + ArchiveMember;
    internal bool IsArchive => ArchiveMember is not null;
    internal bool IsPackedWsn => System.IO.Path.GetExtension(Path).Equals(".wsn", StringComparison.OrdinalIgnoreCase);
    internal string Name => string.IsNullOrWhiteSpace(Title)
        ? IsArchive || IsPackedWsn ? System.IO.Path.GetFileName(Path) : Directory.GetParent(Path)?.Name ?? Path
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
            // A directory containing Summary.wsm represents the quest, while its parents are browsing folders.
            var parts = relative.Split(Path.DirectorySeparatorChar);
            foreach (string part in (scenario.IsArchive || scenario.IsPackedWsn ? parts : parts.SkipLast(1)).Where(part => part != "." && part.Length > 0))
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

    internal static string[] Attachments(ScenarioView scenario) =>
        Directory.EnumerateFiles(Path.GetDirectoryName(scenario.Path)!, "*", new EnumerationOptions
            { AttributesToSkip = FileAttributes.ReparsePoint })
            .Where(path => Path.GetExtension(path).ToLowerInvariant() is ".txt" or ".md")
            .OrderByDescending(path => Path.GetFileNameWithoutExtension(path).Equals("readme", StringComparison.OrdinalIgnoreCase))
            .ThenBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase).ToArray();

    internal static async Task<string> ReadAttachmentAsync(string path, CancellationToken cancellation)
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
