namespace IWA;

// CardWirth falls back to the shared sound resources when a scenario does not
// contain its own file. Only search the explicitly selected directory and the
// application's existing ClassicAudio directory, never other installations.
internal static class OriginalAudioFiles
{
    private static readonly string[] MusicExtensions = [".ogg", ".mp3", ".mid", ".wav", ".midi", ".rmi"];
    private static readonly string[] SoundExtensions = [".wav", ".ogg", ".mp3", ".mid", ".midi", ".rmi"];

    internal static string? ResolveScenario(string? name, Func<string?, string?> scenarioPath,
        bool music, string? selectedDirectory, string bundledDirectory)
    {
        if (FileName(name) is not { } file || (music && IsReset(file))) return null;
        if (scenarioPath(name) is { } local) return local;
        return ResolveShared(file, music, selectedDirectory, bundledDirectory);
    }

    internal static string? ResolveShared(string? name, bool music, string? selectedDirectory, string bundledDirectory)
    {
        if (FileName(name) is not { } file || (music && IsReset(file))) return null;
        var extensions = music ? MusicExtensions : SoundExtensions;
        string extension = Path.GetExtension(file);
        if (extension.Length != 0 && !extensions.Contains(extension, StringComparer.OrdinalIgnoreCase)) return null;
        // Keep the existing four bundled system tracks unless the scenario itself
        // supplied a track of the same name (handled above).
        if (music && IsSystemTrack(file) && ExistingFile(bundledDirectory, file) is { } system) return system;
        if (!string.IsNullOrWhiteSpace(selectedDirectory) && Path.IsPathFullyQualified(selectedDirectory))
        {
            if (Find(SelectedDirectories(selectedDirectory, music), file, extensions) is { } selected) return selected;
        }
        return Find([bundledDirectory], file, extensions);
    }

    // Py uses the selected skin and SkinBase before the old shared resources.
    // The caller supplies only a verified installed skin ID and configured root.
    internal static string? ResolveSkin(string? name, bool music, string skinDirectory, string skinId)
    {
        if (FileName(name) is not { } file || (music && IsReset(file)) || FileName(skinId) != skinId ||
            skinId.Equals("SkinBase", StringComparison.OrdinalIgnoreCase)) return null;
        var extensions = music ? MusicExtensions : SoundExtensions;
        string extension = Path.GetExtension(file);
        if (extension.Length != 0 && !extensions.Contains(extension, StringComparer.OrdinalIgnoreCase)) return null;
        string selected = Path.Combine(skinDirectory, skinId);
        if (!File.Exists(Path.Combine(selected, "Skin.xml"))) return null;
        string? parent = Path.GetDirectoryName(skinDirectory);
        string stem = Path.GetFileNameWithoutExtension(file);
        foreach (string group in new[] { music ? "Bgm" : "Sound", "BgmAndSound" })
        {
            string[] roots = parent is null ? [selected] : [selected, Path.Combine(parent, "SkinBase")];
            foreach (string root in roots)
                foreach (string ext in extensions)
                    if (ExistingFile(Path.Combine(root, group), stem + ext) is { } path) return path;
        }
        return null;
    }

    internal static bool IsReset(string? name) => FileName(name) is { } file &&
        Path.GetFileNameWithoutExtension(file).Equals("DefReset", StringComparison.OrdinalIgnoreCase);

    private static string? FileName(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return null;
        // Validate the entire path, not only the basename subsequently used for
        // the original-engine fallback. A scenario cannot escape its directory or
        // request an absolute path, alternate data stream or Windows device path.
        string[] segments = relativePath.Replace('\\', '/').Split('/');
        if (Path.IsPathRooted(relativePath) || segments[^1] is "" or "." ||
            segments.Any(segment => segment != "." && (segment == ".." || segment.EndsWith(' ') ||
                segment.EndsWith('.') || segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                segment.Contains(':')))) return null;
        string file = segments[^1];
        // DOS device names remain reserved even with an extension.
        string stem = file.Split('.')[0].ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 &&
            (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
            "123456789¹²³".Contains(stem[3])) return null;
        return file;
    }

    private static bool IsSystemTrack(string file) => file.ToUpperInvariant() is
        "DEFOPEN.MID" or "DEFINN.MID" or "DEFBATTLE.MID" or "DEFOVER.MID";

    private static string[] SelectedDirectories(string root, bool music)
    {
        string native = music ? "Midi" : "Wave";
        string py = music ? "Bgm" : "Sound";
        return [Path.Combine(root, "Data", native), Path.Combine(root, native),
            Path.Combine(root, py), Path.Combine(root, "BgmAndSound"), Path.Combine(root, "ClassicAudio"), root];
    }

    private static string? Find(string[] directories, string file, string[] extensions)
    {
        string stem = Path.GetFileNameWithoutExtension(file);
        foreach (string directory in directories)
        {
            if (ExistingFile(directory, file) is { } exact) return exact;
            foreach (string extension in extensions)
                if (ExistingFile(directory, stem + extension) is { } alternate) return alternate;
        }
        return null;
    }

    private static string? ExistingFile(string directory, string file)
    {
        string path = Path.Combine(directory, file);
        try
        {
            if (!File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return null;
            // The legacy resolver is used only without the engine command and
            // for built-in system cues. Never follow a link out of a configured
            // material directory (including a Windows junction or symlink).
            for (DirectoryInfo? parent = new(directory); parent is not null; parent = parent.Parent)
                if (parent.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            return path;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
