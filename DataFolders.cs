namespace IWA;

internal sealed record DataFolders(string Inns, string Scenarios, string Portraits, string ImportedPortraits, string Screenshots, string Skins)
{
    internal static DataFolders Current { get; set; } = null!;

    internal static DataFolders Resolve(ClientSettings settings)
    {
        string root = settings.DataFolder ?? ClientSettings.DirectoryPath;
        return new(
            EngineClient.InnOverride ?? settings.InnFolder ?? Path.Combine(root, "Inns"),
            ScenarioFiles.Override ?? settings.ScenarioFolder ?? (settings.DataFolder is null
                ? ScenarioFiles.DefaultDirectory : Path.Combine(root, "Scenarios")),
            settings.PortraitFolder ?? Path.Combine(root, "Portraits"),
            settings.ImportedPortraitFolder ?? Path.Combine(root, "ImportedPortraits"),
            settings.ScreenshotFolder ?? Path.Combine(root, "Screenshots"),
            Path.Combine(root, "Skin"));
    }

    private string[] Paths => [Inns, Scenarios, Portraits, ImportedPortraits, Screenshots, Skins];

    private static bool Contains(string parent, string child)
    {
        string relative = Path.GetRelativePath(parent, child);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    internal void Prepare(DataFolders previous, bool copy)
    {
        var changes = previous.Paths.Zip(Paths).Where(pair =>
            Path.GetRelativePath(pair.First, pair.Second) != ".").ToArray();
        foreach (var (_, destination) in changes)
        {
            if (Paths.Count(path => Contains(path, destination) || Contains(destination, path)) > 1)
                throw new IOException($"データの種類ごとに別のフォルダーを指定してください。{destination}");
            if (copy && previous.Paths.Any(path => Contains(path, destination) || Contains(destination, path)))
                throw new IOException($"コピー元とコピー先が重なっています。{destination}");
        }

        foreach (var (source, destination) in changes)
        {
            if (copy) CheckParents(destination);
            Directory.CreateDirectory(destination);
            if (!copy) continue;
            try { CheckDirectory(source); }
            catch (DirectoryNotFoundException) when (IsOptionalDefault(source) || source == previous.Skins) { continue; }
            CopyTree(source, destination, source == previous.Inns, source == previous.Screenshots);
        }
    }

    private static bool IsOptionalDefault(string path) =>
        Contains(ClientSettings.DirectoryPath, path) || path == ScenarioFiles.DefaultDirectory;

    private static void CheckParents(string path)
    {
        var existing = new DirectoryInfo(path);
        while (existing is not null && !existing.Exists) existing = existing.Parent;
        if (existing is not null) CheckDirectory(existing.FullName);
    }

    private static void CheckDirectory(string path)
    {
        for (var item = new DirectoryInfo(path); item is not null; item = item.Parent)
            if (File.GetAttributes(item.FullName).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"リンクを含むフォルダーは自動コピーできません。{item.FullName}");
    }

    private static void CopyTree(string source, string destination, bool inns, bool screenshots)
    {
        CheckDirectory(destination);
        foreach (string path in Directory.EnumerateFileSystemEntries(source))
        {
            string name = Path.GetFileName(path);
            if (inns && !(name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                name.Contains(".json.manual-save", StringComparison.OrdinalIgnoreCase) || name == "last-inn.txt")) continue;
            if (screenshots && !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
            string target = Path.Combine(destination, name);
            var attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"リンクは自動コピーできません。{path}");
            if (attributes.HasFlag(FileAttributes.Directory))
            {
                if (inns || screenshots) continue;
                Directory.CreateDirectory(target);
                CopyTree(path, target, false, false);
                continue;
            }
            if (File.Exists(target))
            {
                if (File.GetAttributes(target).HasFlag(FileAttributes.ReparsePoint) || !SameContent(path, target))
                    throw new IOException($"同名のファイルがあるため上書きできません。{target}");
                continue;
            }
            string temporary = Path.Combine(destination, $".{Guid.NewGuid():N}.tmp");
            try
            {
                File.Copy(path, temporary);
                File.Move(temporary, target);
            }
            finally { File.Delete(temporary); }
        }
    }

    private static bool SameContent(string source, string destination)
    {
        using var left = File.OpenRead(source);
        using var right = File.OpenRead(destination);
        if (left.Length != right.Length) return false;
        byte[] a = new byte[65536], b = new byte[a.Length];
        int count;
        while ((count = left.Read(a)) > 0)
        {
            right.ReadExactly(b.AsSpan(0, count));
            if (!a.AsSpan(0, count).SequenceEqual(b.AsSpan(0, count))) return false;
        }
        return true;
    }
}
