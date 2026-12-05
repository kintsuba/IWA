using System.Text;

namespace IWA;

internal sealed record ScenarioView(string Path, string? Title, string? Author, string? Description,
    string? Format, uint? LevelMin, uint? LevelMax, bool HasImage, bool Unreadable, bool Missing = false)
{
    internal string Name => string.IsNullOrWhiteSpace(Title) ? Directory.GetParent(Path)!.Name : Title;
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
            foreach (string part in parts.SkipLast(1))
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
    private const string DirectoryOverride = "IWA_SCENARIO_DIRECTORY";
    private static string Preference => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CardWirth REIWA", "scenario-directory.txt");

    internal static string InitialDirectory()
    {
        try
        {
            string? preferred = Environment.GetEnvironmentVariable(DirectoryOverride);
            if (string.IsNullOrWhiteSpace(preferred) && File.Exists(Preference)) preferred = File.ReadAllText(Preference).Trim();
            if (!string.IsNullOrWhiteSpace(preferred)) return Path.GetFullPath(preferred);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not read scenario directory: {0}", error.Message);
        }
        return Path.Combine(AppContext.BaseDirectory, "Scenario");
    }

    internal static void SaveDirectory(string path)
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DirectoryOverride))) return;
        string preference = Preference;
        Directory.CreateDirectory(Path.GetDirectoryName(preference)!);
        string temporary = preference + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, path);
            File.Move(temporary, preference, overwrite: true);
        }
        finally { File.Delete(temporary); }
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
